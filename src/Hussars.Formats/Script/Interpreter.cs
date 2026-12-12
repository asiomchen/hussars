using System;
using System.Collections.Generic;
using System.Globalization;

namespace Hussars.Formats.Script
{
    /// <summary>A built-in (engine) function. Receives evaluated arguments.</summary>
    public delegate object? NativeFunction(object?[] args);

    /// <summary>
    /// Tree-walking interpreter for the game's DWScript subset. Used by the importer to run the
    /// original setup routines (unit stats, nation rosters, upgrades) instead of re-typing their
    /// numbers. Engine functions the scripts call must be registered with <see cref="AddNative"/>;
    /// calling a missing one raises a <see cref="ScriptException"/> naming it.
    /// </summary>
    public sealed class Interpreter
    {
        private enum Flow { Normal, Break, Continue, Exit }

        private readonly Dictionary<string, object> _globals = new Dictionary<string, object>(); // same bindings as Scope.Names
        private readonly Dictionary<string, Expr> _pendingConsts = new Dictionary<string, Expr>();
        private readonly HashSet<string> _evaluatingConsts = new HashSet<string>();
        private readonly Dictionary<string, TypeRef> _pendingGlobals = new Dictionary<string, TypeRef>();
        private readonly Dictionary<string, Expr> _globalInits = new Dictionary<string, Expr>();
        private readonly Dictionary<string, NativeFunction> _natives = new Dictionary<string, NativeFunction>();
        private string? _breakLabel;
        private string _file = "";
        private int _line;

        /// <summary>Messages passed to Log/ErrorLog by the scripts.</summary>
        public List<string> Log { get; } = new List<string>();

        public Interpreter()
        {
            Natives.Register(this);
        }

        // ---- loading ----

        public void AddNative(string name, NativeFunction fn) => _natives[name.ToLowerInvariant()] = fn;

        public void AddConstant(string name, Expr value) => _pendingConsts[name] = value;

        public void AddConstantValue(string name, object? value) => _globals[name] = new ConstValue(value);

        public void AddRecord(RecordDecl decl) => _globals[decl.Name] = decl;

        public void AddGlobal(string name, TypeRef type) => _pendingGlobals[name] = type;

        public void Load(ScriptUnit unit)
        {
            foreach (var r in unit.Records) _globals[r.Name] = r;
            foreach (var kv in unit.Aliases) _globals[kv.Key] = kv.Value;
            foreach (var c in unit.Consts) _pendingConsts[c.Name] = c.Value;
            foreach (var g in unit.Globals)
                foreach (var n in g.Names)
                {
                    _pendingGlobals[n] = g.Type ?? new NamedType("variant");
                    if (g.Init != null) _globalInits[n] = g.Init;
                }
            foreach (var r in unit.Routines) _globals[r.Name] = new Closure(r, null);
        }

        public bool HasRoutine(string name) => _globals.TryGetValue(name.ToLowerInvariant(), out var b) && b is Closure;

        /// <summary>Runs a unit's top-level statements (e.g. "_country_InitAll;").</summary>
        public void RunTopLevel(ScriptUnit unit)
        {
            _file = unit.File;
            var scope = new Scope(null);
            foreach (var s in unit.TopLevel) Exec(s, scope);
        }

        public void Run(Block block, string file)
        {
            _file = file;
            Exec(block, new Scope(null));
        }

        /// <summary>Calls a script routine with already-evaluated arguments. Var parameters need a <see cref="Location"/>.</summary>
        public object? Call(string routine, params object?[] args)
        {
            if (!_globals.TryGetValue(routine.ToLowerInvariant(), out var b) || !(b is Closure c))
                throw new ScriptException($"no routine '{routine}'");
            var r = c.Routine;
            var scope = new Scope(c.Parent);
            for (var i = 0; i < r.Params.Count; i++)
            {
                var p = r.Params[i];
                object? arg = i < args.Length ? args[i] : (p.Default != null ? Eval(p.Default, scope) : null);
                if (arg is Location loc && (p.Mode == ParamMode.Var || p.Mode == ParamMode.Out))
                    scope.Define(p.Name, new Slot(p.Type, null) { Alias = loc });
                else
                    scope.Define(p.Name, NewSlot(p.Type, arg is Location l2 ? l2.Get() : arg));
            }
            return Invoke(r, scope);
        }

        /// <summary>Reads a global variable or constant.</summary>
        public object? Global(string name)
        {
            var b = LookupGlobal(name.ToLowerInvariant()) ?? throw new ScriptException($"unknown global '{name}'");
            return b switch
            {
                Slot s => s.Get(),
                ConstValue c => c.Value,
                _ => throw new ScriptException($"'{name}' is not a value"),
            };
        }

        public bool TryConstant(string name, out object? value)
        {
            value = null;
            if (!(LookupGlobal(name.ToLowerInvariant()) is ConstValue c)) return false;
            value = c.Value;
            return true;
        }

        /// <summary>Names of all constants (forces evaluation; ones that fail are skipped).</summary>
        public IEnumerable<KeyValuePair<string, object?>> Constants()
        {
            foreach (var name in new List<string>(_pendingConsts.Keys))
            {
                try { LookupGlobal(name); } catch (ScriptException) { }
            }
            foreach (var kv in _globals)
                if (kv.Value is ConstValue c) yield return new KeyValuePair<string, object?>(kv.Key, c.Value);
        }

        /// <summary>Creates a new default instance of a record/class type (constructor included).</summary>
        public RecordValue New(string typeName)
        {
            var b = LookupGlobal(typeName.ToLowerInvariant());
            if (!(b is RecordDecl decl)) throw new ScriptException($"unknown type '{typeName}'");
            return NewRecord(decl);
        }

        /// <summary>A location wrapping a value, for passing to var parameters from C#.</summary>
        public static Location Ref(object? value) => new Slot(null, value);

        // ---- types and values ----

        private TypeRef ResolveAlias(TypeRef t, Scope? scope)
        {
            for (var guard = 0; guard < 16 && t is NamedType nt; guard++)
            {
                var b = Lookup(nt.Name, scope);
                if (b is TypeRef alias) t = alias;
                else break;
            }
            return t;
        }

        private static readonly HashSet<string> IntTypes = new HashSet<string> { "integer", "char", "byte", "cardinal", "int64", "word", "shortint", "longint", "smallint", "longword" };
        private static readonly HashSet<string> FloatTypes = new HashSet<string> { "float", "double", "single", "real", "extended" };

        private static readonly HashSet<string> NativeListTypes = new HashSet<string> { "tintegerlist", "tptrlist" };

        private static bool IsPointerLike(TypeRef? t) =>
            t == null || (t is NamedType n && (n.Name == "pointer" || n.Name == "variant" || n.Name == "tobject"));

        /// <summary>Default value for a type; records and arrays are created here (lazily for fields and elements).</summary>
        internal object? Materialize(TypeRef? type, object? existing)
        {
            if (existing != null || type == null) return existing;
            type = ResolveAlias(type, null);
            if (type is ArrayType at)
            {
                var lo = ToLong(Eval(at.Lo, null));
                var hi = ToLong(Eval(at.Hi, null));
                return new ArrayValue(lo, hi, at.Element, this);
            }
            var name = ((NamedType)type).Name;
            if (IntTypes.Contains(name)) return 0L;
            if (FloatTypes.Contains(name)) return 0.0;
            if (name == "string") return "";
            if (name == "boolean") return false;
            if (IsPointerLike(type)) return null;
            if (NativeListTypes.Contains(name)) return new NativeList(name);
            if (LookupGlobal(name) is RecordDecl decl) return NewRecord(decl);
            return null; // unknown engine type (lists, handles): stays nil
        }

        private object? DefaultScalar(TypeRef? type)
        {
            if (type == null) return null;
            type = ResolveAlias(type, null);
            if (!(type is NamedType nt)) return null;
            if (IntTypes.Contains(nt.Name)) return 0L;
            if (FloatTypes.Contains(nt.Name)) return 0.0;
            if (nt.Name == "string") return "";
            if (nt.Name == "boolean") return false;
            return null;
        }

        private RecordValue NewRecord(RecordDecl decl)
        {
            if (decl.FieldIndex == null)
            {
                var index = new Dictionary<string, int>();
                for (var i = 0; i < decl.Fields.Count; i++) index[decl.Fields[i].Name] = i;
                decl.FieldIndex = index;
            }
            var values = new object?[decl.Fields.Count];
            var types = new TypeRef[decl.Fields.Count];
            for (var i = 0; i < values.Length; i++)
            {
                types[i] = decl.Fields[i].Type;
                values[i] = DefaultScalar(types[i]);
            }
            var rec = new RecordValue(decl, values) { Types = types, Owner = this };
            if (decl.Constructor != null) Invoke(decl.Constructor, new Scope(null, rec));
            return rec;
        }

        /// <summary>Records and arrays have value semantics: assignment copies them, except into Pointer slots.</summary>
        internal static object? CopyIfAggregate(TypeRef? target, object? value)
        {
            if (IsPointerLike(target)) return value;
            return value switch
            {
                RecordValue r => r.Clone(),
                ArrayValue a => a.Clone(),
                NativeList l => l.Clone(), // the scripts' ':=' operator on lists copies
                _ => value,
            };
        }

        /// <summary>Converts a value to the target type before storing it.</summary>
        private object? Coerce(TypeRef? target, object? value)
        {
            if (target is NamedType nt)
            {
                var t = ResolveAlias(nt, null) as NamedType;
                if (t != null)
                {
                    if (IntTypes.Contains(t.Name) && value is double d) return (long)Math.Truncate(d);
                    if (FloatTypes.Contains(t.Name) && value is long l) return (double)l;
                    if (t.Name == "boolean" && value is long lb) return lb != 0;
                }
            }
            return CopyIfAggregate(target, value);
        }

        private Slot NewSlot(TypeRef? type, object? value) =>
            new Slot(type, value == null ? Materialize(type, null) : Coerce(type, value));

        private static TypeRef? TypeOf(Location loc) => loc switch
        {
            Slot s => s.Alias != null ? TypeOf(s.Alias) : s.Type,
            FieldLocation f => f.Type,
            ElementLocation e => e.Type,
            _ => null,
        };

        private void Store(Location loc, object? value) => loc.Set(Coerce(TypeOf(loc), value));

        // ---- name lookup ----

        private object? LookupGlobal(string name)
        {
            if (_globals.TryGetValue(name, out var b)) return b;
            if (_pendingConsts.TryGetValue(name, out var expr))
            {
                if (!_evaluatingConsts.Add(name)) throw new ScriptException($"constant '{name}' refers to itself");
                try
                {
                    var c = new ConstValue(Eval(expr, null));
                    _globals[name] = c;
                    _pendingConsts.Remove(name);
                    return c;
                }
                finally { _evaluatingConsts.Remove(name); }
            }
            if (_pendingGlobals.TryGetValue(name, out var type))
            {
                _pendingGlobals.Remove(name);
                var slot = NewSlot(type, _globalInits.TryGetValue(name, out var init) ? Eval(init, null) : null);
                _globals[name] = slot;
                return slot;
            }
            return null;
        }

        /// <summary>Finds what a name means: local, self field/method, then global.</summary>
        private object? Lookup(string name, Scope? scope)
        {
            for (var s = scope; s != null; s = s.Parent)
            {
                if (s.Names != null && s.Names.TryGetValue(name, out var b)) return b;
                if (s.Self != null)
                {
                    var self = s.Self;
                    if (name == "self") return new ConstValue(self);
                    if (self.Decl.FieldIndex!.TryGetValue(name, out var fi)) return new FieldLocation(self, fi);
                    if (self.Decl.Methods.TryGetValue(name, out var m)) return new BoundMethod(self, m);
                    if (self.Decl.Consts.TryGetValue(name, out var ce)) return new ConstValue(Eval(ce, null));
                }
            }
            return LookupGlobal(name);
        }

        private sealed class BoundMethod
        {
            public BoundMethod(RecordValue self, Routine routine) { Self = self; Routine = routine; }
            public RecordValue Self { get; }
            public Routine Routine { get; }
        }

        private ScriptException Error(string message, int line) =>
            new ScriptException($"{_file}:{(line > 0 ? line : _line)}: {message}");

        // ---- statements ----

        private Flow Exec(Stmt stmt, Scope scope)
        {
            _line = stmt.Line;
            switch (stmt)
            {
                case Block b:
                {
                    b.Declares ??= b.Body.Exists(x => x is VarDecl || x is ConstDecl || x is RoutineDecl || x is TypeDeclStmt);
                    if (b.Declares == false)
                    {
                        foreach (var s in b.Body)
                        {
                            var f = Exec(s, scope);
                            if (f != Flow.Normal) return f;
                        }
                        return Flow.Normal;
                    }
                    var inner = new Scope(scope);
                    foreach (var s in b.Body) // hoist nested routines and types
                    {
                        if (s is RoutineDecl rd) inner.Define(rd.Routine.Name, new Closure(rd.Routine, inner));
                        else if (s is TypeDeclStmt td)
                        {
                            // shortcut: local types are also made global so fields of that type can be created;
                            // fine while local type names are unique across the scripts (they are today).
                            if (td.Record != null) _globals[td.Name] = td.Record;
                            inner.Define(td.Name, (object?)td.Record ?? td.Alias!);
                        }
                    }
                    foreach (var s in b.Body)
                    {
                        var f = Exec(s, inner);
                        if (f != Flow.Normal) return f;
                    }
                    return Flow.Normal;
                }
                case VarDecl v:
                    foreach (var n in v.Names)
                        scope.Define(n, NewSlot(v.Type, v.Init != null ? Eval(v.Init, scope) : null));
                    return Flow.Normal;
                case ConstDecl c:
                    scope.Define(c.Name, new ConstValue(Eval(c.Value, scope)));
                    return Flow.Normal;
                case RoutineDecl _:
                case TypeDeclStmt _:
                    return Flow.Normal; // hoisted
                case Assign a:
                {
                    var loc = LocationOf(a.Target, scope);
                    var value = Eval(a.Value, scope);
                    if (a.Op != ":=") value = Arith(a.Op.Substring(0, 1), loc.Get(), value, a.Line);
                    Store(loc, value);
                    return Flow.Normal;
                }
                case ExprStmt e:
                    EvalStatementExpr(e.Expr, scope);
                    return Flow.Normal;
                case If i:
                    if (ToBool(Eval(i.Cond, scope), i.Line)) return Exec(i.Then, scope);
                    return i.Else != null ? Exec(i.Else, scope) : Flow.Normal;
                case Case cs:
                {
                    var sel = Eval(cs.Selector, scope);
                    foreach (var arm in cs.Arms)
                        foreach (var label in arm.Labels)
                            if (Matches(sel, label, scope)) return Exec(arm.Body, scope);
                    return cs.Else != null ? Exec(cs.Else, scope) : Flow.Normal;
                }
                case For f:
                {
                    var loc = LocationOf(new Name(f.Line, f.Var), scope);
                    var from = ToLong(Eval(f.From, scope));
                    var to = ToLong(Eval(f.To, scope));
                    for (var i = from; f.Down ? i >= to : i <= to; i += f.Down ? -1 : 1)
                    {
                        loc.Set(i);
                        var fl = Exec(f.Body, scope);
                        if (fl == Flow.Break) { if (TakeBreak(f.Label)) break; return fl; }
                        if (fl == Flow.Exit) return fl;
                    }
                    return Flow.Normal;
                }
                case While w:
                    while (ToBool(Eval(w.Cond, scope), w.Line))
                    {
                        var fl = Exec(w.Body, scope);
                        if (fl == Flow.Break) { if (TakeBreak(w.Label)) break; return fl; }
                        if (fl == Flow.Exit) return fl;
                    }
                    return Flow.Normal;
                case Repeat r:
                    while (true)
                    {
                        var fl = Exec(r.Body, scope);
                        if (fl == Flow.Break) { if (TakeBreak(null)) break; return fl; }
                        if (fl == Flow.Exit) return fl;
                        if (ToBool(Eval(r.Until, scope), r.Line)) break;
                    }
                    return Flow.Normal;
                case Try t:
                    if (t.IsFinally)
                    {
                        try { return Exec(t.Body, scope); }
                        finally { Exec(t.Handler, scope); }
                    }
                    try { return Exec(t.Body, scope); }
                    catch (ScriptException) { return Exec(t.Handler, scope); }
                case Jump j:
                    switch (j.Kind)
                    {
                        case JumpKind.Break: _breakLabel = j.Label; return Flow.Break;
                        case JumpKind.Continue: return Flow.Continue;
                        default:
                            if (j.Value != null) Store(LocationOf(new Name(j.Line, "result"), scope), Eval(j.Value, scope));
                            return Flow.Exit;
                    }
            }
            throw Error($"unsupported statement {stmt.GetType().Name}", stmt.Line);
        }

        /// <summary>True if this loop absorbs the pending break (unlabelled, or labelled with this loop's label).</summary>
        private bool TakeBreak(string? loopLabel)
        {
            if (_breakLabel == null || _breakLabel == loopLabel)
            {
                _breakLabel = null;
                return true;
            }
            return false;
        }

        private bool Matches(object? sel, CaseLabel label, Scope scope)
        {
            var lo = Eval(label.Lo, scope);
            if (label.Hi == null) return ValueEquals(sel, lo);
            var hi = Eval(label.Hi, scope);
            return Compare(sel, lo, label.Lo.Line) >= 0 && Compare(sel, hi, label.Lo.Line) <= 0;
        }

        private void EvalStatementExpr(Expr e, Scope scope)
        {
            switch (e)
            {
                case Call c: EvalCall(c, scope); return;
                case Name n: Eval(n, scope); return;    // parameterless call
                case Member m: Eval(m, scope); return;  // parameterless method call
                case Binary b when b.Op == ":=": Eval(b, scope); return;
            }
            throw Error("expression used as a statement", e.Line);
        }

        // ---- invocation ----

        private object? Invoke(Routine r, Scope scope)
        {
            var savedFile = _file;
            _file = r.File;
            Slot? result = null;
            if (r.ReturnType != null)
            {
                result = NewSlot(r.ReturnType, null);
                scope.Define("result", result);
                scope.Define(r.Name, result);
            }
            try
            {
                Exec(r.Body, scope);
            }
            finally
            {
                _file = savedFile;
            }
            return result?.Get();
        }

        private object? CallClosure(Routine r, Scope? parent, RecordValue? self, List<Expr> args, Scope caller, int line)
        {
            var scope = new Scope(parent, self);
            if (args.Count > r.Params.Count) throw Error($"too many arguments for {r.Name}", line);
            for (var i = 0; i < r.Params.Count; i++)
            {
                var p = r.Params[i];
                if (i >= args.Count)
                {
                    if (p.Default == null) throw Error($"missing argument '{p.Name}' for {r.Name}", line);
                    scope.Define(p.Name, NewSlot(p.Type, Eval(p.Default, caller)));
                    continue;
                }
                if (p.Mode == ParamMode.Var || p.Mode == ParamMode.Out)
                {
                    var loc = TryLocationOf(args[i], caller) ?? new Slot(p.Type, Eval(args[i], caller));
                    scope.Define(p.Name, new Slot(p.Type, null) { Alias = loc });
                }
                else if (p.Mode == ParamMode.Const)
                {
                    var v = Eval(args[i], caller);
                    // const records are read-only: no copy needed
                    scope.Define(p.Name, new Slot(p.Type, v is RecordValue || v is ArrayValue ? v : Coerce(p.Type, v)));
                }
                else scope.Define(p.Name, NewSlot(p.Type, Eval(args[i], caller)));
            }
            return Invoke(r, scope);
        }

        private object? EvalCall(Call c, Scope scope)
        {
            switch (c.Callee)
            {
                case Name n:
                {
                    var b = Lookup(n.Id, scope);
                    switch (b)
                    {
                        case Closure cl: return CallClosure(cl.Routine, cl.Parent, null, c.Args, scope, c.Line);
                        case BoundMethod bm: return CallClosure(bm.Routine, null, bm.Self, c.Args, scope, c.Line);
                        case RecordDecl _ when c.Args.Count == 1: return Eval(c.Args[0], scope); // TObj(p): typecast
                        case TypeRef _ when c.Args.Count == 1: return Eval(c.Args[0], scope);
                        case Slot s when s.Get() is RecordValue || s.Get() is ArrayValue: break;
                    }
                    if (Intrinsic(n.Id, c.Args, scope, c.Line, out var result)) return result;
                    if (_natives.TryGetValue(n.Id, out var fn))
                    {
                        var args = new object?[c.Args.Count];
                        for (var i = 0; i < args.Length; i++) args[i] = Eval(c.Args[i], scope);
                        try { return fn(args); }
                        catch (ScriptException) { throw; }
                        catch (Exception e) when (e is InvalidCastException || e is ArgumentException || e is IndexOutOfRangeException)
                        {
                            throw Error($"{n.Id}: {e.Message}", c.Line);
                        }
                    }
                    throw Error($"call to unknown function '{n.Id}' (engine function not provided)", c.Line);
                }
                case Member m:
                {
                    var target = Eval(m.Target, scope);
                    if (target is RecordValue rec && rec.Decl.Methods.TryGetValue(m.Id, out var method))
                        return CallClosure(method, null, rec, c.Args, scope, c.Line);
                    if (target is NativeList list) return ListMethod(list, m.Id, c.Args, scope, c.Line);
                    throw Error($"no method '{m.Id}' on {Describe(target)}", c.Line);
                }
            }
            throw Error("cannot call this expression", c.Line);
        }

        private object? ListMethod(NativeList list, string method, List<Expr> argExprs, Scope scope, int line)
        {
            var a = new object?[argExprs.Count];
            for (var i = 0; i < a.Length; i++) a[i] = Eval(argExprs[i], scope);
            var items = list.Items;
            int Index(int arg)
            {
                var i = ToLong(a[arg]);
                if (i < 0 || i >= items.Count) throw Error($"{list.TypeName} index {i} out of range (count {items.Count})", line);
                return (int)i;
            }
            switch (method)
            {
                case "add": items.Add(a[0]); return (long)items.Count - 1;
                case "get": case "getitem": return items[Index(0)];
                case "set": items[Index(1)] = a[0]; return true;
                case "getcount": case "count": return (long)items.Count;
                case "setcount":
                {
                    var n = (int)ToLong(a[0]);
                    if (n < items.Count) items.RemoveRange(n, items.Count - n);
                    while (items.Count < n) items.Add(list.TypeName == "tintegerlist" ? (object)0L : null);
                    return null;
                }
                case "addnulls": for (var k = ToLong(a[0]); k > 0; k--) items.Add(list.TypeName == "tintegerlist" ? (object)0L : null); return null;
                case "clear": case "flush": case "destroy": items.Clear(); return null;
                case "create": case "setgrowthdelta": case "setpackmode": case "setresetsmemory": case "setdebug": case "setcapacity": return null;
                case "delete": items.RemoveAt(Index(0)); return null;
                case "remove": { var i = IndexOfItem(items, a[0]); if (i >= 0) items.RemoveAt(i); return null; }
                case "indexof": return (long)IndexOfItem(items, a[0]);
                case "exchange": { int i = Index(0), j = Index(1); (items[i], items[j]) = (items[j], items[i]); return null; }
                case "reverse": items.Reverse(); return null;
                case "assign": items.Clear(); if (a[0] is NativeList src) items.AddRange(src.Items); return null;
            }
            throw Error($"{list.TypeName}.{method} is not supported", line);
        }

        private static int IndexOfItem(List<object?> items, object? value)
        {
            for (var i = 0; i < items.Count; i++)
                if (ValueEquals(items[i], value)) return i;
            return -1;
        }

        /// <summary>Built-ins that need locations rather than values.</summary>
        private bool Intrinsic(string name, List<Expr> args, Scope scope, int line, out object? result)
        {
            result = null;
            switch (name)
            {
                case "inc":
                case "dec":
                {
                    var loc = LocationOf(args[0], scope);
                    var by = args.Count > 1 ? Eval(args[1], scope) : 1L;
                    Store(loc, Arith(name == "inc" ? "+" : "-", loc.Get(), by, line));
                    return true;
                }
                case "sizeof":
                    result = 4L; // only used as SizeOf(Integer) for list item sizes, which NativeList ignores
                    return true;
                case "assigned":
                    result = Eval(args[0], scope) != null;
                    return true;
            }
            return false;
        }

        // ---- locations ----

        private Location LocationOf(Expr e, Scope scope) =>
            TryLocationOf(e, scope) ?? throw Error("cannot assign to this expression", e.Line);

        private Location? TryLocationOf(Expr e, Scope scope)
        {
            switch (e)
            {
                case Name n:
                    return Lookup(n.Id, scope) as Location;
                case Member m:
                {
                    var target = Eval(m.Target, scope);
                    if (target is RecordValue rec && rec.Decl.FieldIndex!.TryGetValue(m.Id, out var fi))
                        return new FieldLocation(rec, fi);
                    return null;
                }
                case Index ix:
                {
                    var target = Eval(ix.Target, scope);
                    if (target is ArrayValue arr) return new ElementLocation(arr, ToLong(Eval(ix.IndexExpr, scope)));
                    return null;
                }
                case Call c when c.Args.Count == 1 && c.Callee is Name cn && (Lookup(cn.Id, scope) is RecordDecl):
                    return TryLocationOf(c.Args[0], scope); // TObj(p) := ...
            }
            return null;
        }

        // ---- expressions ----

        /// <summary>Evaluates an expression in global scope (constants, tests).</summary>
        public object? Evaluate(Expr e) => Eval(e, null);

        internal object? Eval(Expr e, Scope? scope)
        {
            switch (e)
            {
                case Literal l:
                    return l.Value;
                case Name n:
                {
                    var b = Lookup(n.Id, scope);
                    switch (b)
                    {
                        case Location loc: return loc.Get();
                        case ConstValue cv: return cv.Value;
                        case Closure cl: return CallClosure(cl.Routine, cl.Parent, null, new List<Expr>(), scope!, n.Line);
                        case BoundMethod bm: return CallClosure(bm.Routine, null, bm.Self, new List<Expr>(), scope!, n.Line);
                    }
                    switch (n.Id)
                    {
                        case "true": return true;
                        case "false": return false;
                        case "nil": return null;
                    }
                    if (Intrinsic(n.Id, new List<Expr>(), scope!, n.Line, out var ir)) return ir;
                    if (_natives.TryGetValue(n.Id, out var fn)) return fn(Array.Empty<object?>());
                    throw Error($"unknown identifier '{n.Id}'", n.Line);
                }
                case Member m:
                {
                    var target = Eval(m.Target, scope);
                    if (target is RecordValue rec)
                    {
                        if (rec.Decl.FieldIndex!.TryGetValue(m.Id, out var fi)) return rec.Values[fi] ??= Materialize(rec.Types[fi], null);
                        if (rec.Decl.Methods.TryGetValue(m.Id, out var method)) return CallClosure(method, null, rec, new List<Expr>(), scope!, m.Line);
                    }
                    if (target is NativeList list) return ListMethod(list, m.Id, new List<Expr>(), scope!, m.Line);
                    throw Error($"no field '{m.Id}' on {Describe(target)}", m.Line);
                }
                case Index ix:
                {
                    var target = Eval(ix.Target, scope);
                    var i = ToLong(Eval(ix.IndexExpr, scope));
                    try
                    {
                        if (target is ArrayValue arr) return arr[i];
                    }
                    catch (ScriptException ex) { throw Error(ex.Message, ix.Line); }
                    if (target is string s)
                    {
                        if (i < 1 || i > s.Length) throw Error($"string index {i} out of range", ix.Line);
                        return s[(int)i - 1].ToString();
                    }
                    throw Error($"cannot index {Describe(target)}", ix.Line);
                }
                case Call c:
                    return EvalCall(c, scope!);
                case Unary u:
                {
                    var v = Eval(u.Operand, scope);
                    switch (u.Op)
                    {
                        case "not": return v is bool b ? (object)!b : ~ToLong(v);
                        case "-": return v is double d ? (object)(-d) : -ToLong(v);
                        case "+": return v;
                        default: return v; // '@': the scripts only pass the value on
                    }
                }
                case Binary b:
                    return EvalBinary(b, scope);
                case SetLiteral sl:
                    throw Error("set literal outside 'in'", sl.Line);
            }
            throw Error($"unsupported expression {e.GetType().Name}", e.Line);
        }

        private object? EvalBinary(Binary b, Scope? scope)
        {
            switch (b.Op)
            {
                case ":=":
                {
                    var loc = LocationOf(b.Left, scope!);
                    var v = Eval(b.Right, scope);
                    Store(loc, v);
                    return loc.Get();
                }
                case "and":
                case "or":
                {
                    var l = Eval(b.Left, scope);
                    if (l is bool lb)
                    {
                        if (b.Op == "and" ? !lb : lb) return lb; // short-circuit, like Delphi's default
                        return ToBool(Eval(b.Right, scope), b.Line);
                    }
                    var r = ToLong(Eval(b.Right, scope));
                    return b.Op == "and" ? ToLong(l) & r : ToLong(l) | r;
                }
                case "in":
                {
                    var l = Eval(b.Left, scope);
                    if (b.Right is SetLiteral set)
                    {
                        foreach (var item in set.Items)
                            if (Matches(l, item, scope!)) return true;
                        return false;
                    }
                    throw Error("'in' needs a set literal", b.Line);
                }
                case "is":
                {
                    var l = Eval(b.Left, scope);
                    return b.Right is Name tn && l is RecordValue rv && rv.Decl.Name == tn.Id;
                }
                case "as":
                    return Eval(b.Left, scope);
            }

            var left = Eval(b.Left, scope);
            var right = Eval(b.Right, scope);
            switch (b.Op)
            {
                case "=": return ValueEquals(left, right);
                case "<>": return !ValueEquals(left, right);
                case "<": return Compare(left, right, b.Line) < 0;
                case ">": return Compare(left, right, b.Line) > 0;
                case "<=": return Compare(left, right, b.Line) <= 0;
                case ">=": return Compare(left, right, b.Line) >= 0;
                case "xor":
                    if (left is bool xl && right is bool xr) return xl ^ xr;
                    return ToLong(left) ^ ToLong(right);
                case "shl": return ToLong(left) << (int)ToLong(right);
                case "shr": return (long)((ulong)ToLong(left) >> (int)ToLong(right));
                case "div":
                {
                    var d = ToLong(right);
                    if (d == 0) throw Error("division by zero", b.Line);
                    return ToLong(left) / d;
                }
                case "mod":
                {
                    var d = ToLong(right);
                    if (d == 0) throw Error("division by zero", b.Line);
                    return ToLong(left) % d;
                }
                default:
                    return Arith(b.Op, left, right, b.Line);
            }
        }

        private object? Arith(string op, object? left, object? right, int line)
        {
            if (op == "+" && (left is string || right is string))
                return ToStr(left) + ToStr(right);
            if (op == "/") return ToDouble(left) / ToDouble(right);
            if (left is long l && right is long r)
            {
                switch (op)
                {
                    case "+": return l + r;
                    case "-": return l - r;
                    case "*": return l * r;
                }
            }
            if (!IsNumber(left) || !IsNumber(right))
                throw Error($"cannot apply '{op}' to {Describe(left)} and {Describe(right)}", line);
            var dl = ToDouble(left);
            var dr = ToDouble(right);
            switch (op)
            {
                case "+": return dl + dr;
                case "-": return dl - dr;
                case "*": return dl * dr;
            }
            throw Error($"unknown operator '{op}'", line);
        }

        // ---- conversions ----

        private static bool IsNumber(object? v) => v is long || v is double;

        public static long ToLong(object? v) => v switch
        {
            long l => l,
            double d => (long)Math.Truncate(d),
            bool b => b ? 1 : 0,
            null => 0,
            _ => throw new ScriptException($"expected a number but got {Describe(v)}"),
        };

        public static double ToDouble(object? v) => v switch
        {
            long l => l,
            double d => d,
            null => 0,
            _ => throw new ScriptException($"expected a number but got {Describe(v)}"),
        };

        private bool ToBool(object? v, int line) => v switch
        {
            bool b => b,
            long l => l != 0,
            _ => throw Error($"expected a Boolean but got {Describe(v)}", line),
        };

        public static string ToStr(object? v) => v switch
        {
            string s => s,
            long l => l.ToString(CultureInfo.InvariantCulture),
            double d => d.ToString("R", CultureInfo.InvariantCulture),
            bool b => b ? "True" : "False",
            null => "",
            _ => v.ToString() ?? "",
        };

        private static bool ValueEquals(object? a, object? b)
        {
            if (IsNumber(a) && IsNumber(b))
                return a is long la && b is long lb ? la == lb : ToDouble(a) == ToDouble(b);
            if (a is string sa && b is string sb) return string.Equals(sa, sb, StringComparison.Ordinal);
            if (a is bool ba && b is bool bb) return ba == bb;
            return ReferenceEquals(a, b);
        }

        private int Compare(object? a, object? b, int line)
        {
            if (IsNumber(a) && IsNumber(b))
                return a is long la && b is long lb ? la.CompareTo(lb) : ToDouble(a).CompareTo(ToDouble(b));
            if (a is string sa && b is string sb) return string.CompareOrdinal(sa, sb);
            if (a is bool ba && b is bool bb) return ba.CompareTo(bb);
            throw Error($"cannot compare {Describe(a)} and {Describe(b)}", line);
        }

        internal static string Describe(object? v) => v switch
        {
            null => "nil",
            string s => $"'{s}'",
            RecordValue r => r.Decl.Name,
            ArrayValue _ => "array",
            _ => ToStr(v),
        };
    }
}

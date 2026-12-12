using System.Collections.Generic;

namespace Hussars.Formats.Script
{
    /// <summary>
    /// Recursive-descent parser for the subset of DWScript the game's .script files use.
    /// A top-level declaration that fails to parse is recorded in <see cref="ScriptUnit.Errors"/>
    /// and skipped, so one odd construct doesn't hide the rest of the file.
    /// </summary>
    public sealed class Parser
    {
        private readonly List<Token> _t;
        private readonly string _file;
        private int _p;

        private Parser(List<Token> tokens, string file)
        {
            _t = tokens;
            _file = file;
        }

        public static ScriptUnit ParseUnit(string text, string file)
        {
            var parser = new Parser(Lexer.Tokenize(text, file), file);
            return parser.Unit();
        }

        /// <summary>Parses a single expression (used for dmscript.global constants and tests).</summary>
        public static Expr ParseExpression(List<Token> tokens, ref int pos, string file)
        {
            var parser = new Parser(tokens, file) { _p = pos };
            var e = parser.Expression();
            pos = parser._p;
            return e;
        }

        /// <summary>Parses statements until the end of input (tests and the dmscript.source Code block).</summary>
        public static Block ParseStatements(string text, string file)
        {
            var parser = new Parser(Lexer.Tokenize(text, file), file);
            var body = parser.StatementList("");
            if (parser.Peek.Kind != TokenKind.End) throw parser.Error($"unexpected {parser.Peek}");
            return new Block(1, body);
        }

        // ---- token helpers ----

        private Token Peek => _t[_p];
        private Token PeekAt(int k) => _t[System.Math.Max(0, System.Math.Min(_p + k, _t.Count - 1))];
        private Token Next() => _t[_p < _t.Count - 1 ? _p++ : _p];
        private bool At(string s) => Peek.Is(s);

        private bool Accept(string s)
        {
            if (!At(s)) return false;
            _p++;
            return true;
        }

        private Token Expect(string s)
        {
            if (!At(s)) throw Error($"expected '{s}' but found {Peek}");
            return Next();
        }

        private string Ident()
        {
            if (Peek.Kind != TokenKind.Ident) throw Error($"expected a name but found {Peek}");
            return Next().Text;
        }

        private ScriptException Error(string message) => new ScriptException($"{_file}:{Peek.Line}: {message}");

        private static readonly HashSet<string> TopLevelStarts = new HashSet<string>
        {
            "procedure", "function", "type", "global", "const", "var",
        };

        // ---- top level ----

        private ScriptUnit Unit()
        {
            var unit = new ScriptUnit(_file);
            while (Peek.Kind != TokenKind.End)
            {
                var start = _p;
                try
                {
                    TopLevelItem(unit);
                }
                catch (ScriptException e)
                {
                    unit.Errors.Add(e.Message);
                    // skip to the next declaration that starts a line
                    _p = start + 1;
                    while (Peek.Kind != TokenKind.End && !(Peek.Col == 0 && Peek.Kind == TokenKind.Ident && TopLevelStarts.Contains(Peek.Text)))
                        _p++;
                }
            }
            return unit;
        }

        private void TopLevelItem(ScriptUnit unit)
        {
            if (Accept(";")) return;
            if (At("type")) { TypeDecl(unit); return; }
            if (At("procedure") || At("function"))
            {
                unit.Routines.Add(RoutineDef());
                return;
            }
            if (Accept("global"))
            {
                unit.Globals.Add(VarDeclRest(Peek.Line));
                Accept(";");
                return;
            }
            var stmt = Statement();
            switch (stmt)
            {
                case VarDecl v: unit.Globals.Add(v); break;
                case ConstDecl c: unit.Consts.Add(c); break;
                default: unit.TopLevel.Add(stmt); break;
            }
            if (Peek.Kind != TokenKind.End) Expect(";");
        }

        private void TypeDecl(ScriptUnit unit)
        {
            var decl = TypeDeclStmt();
            if (decl.Record != null) unit.Records.Add(decl.Record);
            else unit.Aliases[decl.Name] = decl.Alias!;
            Accept(";");
        }

        private TypeDeclStmt TypeDeclStmt()
        {
            var line = Expect("type").Line;
            var name = Ident();
            Expect("=");
            if (Accept("class") || Accept("record"))
            {
                var rec = new RecordDecl(name);
                if (At("(")) { Next(); Ident(); Expect(")"); } // parent class: unused by the scripts
                ClassBody(rec);
                Expect("end");
                return new TypeDeclStmt(line, name, rec, null);
            }
            return new TypeDeclStmt(line, name, null, TypeRefExpr());
        }

        // "for [MAIN]i := ..." loop label, the target of "break(MAIN)"
        private string? LoopLabel()
        {
            if (!(At("[") && PeekAt(1).Kind == TokenKind.Ident && PeekAt(2).Is("]"))) return null;
            var label = PeekAt(1).Text;
            _p += 3;
            return label;
        }

        private void ClassBody(RecordDecl rec)
        {
            while (!At("end"))
            {
                if (Peek.Kind == TokenKind.End) throw Error("unterminated class");
                if (Accept(";") || Accept("private") || Accept("protected") || Accept("public") || Accept("published"))
                    continue;
                if (Accept("const"))
                {
                    var cname = Ident();
                    if (Accept(":")) TypeRefExpr();
                    Expect("=");
                    rec.Consts[cname] = Expression();
                    Expect(";");
                    continue;
                }
                if (At("procedure") && PeekAt(1).Is(":="))
                {
                    Next(); Next();
                    RoutineRest(":=", false); // assignment operator overload: unused here
                    continue;
                }
                if (At("procedure") || At("function"))
                {
                    var m = RoutineDef();
                    rec.Methods[m.Name] = m;
                    continue;
                }
                if (Accept("constructor"))
                {
                    Ident(); // constructor TName;
                    var ctor = RoutineRest("constructor", false);
                    rec.Constructor = ctor;
                    continue;
                }
                if (Accept("destructor"))
                {
                    Ident();
                    RoutineRest("destructor", false);
                    continue;
                }
                Accept("var");
                var v = VarDeclRest(Peek.Line);
                foreach (var n in v.Names) rec.Fields.Add(new FieldDecl(n, v.Type ?? new NamedType("variant")));
                if (!Accept(";") && Peek.Line == PeekAt(-1).Line) throw Error($"expected ';' but found {Peek}"); // the game accepts a missing ';' at line end
            }
        }

        private Routine RoutineDef()
        {
            var isFunction = Next().Text == "function";
            return RoutineRest(Ident(), isFunction);
        }

        /// <summary>Parses from after the routine name: params, return type, local declarations and body.</summary>
        private Routine RoutineRest(string name, bool isFunction)
        {
            var r = new Routine(name, _file, Peek.Line);
            if (Accept("("))
            {
                while (!At(")"))
                {
                    var mode = ParamMode.Value;
                    if (Accept("var")) mode = ParamMode.Var;
                    else if (Accept("const")) mode = ParamMode.Const;
                    else if (Accept("out")) mode = ParamMode.Out;
                    var names = new List<string> { Ident() };
                    while (Accept(",")) names.Add(Ident());
                    TypeRef? type = null;
                    if (Accept(":")) type = TypeRefExpr();
                    Expr? def = null;
                    if (Accept("=")) def = Expression();
                    foreach (var n in names) r.Params.Add(new Param(n, mode, type, def));
                    if (!Accept(";")) break;
                }
                Expect(")");
            }
            if (isFunction && Accept(":")) r.ReturnType = TypeRefExpr();
            Expect(";");

            // classic declarations before "begin"
            var decls = new List<Stmt>();
            while (!At("begin"))
            {
                if (At("procedure") || At("function")) { decls.Add(new RoutineDecl(RoutineDef())); continue; }
                if (Accept("var"))
                {
                    do { decls.Add(VarDeclRest(Peek.Line)); Expect(";"); }
                    while (Peek.Kind == TokenKind.Ident && PeekAt(1).Is(":") || Peek.Kind == TokenKind.Ident && PeekAt(1).Is(","));
                    continue;
                }
                if (Accept("const"))
                {
                    do { decls.Add(ConstRest(Peek.Line)); Expect(";"); }
                    while (Peek.Kind == TokenKind.Ident && (PeekAt(1).Is("=") || PeekAt(1).Is(":")));
                    continue;
                }
                throw Error($"expected 'begin' but found {Peek}");
            }
            var line = Expect("begin").Line;
            decls.AddRange(StatementList("end"));
            Expect("end");
            Accept(";");
            r.Body = new Block(line, decls);
            return r;
        }

        private TypeRef TypeRefExpr()
        {
            if (Accept("array"))
            {
                Expect("[");
                var dims = new List<(Expr lo, Expr hi)>();
                do
                {
                    var lo = Expression();
                    Expect("..");
                    dims.Add((lo, Expression()));
                } while (Accept(","));
                Expect("]");
                Expect("of");
                var elem = TypeRefExpr();
                for (var i = dims.Count - 1; i >= 0; i--) elem = new ArrayType(dims[i].lo, dims[i].hi, elem);
                return elem;
            }
            return new NamedType(Ident());
        }

        // "a, b : T [= init]" (after 'var' or 'global')
        private VarDecl VarDeclRest(int line)
        {
            var names = new List<string> { Ident() };
            while (Accept(",")) names.Add(Ident());
            TypeRef? type = null;
            if (Accept(":")) type = TypeRefExpr();
            Expr? init = null;
            if (Accept("=") || Accept(":=")) init = Expression();
            return new VarDecl(line, names, type, init);
        }

        private ConstDecl ConstRest(int line)
        {
            var name = Ident();
            if (Accept(":")) TypeRefExpr();
            Expect("=");
            return new ConstDecl(line, name, Expression());
        }

        // ---- statements ----

        /// <summary>Statements separated by ';' until <paramref name="terminator"/> (not consumed).</summary>
        private List<Stmt> StatementList(string terminator, string terminator2 = "")
        {
            var list = new List<Stmt>();
            while (true)
            {
                while (Accept(";")) { }
                if (Peek.Kind == TokenKind.End || At(terminator) || (terminator2 != "" && At(terminator2))) break;
                list.Add(Statement());
                if (Peek.Kind == TokenKind.End || At(terminator) || (terminator2 != "" && At(terminator2))) break;
                if (!At(";")) throw Error($"expected ';' but found {Peek}");
            }
            return list;
        }

        private Stmt Statement()
        {
            var line = Peek.Line;
            if (Peek.Kind == TokenKind.Ident)
            {
                switch (Peek.Text)
                {
                    case "begin":
                        Next();
                        var stmts = StatementList("end");
                        Expect("end");
                        return new Block(line, stmts);
                    case "if":
                    {
                        Next();
                        var cond = Expression();
                        Expect("then");
                        var then = At(";") || At("else") ? new Block(line, new List<Stmt>()) : Statement();
                        Stmt? els = null;
                        if (Accept("else")) els = At(";") || At("end") ? new Block(line, new List<Stmt>()) : Statement();
                        return new If(line, cond, then, els);
                    }
                    case "case": return CaseStmt();
                    case "for":
                    {
                        Next();
                        var label = LoopLabel();
                        Accept("var");
                        var v = Ident();
                        Expect(":=");
                        var from = Expression();
                        var down = Accept("downto");
                        if (!down) Expect("to");
                        var to = Expression();
                        Expect("do");
                        return new For(line, v, from, to, down, Statement()) { Label = label };
                    }
                    case "while":
                    {
                        Next();
                        var label = LoopLabel();
                        var cond = Expression();
                        Expect("do");
                        return new While(line, cond, Statement()) { Label = label };
                    }
                    case "repeat":
                    {
                        Next();
                        var body = StatementList("until");
                        Expect("until");
                        return new Repeat(line, new Block(line, body), Expression());
                    }
                    case "try":
                    {
                        Next();
                        var body = StatementList("except", "finally");
                        var isFinally = Next().Text == "finally";
                        var handler = StatementList("end");
                        Expect("end");
                        return new Try(line, new Block(line, body), new Block(line, handler), isFinally);
                    }
                    case "exit":
                        Next();
                        Expr? value = null;
                        if (Accept("(")) { if (!At(")")) value = Expression(); Expect(")"); }
                        return new Jump(line, JumpKind.Exit, value);
                    case "break":
                    {
                        Next();
                        string? label = null;
                        if (Accept("(")) { label = Ident(); Expect(")"); }
                        return new Jump(line, JumpKind.Break, null) { Label = label };
                    }
                    case "continue": Next(); return new Jump(line, JumpKind.Continue, null);
                    case "type": return TypeDeclStmt();
                    case "var": Next(); return VarDeclRest(line);
                    case "const": Next(); return ConstRest(line);
                    case "procedure":
                    case "function":
                        var r = RoutineDef();
                        _p--; // RoutineDef consumed the ';' after 'end'; leave it for the statement list
                        if (!At(";")) _p++;
                        return new RoutineDecl(r);
                }
            }
            if (At(";") || At("end")) return new Block(line, new List<Stmt>());

            var target = Expression();
            if (At(":=") || At("+=") || At("-=") || At("*=") || At("/="))
            {
                var op = Next().Text;
                return new Assign(line, target, op, Expression());
            }
            return new ExprStmt(line, target);
        }

        private Stmt CaseStmt()
        {
            var line = Expect("case").Line;
            var selector = Expression();
            Expect("of");
            var arms = new List<CaseArm>();
            Block? els = null;
            while (true)
            {
                while (Accept(";")) { }
                if (Accept("end")) break;
                if (Accept("else"))
                {
                    els = new Block(Peek.Line, StatementList("end"));
                    Expect("end");
                    break;
                }
                var labels = new List<CaseLabel>();
                do
                {
                    var lo = Expression();
                    labels.Add(new CaseLabel(lo, Accept("..") ? Expression() : null));
                } while (Accept(","));
                Expect(":");
                var body = At(";") ? new Block(Peek.Line, new List<Stmt>()) : Statement();
                arms.Add(new CaseArm(labels, body));
            }
            return new Case(line, selector, arms, els);
        }

        // ---- expressions (Pascal precedence) ----

        private Expr Expression()
        {
            var left = Additive();
            while (At("=") || At("<>") || At("<") || At(">") || At("<=") || At(">=") || At("in") || At("is"))
            {
                var t = Next();
                left = new Binary(t.Line, t.Text, left, Additive());
            }
            return left;
        }

        private Expr Additive()
        {
            var left = Multiplicative();
            while (At("+") || At("-") || At("or") || At("xor"))
            {
                var t = Next();
                left = new Binary(t.Line, t.Text, left, Multiplicative());
            }
            return left;
        }

        private Expr Multiplicative()
        {
            var left = UnaryExpr();
            while (At("*") || At("/") || At("div") || At("mod") || At("and") || At("shl") || At("shr") || At("as"))
            {
                var t = Next();
                left = new Binary(t.Line, t.Text, left, UnaryExpr());
            }
            return left;
        }

        private Expr UnaryExpr()
        {
            if (At("not") || At("-") || At("+") || At("@"))
            {
                var t = Next();
                return new Unary(t.Line, t.Text, UnaryExpr());
            }
            return Postfix(Primary());
        }

        private Expr Primary()
        {
            var t = Peek;
            switch (t.Kind)
            {
                case TokenKind.Int:
                case TokenKind.Float:
                case TokenKind.String:
                    Next();
                    return new Literal(t.Line, t.Value);
                case TokenKind.Ident:
                    Next();
                    return new Name(t.Line, t.Text);
            }
            if (Accept("("))
            {
                var e = Expression();
                if (Accept(":=")) e = new Binary(t.Line, ":=", e, Expression()); // (Result := f(x)) <> 0
                Expect(")");
                return e;
            }
            if (Accept("["))
            {
                var items = new List<CaseLabel>();
                while (!At("]"))
                {
                    var lo = Expression();
                    items.Add(new CaseLabel(lo, Accept("..") ? Expression() : null));
                    if (!Accept(",")) break;
                }
                Expect("]");
                return new SetLiteral(t.Line, items);
            }
            throw Error($"unexpected {t}");
        }

        private Expr Postfix(Expr e)
        {
            while (true)
            {
                if (At("."))
                {
                    // "1..5" never reaches here: '..' is its own token
                    Next();
                    e = new Member(Peek.Line, e, Ident());
                }
                else if (At("["))
                {
                    var line = Next().Line;
                    do { e = new Index(line, e, Expression()); } while (Accept(","));
                    Expect("]");
                }
                else if (At("("))
                {
                    var line = Next().Line;
                    var args = new List<Expr>();
                    while (!At(")"))
                    {
                        args.Add(Expression());
                        Accept(","); // the game's compiler accepts a missing comma between arguments
                    }
                    Expect(")");
                    e = new Call(line, e, args);
                }
                else return e;
            }
        }
    }
}

using System.Collections.Generic;

namespace Hussars.Formats.Script
{
    // ---- types ----

    public abstract class TypeRef { }

    /// <summary>integer, float, string, boolean, pointer, ... or the name of a record/class type.</summary>
    public sealed class NamedType : TypeRef
    {
        public NamedType(string name) { Name = name; }
        public string Name { get; }
        public override string ToString() => Name;
    }

    /// <summary>array [Lo..Hi] of Element.</summary>
    public sealed class ArrayType : TypeRef
    {
        public ArrayType(Expr lo, Expr hi, TypeRef element) { Lo = lo; Hi = hi; Element = element; }
        public Expr Lo { get; }
        public Expr Hi { get; }
        public TypeRef Element { get; }
    }

    public sealed class FieldDecl
    {
        public FieldDecl(string name, TypeRef type) { Name = name; Type = type; }
        public string Name { get; }
        public TypeRef Type { get; }
    }

    /// <summary>A class or record (the scripts use classes as plain value records).</summary>
    public sealed class RecordDecl
    {
        public RecordDecl(string name) { Name = name; }
        public string Name { get; }
        public List<FieldDecl> Fields { get; } = new List<FieldDecl>();
        public Dictionary<string, Routine> Methods { get; } = new Dictionary<string, Routine>();
        public Dictionary<string, Expr> Consts { get; } = new Dictionary<string, Expr>();
        /// <summary>Run on every new instance (the "constructor TName; begin ... end;" body).</summary>
        public Routine? Constructor { get; set; }
        public Dictionary<string, int>? FieldIndex { get; set; }
    }

    public enum ParamMode { Value, Const, Var, Out }

    public sealed class Param
    {
        public Param(string name, ParamMode mode, TypeRef? type, Expr? defaultValue)
        {
            Name = name; Mode = mode; Type = type; Default = defaultValue;
        }
        public string Name { get; }
        public ParamMode Mode { get; }
        public TypeRef? Type { get; }
        public Expr? Default { get; }
    }

    public sealed class Routine
    {
        public Routine(string name, string file, int line) { Name = name; File = file; Line = line; }
        public string Name { get; }
        public string File { get; }
        public int Line { get; }
        public List<Param> Params { get; } = new List<Param>();
        public TypeRef? ReturnType { get; set; }
        /// <summary>Declarations before "begin" (classic var/const sections, nested routines), then the body.</summary>
        public Block Body { get; set; } = new Block(0, new List<Stmt>());
        public override string ToString() => $"{Name} ({File}:{Line})";
    }

    // ---- statements ----

    public abstract class Stmt
    {
        protected Stmt(int line) { Line = line; }
        public int Line { get; }
    }

    public sealed class Block : Stmt
    {
        public Block(int line, List<Stmt> body) : base(line) { Body = body; }
        public List<Stmt> Body { get; }
        /// <summary>Cached by the interpreter: does the block declare anything (and so need its own scope)?</summary>
        internal bool? Declares;
    }

    public sealed class VarDecl : Stmt
    {
        public VarDecl(int line, List<string> names, TypeRef? type, Expr? init) : base(line) { Names = names; Type = type; Init = init; }
        public List<string> Names { get; }
        public TypeRef? Type { get; }
        public Expr? Init { get; }
    }

    public sealed class ConstDecl : Stmt
    {
        public ConstDecl(int line, string name, Expr value) : base(line) { Name = name; Value = value; }
        public string Name { get; }
        public Expr Value { get; }
    }

    public sealed class RoutineDecl : Stmt
    {
        public RoutineDecl(Routine routine) : base(routine.Line) { Routine = routine; }
        public Routine Routine { get; }
    }

    /// <summary>A type declared inside a routine.</summary>
    public sealed class TypeDeclStmt : Stmt
    {
        public TypeDeclStmt(int line, string name, RecordDecl? record, TypeRef? alias) : base(line) { Name = name; Record = record; Alias = alias; }
        public string Name { get; }
        public RecordDecl? Record { get; }
        public TypeRef? Alias { get; }
    }

    public sealed class Assign : Stmt
    {
        public Assign(int line, Expr target, string op, Expr value) : base(line) { Target = target; Op = op; Value = value; }
        public Expr Target { get; }
        /// <summary>":=", "+=", "-=", "*=" or "/=".</summary>
        public string Op { get; }
        public Expr Value { get; }
    }

    public sealed class ExprStmt : Stmt
    {
        public ExprStmt(int line, Expr expr) : base(line) { Expr = expr; }
        public Expr Expr { get; }
    }

    public sealed class If : Stmt
    {
        public If(int line, Expr cond, Stmt then, Stmt? @else) : base(line) { Cond = cond; Then = then; Else = @else; }
        public Expr Cond { get; }
        public Stmt Then { get; }
        public Stmt? Else { get; }
    }

    public sealed class CaseLabel
    {
        public CaseLabel(Expr lo, Expr? hi) { Lo = lo; Hi = hi; }
        public Expr Lo { get; }
        public Expr? Hi { get; }
    }

    public sealed class CaseArm
    {
        public CaseArm(List<CaseLabel> labels, Stmt body) { Labels = labels; Body = body; }
        public List<CaseLabel> Labels { get; }
        public Stmt Body { get; }
    }

    public sealed class Case : Stmt
    {
        public Case(int line, Expr selector, List<CaseArm> arms, Block? @else) : base(line) { Selector = selector; Arms = arms; Else = @else; }
        public Expr Selector { get; }
        public List<CaseArm> Arms { get; }
        public Block? Else { get; }
    }

    public sealed class For : Stmt
    {
        public For(int line, string var, Expr from, Expr to, bool down, Stmt body) : base(line)
        {
            Var = var; From = from; To = to; Down = down; Body = body;
        }
        public string Var { get; }
        public string? Label { get; set; }
        public Expr From { get; }
        public Expr To { get; }
        public bool Down { get; }
        public Stmt Body { get; }
    }

    public sealed class While : Stmt
    {
        public While(int line, Expr cond, Stmt body) : base(line) { Cond = cond; Body = body; }
        public string? Label { get; set; }
        public Expr Cond { get; }
        public Stmt Body { get; }
    }

    public sealed class Repeat : Stmt
    {
        public Repeat(int line, Block body, Expr until) : base(line) { Body = body; Until = until; }
        public Block Body { get; }
        public Expr Until { get; }
    }

    public sealed class Try : Stmt
    {
        public Try(int line, Block body, Block handler, bool isFinally) : base(line) { Body = body; Handler = handler; IsFinally = isFinally; }
        public Block Body { get; }
        public Block Handler { get; }
        public bool IsFinally { get; }
    }

    public enum JumpKind { Exit, Break, Continue }

    public sealed class Jump : Stmt
    {
        public Jump(int line, JumpKind kind, Expr? value) : base(line) { Kind = kind; Value = value; }
        public JumpKind Kind { get; }
        public Expr? Value { get; }
        /// <summary>break(LABEL): leave the loop with that label.</summary>
        public string? Label { get; set; }
    }

    // ---- expressions ----

    public abstract class Expr
    {
        protected Expr(int line) { Line = line; }
        public int Line { get; }
    }

    public sealed class Literal : Expr
    {
        public Literal(int line, object? value) : base(line) { Value = value; }
        public object? Value { get; }
    }

    public sealed class Name : Expr
    {
        public Name(int line, string id) : base(line) { Id = id; }
        public string Id { get; }
    }

    public sealed class Member : Expr
    {
        public Member(int line, Expr target, string id) : base(line) { Target = target; Id = id; }
        public Expr Target { get; }
        public string Id { get; }
    }

    public sealed class Index : Expr
    {
        public Index(int line, Expr target, Expr index) : base(line) { Target = target; IndexExpr = index; }
        public Expr Target { get; }
        public Expr IndexExpr { get; }
    }

    public sealed class Call : Expr
    {
        public Call(int line, Expr callee, List<Expr> args) : base(line) { Callee = callee; Args = args; }
        public Expr Callee { get; }
        public List<Expr> Args { get; }
    }

    public sealed class Unary : Expr
    {
        public Unary(int line, string op, Expr operand) : base(line) { Op = op; Operand = operand; }
        public string Op { get; }
        public Expr Operand { get; }
    }

    public sealed class Binary : Expr
    {
        public Binary(int line, string op, Expr left, Expr right) : base(line) { Op = op; Left = left; Right = right; }
        public string Op { get; }
        public Expr Left { get; }
        public Expr Right { get; }
    }

    /// <summary>[a, b, c..d], used with "in".</summary>
    public sealed class SetLiteral : Expr
    {
        public SetLiteral(int line, List<CaseLabel> items) : base(line) { Items = items; }
        public List<CaseLabel> Items { get; }
    }

    /// <summary>A parsed script file.</summary>
    public sealed class ScriptUnit
    {
        public ScriptUnit(string file) { File = file; }
        public string File { get; }
        public List<RecordDecl> Records { get; } = new List<RecordDecl>();
        public Dictionary<string, TypeRef> Aliases { get; } = new Dictionary<string, TypeRef>();
        public List<VarDecl> Globals { get; } = new List<VarDecl>();
        public List<ConstDecl> Consts { get; } = new List<ConstDecl>();
        public List<Routine> Routines { get; } = new List<Routine>();
        public List<Stmt> TopLevel { get; } = new List<Stmt>();
        /// <summary>Declarations the parser could not read; they were skipped.</summary>
        public List<string> Errors { get; } = new List<string>();
    }
}

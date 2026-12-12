using System.Collections.Generic;
using System.Linq;
using Hussars.Formats.Script;
using Xunit;

namespace Hussars.Tests
{
    /// <summary>The DWScript subset, on small scripts written for these tests (no game content).</summary>
    public sealed class ScriptInterpreterTests
    {
        private static Interpreter Load(string source, string? global = null)
        {
            var vm = new Interpreter();
            if (global != null) ScriptProject.LoadGlobalFile(vm, global, "test.global", new List<string>());
            var unit = Parser.ParseUnit(source, "test.script");
            Assert.Empty(unit.Errors);
            vm.Load(unit);
            return vm;
        }

        private static object? Run(string body, string decls = "")
        {
            var vm = Load(decls + "\nfunction Test : Variant;\nbegin\n" + body + "\nend;\n");
            return vm.Call("Test");
        }

        [Fact]
        public void LexerHandlesCommentsStringsAndRanges()
        {
            var tokens = Lexer.Tokenize("x := {c} 'it''s'#13 + (* c *) 1.5; // c\n a[0..9]", "t");
            var texts = tokens.Select(t => t.Kind == TokenKind.String ? "S:" + t.Value : t.Text).ToList();
            Assert.Equal(new[] { "x", ":=", "S:it's\r", "+", "1.5", ";", "a", "[", "0", "..", "9", "]", "" }, texts);
            Assert.Equal(2, tokens[6].Line);
        }

        [Fact]
        public void PascalPrecedenceOrBindsTighterThanEquals()
        {
            // "1 = 0 or 1" is "1 = (0 or 1)" in Pascal
            Assert.Equal(true, Run("Result := 1 = 0 or 1;"));
            Assert.Equal(7L, Run("Result := 1 + 2 * 3;"));
            Assert.Equal(2.5, Run("Result := 5 / 2;"));
            Assert.Equal(2L, Run("Result := 5 div 2;"));
            Assert.Equal(1L, Run("Result := 5 mod 2;"));
            Assert.Equal(8L, Run("Result := 1 shl 3;"));
        }

        [Fact]
        public void AndShortCircuits()
        {
            // the right side would fail (unknown function) if it were evaluated
            Assert.Equal(false, Run("Result := (1 = 2) and Boom();"));
        }

        [Fact]
        public void CaseWithStringsListsRangesAndElse()
        {
            const string decls = @"
function Pick(s : String; n : Integer) : Integer;
begin
   case s of
      'a', 'b' : Result := 1;
      'c' : begin
         case n of
            1..3 : Result := 2;
         else
            Result := 3;
         end;
      end;
   else
      Result := 4;
   end;
end;";
            Assert.Equal(1L, Run("Result := Pick('b', 0);", decls));
            Assert.Equal(2L, Run("Result := Pick('c', 3);", decls));
            Assert.Equal(3L, Run("Result := Pick('c', 9);", decls));
            Assert.Equal(4L, Run("Result := Pick('z', 0);", decls));
        }

        [Fact]
        public void LoopsBreakContinueAndLabelledBreak()
        {
            Assert.Equal(6L, Run("var i, s : Integer; for i := 3 downto 1 do s := s + i; Result := s;"));
            Assert.Equal(4L, Run("var i, s : Integer; for i := 0 to 9 do begin if i = 2 then continue; if i = 4 then break; s := s + i; end; Result := s;")); // 0+1+3
            Assert.Equal(3L, Run("var i : Integer; repeat i := i + 1; until i >= 3; Result := i;"));
            Assert.Equal(11L, Run(@"
var i, j, n : Integer;
for [MAIN]i := 0 to 9 do
   for j := 0 to 9 do
   begin
      n := n + 1;
      if (i = 1) and (j = 0) then break(MAIN);
   end;
Result := n;"));
        }

        [Fact]
        public void NestedRoutinesSeeParentLocalsAndVarParamsWriteBack()
        {
            Assert.Equal(15L, Run(@"
var total : Integer = 5;
procedure AddTo(var x : Integer; amount : Integer);
begin
   x := x + amount;
end;
procedure Bump();
begin
   total := total + 1;
end;
AddTo(total, 9);
Bump;
Result := total;"));
        }

        [Fact]
        public void FunctionResultExitAndAssignToName()
        {
            const string decls = @"
function Twice(x : Integer) : Integer;
begin
   Twice := x * 2;
end;
function FirstOver(limit : Integer) : Integer;
begin
   var i : Integer;
   for i := 0 to 100 do
      if i > limit then begin Result := i; exit; end;
   Result := -1;
end;";
            Assert.Equal(8L, Run("Result := Twice(4);", decls));
            Assert.Equal(6L, Run("Result := FirstOver(5);", decls));
        }

        [Fact]
        public void ClassesAreValueRecordsWithConstructorDefaults()
        {
            var vm = Load(@"
type TWeapon = class
   damage : Integer;
   pause : Float;
end;
type TUnit = class
   hp : Integer;
   speed : Float;
   weapon : array [0..1] of TWeapon;
   procedure Create();
   begin
      hp := 10;
      speed := 32;
   end;
   constructor TUnit; begin Create; end;
end;
function Test : Integer;
begin
   var a, b : TUnit;
   a.weapon[1].damage := 7;
   b := a;            // copy, not alias
   b.hp := 99;
   b.weapon[1].damage := 1;
   Result := a.hp * 100 + a.weapon[1].damage;
end;");
            Assert.Equal(1007L, vm.Call("Test"));
            var unit = vm.New("TUnit");
            Assert.Equal(32.0, unit["speed"]); // Integer literal stored into a Float field
        }

        [Fact]
        public void GameDialectQuirks()
        {
            // missing comma between arguments, missing ';' after a field at line end, local types,
            // assignment inside an expression
            var vm = Load(@"
type TPair = class
   a : Integer
   b : Integer;
end;
function Sum(x, y, z : Integer) : Integer;
begin
   Result := x + y + z;
end;
function Test : Integer;
begin
   type TLocal = class
      v : Integer;
   end;
   var l : TLocal;
   var p : TPair;
   l.v := Sum(1, 2 3);
   if (p.b := l.v) <> 0 then
      Result := p.b;
end;");
            Assert.Equal(6L, vm.Call("Test"));
        }

        [Fact]
        public void StringBuiltinsAreOneBased()
        {
            Assert.Equal("spa", Run("var s : String = 'pikemanspa'; Result := SubStr(s, StrLength(s)-2, 3);"));
            Assert.Equal(true, Run("Result := StrExists('lightcavalrydip', 'dip');"));
            Assert.Equal("b", Run("Result := GetDelimiterStringByIndex('a.b.c', 46, 34, 1);"));
        }

        [Fact]
        public void NativeListsBehaveLikeTheScriptLists()
        {
            Assert.Equal(2L, Run("var l : TIntegerList; l.Add(5); l.Add(6); l.Add(7); l.Delete(0); Result := l.GetCount;"));
            Assert.Equal(7L, Run("var l : TIntegerList; l.Add(5); l.Add(7); Result := l.Get(l.IndexOf(7));"));
        }

        [Fact]
        public void UnknownEngineFunctionNamesItself()
        {
            var e = Assert.Throws<ScriptException>(() => Run("Result := GetGameObjectHandle(1);"));
            Assert.Contains("getgameobjecthandle", e.Message);
            Assert.Contains("test.script:", e.Message);
        }

        [Fact]
        public void GlobalFileConstantsStructsAndGlobals()
        {
            const string global = @"
section.begin
   gc_count = 3;
   gc_last = gc_count - 1;
   gc_ratio = 1/2;
section.end
section.begin
   TCountry : struct.begin
      sid = String
      members = String[gc_count]
   struct.end
   gCountry = TCountry[2]
section.end
section.begin
   framework = .\data\scripts\dmscript.source
section.end";
            var vm = Load("procedure Init; begin gCountry[1].members[gc_last] := 'x'; end;", global);
            vm.Call("Init");
            Assert.Equal(0.5, vm.Global("gc_ratio"));
            var countries = (ArrayValue)vm.Global("gCountry")!;
            Assert.Equal(2, countries.Length);
            var plain = ScriptExport.ToPlain((RecordValue)countries[1]!);
            Assert.Equal(new object?[] { "", "", "x" }, ((List<object?>)plain["members"]!).ToArray());
            var empty = ScriptExport.ToPlain((RecordValue)countries[0]!);
            Assert.Empty((List<object?>)empty["members"]!); // trailing empty entries are dropped
        }
    }
}

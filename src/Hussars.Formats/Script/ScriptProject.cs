using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Hussars.Formats.Script
{
    /// <summary>
    /// Loads the game's script project into an <see cref="Interpreter"/>:
    /// dmscript.global (constants, struct types, global variables), then the files listed in
    /// dmscript.source in order, then its "Code" initialisation block.
    /// Nothing is executed beyond that; callers run the routines they need.
    /// </summary>
    public sealed class ScriptProject
    {
        private ScriptProject(Interpreter vm) { Interpreter = vm; }

        public Interpreter Interpreter { get; }
        public List<ScriptUnit> Units { get; } = new List<ScriptUnit>();
        /// <summary>Parse problems and failed init lines. Empty for the current game version.</summary>
        public List<string> Problems { get; } = new List<string>();

        /// <param name="scriptsDir">The install's data/scripts folder.</param>
        public static ScriptProject Load(string scriptsDir)
        {
            var project = new ScriptProject(new Interpreter());
            var vm = project.Interpreter;
            LoadGlobalFile(vm, GameEncoding.ReadText(Path.Combine(scriptsDir, "dmscript.global")), "dmscript.global", project.Problems);

            var source = GameEncoding.ReadText(Path.Combine(scriptsDir, "dmscript.source"));
            var files = SourceFiles(scriptsDir);
            var parsed = new ScriptUnit[files.Count];
            Parallel.For(0, files.Count, i => parsed[i] = Parser.ParseUnit(GameEncoding.ReadText(files[i]), Path.GetFileName(files[i])));
            foreach (var unit in parsed)
            {
                project.Problems.AddRange(unit.Errors);
                vm.Load(unit);
                project.Units.Add(unit);
            }

            // "[*] = ;gbool_use_nomeleeminradius := True;" one statement per line
            foreach (var line in ListEntries(source, "Code"))
            {
                var code = line.TrimStart(';').Trim();
                if (code.Length == 0 || code.StartsWith("//")) continue;
                try
                {
                    vm.Run(Parser.ParseStatements(code, "dmscript.source"), "dmscript.source");
                }
                catch (ScriptException e)
                {
                    project.Problems.Add($"dmscript.source init '{code}': {e.Message}");
                }
            }
            return project;
        }

        /// <summary>Full paths of the script files dmscript.source lists, in load order.</summary>
        public static List<string> SourceFiles(string scriptsDir)
        {
            var root = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetFullPath(scriptsDir).TrimEnd('/', '\\')))!; // install root
            var files = new List<string>();
            // entries look like .\data\scripts\lib\unit.script
            foreach (var rel in ListEntries(GameEncoding.ReadText(Path.Combine(scriptsDir, "dmscript.source")), "Files"))
                files.Add(Path.Combine(root, rel.TrimStart('.', '\\').Replace('\\', Path.DirectorySeparatorChar)));
            return files;
        }

        /// <summary>Values of "[*] = value" lines inside "Name : struct.begin ... struct.end".</summary>
        internal static IEnumerable<string> ListEntries(string text, string block)
        {
            var inside = false;
            foreach (var raw in text.Split('\n'))
            {
                var line = raw.Trim();
                if (!inside)
                {
                    inside = Regex.IsMatch(line, $@"^{block}\s*:\s*struct\.begin", RegexOptions.IgnoreCase);
                    continue;
                }
                if (line.StartsWith("struct.end")) yield break;
                var m = Regex.Match(line, @"^\[\*\]\s*=\s?(.*)$");
                if (m.Success) yield return m.Groups[1].Value.Trim();
            }
        }

        /// <summary>
        /// dmscript.global has three sections: constants ("name = expr;"), registers (struct types
        /// "T : struct.begin field = Type[dim] ... struct.end" and globals "name = Type[dim]"), and
        /// framework paths (ignored).
        /// </summary>
        public static void LoadGlobalFile(Interpreter vm, string text, string file, List<string> problems)
        {
            var t = Lexer.Tokenize(text, file);
            var p = 0;
            var section = 0;
            bool IsDotted(int at, string a, string b) =>
                at + 2 < t.Count && t[at].Is(a) && t[at + 1].Is(".") && t[at + 2].Is(b);

            while (t[p].Kind != TokenKind.End)
            {
                if (IsDotted(p, "section", "begin")) { section++; p += 3; continue; }
                if (IsDotted(p, "section", "end")) { p += 3; continue; }
                if (section == 1 && t[p].Kind == TokenKind.Ident && t[p + 1].Is("="))
                {
                    var name = t[p].Text;
                    var start = p;
                    p += 2;
                    try
                    {
                        vm.AddConstant(name, Parser.ParseExpression(t, ref p, file));
                        if (t[p].Is(";")) p++;
                    }
                    catch (ScriptException e)
                    {
                        problems.Add(e.Message);
                        p = start + 2;
                        while (t[p].Kind != TokenKind.End && !t[p].Is(";")) p++;
                        p++;
                    }
                    continue;
                }
                if (section == 2 && t[p].Kind == TokenKind.Ident && t[p + 1].Is(":") && IsDotted(p + 2, "struct", "begin"))
                {
                    var rec = new RecordDecl(t[p].Text);
                    p += 5;
                    while (t[p].Kind != TokenKind.End && !IsDotted(p, "struct", "end"))
                    {
                        if (t[p].Kind == TokenKind.Ident && t[p + 1].Is("="))
                        {
                            var field = t[p].Text;
                            p += 2;
                            rec.Fields.Add(new FieldDecl(field, StructType(t, ref p, file)));
                        }
                        else p++;
                    }
                    p += 3;
                    vm.AddRecord(rec);
                    continue;
                }
                if (section == 2 && t[p].Kind == TokenKind.Ident && t[p + 1].Is("="))
                {
                    var name = t[p].Text;
                    p += 2;
                    vm.AddGlobal(name, StructType(t, ref p, file));
                    continue;
                }
                p++;
            }
        }

        // "Integer", "Boolean[gc_h][gc_w]" -> array [0..gc_h-1] of array [0..gc_w-1] of Boolean
        private static TypeRef StructType(List<Token> t, ref int p, string file)
        {
            var line = t[p].Line;
            TypeRef type = new NamedType(t[p++].Text);
            var dims = new List<Expr>();
            while (t[p].Is("["))
            {
                p++;
                dims.Add(Parser.ParseExpression(t, ref p, file));
                p++; // ]
            }
            for (var i = dims.Count - 1; i >= 0; i--)
                type = new ArrayType(new Literal(line, 0L), new Binary(line, "-", dims[i], new Literal(line, 1L)), type);
            return type;
        }
    }
}

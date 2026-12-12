using System;
using System.Globalization;

namespace Hussars.Formats.Script
{
    /// <summary>
    /// Engine functions the setup scripts need, reimplemented from their names and how the scripts
    /// use them. Anything touching the live game world is deliberately absent.
    /// </summary>
    internal static class Natives
    {
        public static void Register(Interpreter vm)
        {
            static long L(object? v) => Interpreter.ToLong(v);
            static double D(object? v) => Interpreter.ToDouble(v);
            static string S(object? v) => Interpreter.ToStr(v);

            // strings (1-based like Pascal)
            vm.AddNative("IntToStr", a => S(L(a[0])));
            vm.AddNative("FloatToStr", a => S(D(a[0])));
            vm.AddNative("BoolToStr", a => (bool)a[0]! ? "True" : "False");
            vm.AddNative("StrToInt", a => long.Parse(S(a[0]).Trim(), CultureInfo.InvariantCulture));
            vm.AddNative("StrToIntDef", a => long.TryParse(S(a[0]).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : L(a[1]));
            vm.AddNative("StrToFloat", a => double.Parse(S(a[0]).Trim(), CultureInfo.InvariantCulture));
            vm.AddNative("StrLength", a => (long)S(a[0]).Length);
            vm.AddNative("Length", a => a[0] is ArrayValue arr ? arr.Length : (long)S(a[0]).Length);
            vm.AddNative("StrExists", a => S(a[0]).IndexOf(S(a[1]), StringComparison.Ordinal) >= 0);
            vm.AddNative("StrPos", a => (long)(S(a[1]).IndexOf(S(a[0]), StringComparison.Ordinal) + 1));
            vm.AddNative("Pos", a => (long)(S(a[1]).IndexOf(S(a[0]), StringComparison.Ordinal) + 1));
            vm.AddNative("SubStr", a => Copy(S(a[0]), L(a[1]), L(a[2])));
            vm.AddNative("Copy", a => Copy(S(a[0]), L(a[1]), a.Length > 2 ? L(a[2]) : int.MaxValue));
            vm.AddNative("LowerCase", a => S(a[0]).ToLowerInvariant());
            vm.AddNative("UpperCase", a => S(a[0]).ToUpperInvariant());
            vm.AddNative("Trim", a => S(a[0]).Trim());
            vm.AddNative("SameText", a => string.Equals(S(a[0]), S(a[1]), StringComparison.OrdinalIgnoreCase));
            vm.AddNative("Chr", a => ((char)L(a[0])).ToString());
            vm.AddNative("Ord", a => a[0] is string s ? (s.Length > 0 ? s[0] : 0L) : L(a[0]));

            // "a|b|c" split on a delimiter character code, quotes protect delimiters
            vm.AddNative("GetDelimiterStringCount", a => (long)SplitDelimited(S(a[0]), (char)L(a[1]), (char)L(a[2])).Count);
            vm.AddNative("GetDelimiterStringByIndex", a =>
            {
                var parts = SplitDelimited(S(a[0]), (char)L(a[1]), (char)L(a[2]));
                var i = (int)L(a[3]);
                return i >= 0 && i < parts.Count ? parts[i] : "";
            });

            // maths
            vm.AddNative("Floor", a => (long)Math.Floor(D(a[0])));
            vm.AddNative("Ceil", a => (long)Math.Ceiling(D(a[0])));
            vm.AddNative("Round", a => (long)Math.Round(D(a[0]), MidpointRounding.ToEven)); // Delphi rounds half to even
            vm.AddNative("Trunc", a => (long)Math.Truncate(D(a[0])));
            vm.AddNative("Frac", a => D(a[0]) - Math.Truncate(D(a[0])));
            vm.AddNative("Abs", a => a[0] is long l ? (object)Math.Abs(l) : Math.Abs(D(a[0])));
            vm.AddNative("Sqr", a => a[0] is long l ? (object)(l * l) : D(a[0]) * D(a[0]));
            vm.AddNative("Sqrt", a => Math.Sqrt(D(a[0])));
            vm.AddNative("Power", a => Math.Pow(D(a[0]), D(a[1])));
            vm.AddNative("Min", a => a[0] is long x && a[1] is long y ? (object)Math.Min(x, y) : Math.Min(D(a[0]), D(a[1])));
            vm.AddNative("Max", a => a[0] is long x && a[1] is long y ? (object)Math.Max(x, y) : Math.Max(D(a[0]), D(a[1])));
            vm.AddNative("Sin", a => Math.Sin(D(a[0])));
            vm.AddNative("Cos", a => Math.Cos(D(a[0])));
            vm.AddNative("Pi", a => Math.PI);

            // logging: kept so importer problems are visible
            vm.AddNative("Log", a => { vm.Log.Add(S(a[0])); return null; });
            vm.AddNative("ErrorLog", a => { vm.Log.Add("error: " + S(a[0])); return null; });
        }

        internal static System.Collections.Generic.List<string> SplitDelimited(string s, char delimiter, char quote)
        {
            var parts = new System.Collections.Generic.List<string>();
            if (s.Length == 0) return parts;
            var sb = new System.Text.StringBuilder();
            var quoted = false;
            foreach (var c in s)
            {
                if (c == quote) { quoted = !quoted; continue; }
                if (c == delimiter && !quoted) { parts.Add(sb.ToString()); sb.Clear(); continue; }
                sb.Append(c);
            }
            parts.Add(sb.ToString());
            return parts;
        }

        private static string Copy(string s, long start, long count)
        {
            var from = (int)Math.Max(0, start - 1);
            if (from >= s.Length || count <= 0) return "";
            return s.Substring(from, (int)Math.Min(count, s.Length - from));
        }
    }
}

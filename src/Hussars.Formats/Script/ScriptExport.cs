using System.Collections.Generic;

namespace Hussars.Formats.Script
{
    /// <summary>
    /// Converts script values to plain data: records become field-name dictionaries (declaration order),
    /// arrays become lists with trailing empty entries dropped (indices stay meaningful), scalars stay
    /// long/double/bool/string.
    /// </summary>
    public static class ScriptExport
    {
        public static object? ToPlain(object? value)
        {
            switch (value)
            {
                case RecordValue r:
                {
                    var d = new Dictionary<string, object?>();
                    foreach (var f in r.Decl.Fields) d[f.Name] = ToPlain(r[f.Name]);
                    return d;
                }
                case ArrayValue a:
                {
                    var list = new List<object?>();
                    foreach (var item in a.Items()) list.Add(ToPlain(item));
                    var n = list.Count;
                    while (n > 0 && IsEmpty(list[n - 1])) n--;
                    list.RemoveRange(n, list.Count - n);
                    return list;
                }
                case NativeList nl:
                    return nl.Items.ConvertAll(ToPlain);
                default:
                    return value;
            }
        }

        public static Dictionary<string, object?> ToPlain(RecordValue record) => (Dictionary<string, object?>)ToPlain((object)record)!;

        /// <summary>Default value: nil, 0, 0.0, '', False, an empty list, or a record of empty fields.</summary>
        public static bool IsEmpty(object? v) => v switch
        {
            null => true,
            long l => l == 0,
            double d => d == 0,
            string s => s.Length == 0,
            bool b => !b,
            List<object?> list => list.Count == 0,
            Dictionary<string, object?> dict => AllEmpty(dict.Values),
            _ => false,
        };

        private static bool AllEmpty(IEnumerable<object?> values)
        {
            foreach (var v in values)
                if (!IsEmpty(v)) return false;
            return true;
        }
    }
}

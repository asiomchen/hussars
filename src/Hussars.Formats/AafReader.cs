using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Hussars.Formats
{
    /// <summary>A named frame range of an animation track (32 frames = 1 game-second).</summary>
    public sealed class AnimationClip
    {
        public AnimationClip(string name, int start, int end, string mode)
        {
            Name = name;
            Start = start;
            End = end;
            Mode = mode;
        }

        public string Name { get; }
        public int Start { get; }
        public int End { get; }
        /// <summary>Blend mode as written in the file, e.g. "morph".</summary>
        public string Mode { get; }
    }

    /// <summary>
    /// data/animations/aaf/*.aaf: a text file "AAF", a clip count, then one line per clip:
    /// <c>"walk",1,24,morph</c>.
    /// </summary>
    public static class AafReader
    {
        private static readonly Regex Line = new Regex("^\"([^\"]*)\"\\s*,\\s*(-?\\d+)\\s*,\\s*(-?\\d+)\\s*(?:,\\s*(\\w+))?");

        public static List<AnimationClip> Parse(string text, string file, List<string>? problems = null)
        {
            var lines = text.Replace("\r", "").Split('\n');
            var clips = new List<AnimationClip>();
            if (lines.Length == 0 || lines[0].Trim() != "AAF")
            {
                problems?.Add($"{file}: not an AAF file");
                return clips;
            }
            for (var i = 2; i < lines.Length; i++)
            {
                var l = lines[i].Trim();
                if (l.Length == 0 || l.StartsWith("//")) continue;
                var m = Line.Match(l);
                if (!m.Success)
                {
                    problems?.Add($"{file}:{i + 1}: unreadable clip line");
                    continue;
                }
                clips.Add(new AnimationClip(m.Groups[1].Value,
                    int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture),
                    int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture),
                    m.Groups[4].Value));
            }
            return clips;
        }
    }
}

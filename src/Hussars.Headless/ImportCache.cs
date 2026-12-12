using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Hussars.Importer;

namespace Hussars.Headless
{
    /// <summary>
    /// The import cache: GameData as JSON in the user's application-support folder.
    /// shortcut: JSON lives in Headless (System.Text.Json is built into .NET 10, not into Unity's runtime);
    /// move it into Hussars.Importer when the Unity app starts reading the cache.
    /// </summary>
    public static class ImportCache
    {
        public static string DefaultPath
        {
            get
            {
                var baseDir = RuntimeInformation.IsOSPlatform(OSPlatform.OSX)
                    ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support")
                    : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                return Path.Combine(baseDir, "Hussars", "cache", "gamedata.json");
            }
        }

        private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        };

        public static void Write(GameData data, string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            var tmp = path + ".tmp";
            using (var stream = File.Create(tmp))
                JsonSerializer.Serialize(stream, data, Options);
            File.Move(tmp, path, overwrite: true); // never leave a half-written cache behind
        }

        /// <summary>The fingerprint stored in a cache file, or null if there is no readable cache.</summary>
        public static GameFingerprint? ReadFingerprint(string path)
        {
            if (!File.Exists(path)) return null;
            try
            {
                using var stream = File.OpenRead(path);
                using var doc = JsonDocument.Parse(stream);
                if (!doc.RootElement.TryGetProperty("formatVersion", out var v) || v.GetInt32() != GameData.CurrentFormatVersion)
                    return null;
                return doc.RootElement.GetProperty("fingerprint").Deserialize<GameFingerprint>(Options);
            }
            catch (JsonException)
            {
                return null;
            }
        }
    }
}

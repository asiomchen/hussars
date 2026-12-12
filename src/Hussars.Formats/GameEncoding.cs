using System.IO;
using System.Text;

namespace Hussars.Formats
{
    /// <summary>Text encoding facts for the original data files.</summary>
    public static class GameEncoding
    {
        /// <summary>Script and config files are Windows-1251 with CRLF line endings.</summary>
        public const int ScriptCodePage = 1251;

        // Upper half of Windows-1251 (0x80..0xFF). Built in, so neither .NET nor Unity/Mono
        // needs the CodePages provider. 0x98 is unassigned and maps to U+FFFD.
        private const string Cp1251High =
            "ЂЃ‚ѓ„…†‡€‰Љ‹ЊЌЋЏђ‘’“”•–—�™љ›њќћџ ЎўЈ¤Ґ¦§Ё©Є«¬­®Ї°±Ііґµ¶·ё№є»јЅѕї" +
            "АБВГДЕЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЫЬЭЮЯабвгдежзийклмнопрстуфхцчшщъыьэюя";

        /// <summary>Decodes Windows-1251 bytes.</summary>
        public static string DecodeCp1251(byte[] bytes)
        {
            var chars = new char[bytes.Length];
            for (var i = 0; i < bytes.Length; i++)
            {
                var b = bytes[i];
                chars[i] = b < 0x80 ? (char)b : Cp1251High[b - 0x80];
            }
            return new string(chars);
        }

        /// <summary>
        /// Reads a game text file: UTF-8 if it has a BOM or decodes cleanly as UTF-8, otherwise Windows-1251.
        /// </summary>
        public static string ReadText(string path)
        {
            var bytes = File.ReadAllBytes(path);
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
            try
            {
                return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                return DecodeCp1251(bytes);
            }
        }
    }
}

namespace Hussars.Formats
{
    /// <summary>Text encoding facts for the original data files.</summary>
    public static class GameEncoding
    {
        /// <summary>
        /// Script and config files are Windows-1251 with CRLF line endings.
        /// Reading them needs System.Text.Encoding.CodePages (added in P1).
        /// </summary>
        public const int ScriptCodePage = 1251;
    }
}

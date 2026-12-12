using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Hussars.Formats.Script
{
    public enum TokenKind { Ident, Int, Float, String, Symbol, End }

    /// <summary>One token. <see cref="Text"/> is lower-case for identifiers (Pascal is case-insensitive).</summary>
    public readonly struct Token
    {
        public Token(TokenKind kind, string text, int line, int col, object? value = null)
        {
            Kind = kind;
            Text = text;
            Line = line;
            Col = col;
            Value = value;
        }

        public TokenKind Kind { get; }
        public string Text { get; }
        public int Line { get; }
        /// <summary>0-based column; top-level declarations start at column 0.</summary>
        public int Col { get; }
        /// <summary>long for Int, double for Float, string for String.</summary>
        public object? Value { get; }

        public bool Is(string symbolOrKeyword) =>
            (Kind == TokenKind.Symbol || Kind == TokenKind.Ident) && Text == symbolOrKeyword;

        public override string ToString() => Kind == TokenKind.End ? "end of file" : $"'{Text}'";
    }

    public sealed class ScriptException : Exception
    {
        public ScriptException(string message) : base(message) { }
    }

    /// <summary>Tokenizer for the game's DWScript dialect and for dmscript.global.</summary>
    public static class Lexer
    {
        private static readonly string[] Symbols2 = { ":=", "<>", "<=", ">=", "..", "+=", "-=", "*=", "/=" };

        public static List<Token> Tokenize(string text, string fileName)
        {
            var tokens = new List<Token>(text.Length / 4);
            var i = 0;
            var line = 1;
            var lineStart = 0;
            var n = text.Length;
            while (i < n)
            {
                var c = text[i];
                if (c == '\n') { line++; i++; lineStart = i; continue; }
                if (char.IsWhiteSpace(c)) { i++; continue; }

                // comments
                if (c == '/' && i + 1 < n && text[i + 1] == '/')
                {
                    while (i < n && text[i] != '\n') i++;
                    continue;
                }
                if (c == '{' || (c == '(' && i + 1 < n && text[i + 1] == '*'))
                {
                    var close = c == '{' ? "}" : "*)";
                    var end = text.IndexOf(close, i + 1, StringComparison.Ordinal);
                    if (end < 0) end = n - close.Length;
                    for (var k = i; k < end; k++) if (text[k] == '\n') { line++; lineStart = k + 1; }
                    i = end + close.Length;
                    continue;
                }

                var start = i;
                if (char.IsLetter(c) || c == '_')
                {
                    while (i < n && (char.IsLetterOrDigit(text[i]) || text[i] == '_')) i++;
                    tokens.Add(new Token(TokenKind.Ident, text.Substring(start, i - start).ToLowerInvariant(), line, start - lineStart));
                    continue;
                }
                if (char.IsDigit(c))
                {
                    while (i < n && char.IsDigit(text[i])) i++;
                    var isFloat = false;
                    // "1.5" is a float, "0..9" is a range
                    if (i + 1 < n && text[i] == '.' && char.IsDigit(text[i + 1]))
                    {
                        isFloat = true;
                        i++;
                        while (i < n && char.IsDigit(text[i])) i++;
                    }
                    if (i < n && (text[i] == 'e' || text[i] == 'E') &&
                        i + 1 < n && (char.IsDigit(text[i + 1]) || ((text[i + 1] == '-' || text[i + 1] == '+') && i + 2 < n && char.IsDigit(text[i + 2]))))
                    {
                        isFloat = true;
                        i += 2;
                        while (i < n && char.IsDigit(text[i])) i++;
                    }
                    var s = text.Substring(start, i - start);
                    tokens.Add(isFloat
                        ? new Token(TokenKind.Float, s, line, start - lineStart, double.Parse(s, CultureInfo.InvariantCulture))
                        : new Token(TokenKind.Int, s, line, start - lineStart, long.Parse(s, CultureInfo.InvariantCulture)));
                    continue;
                }
                if (c == '$' && i + 1 < n && Uri.IsHexDigit(text[i + 1]))
                {
                    i++;
                    while (i < n && Uri.IsHexDigit(text[i])) i++;
                    var hex = text.Substring(start + 1, i - start - 1);
                    tokens.Add(new Token(TokenKind.Int, "$" + hex, line, start - lineStart, long.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture)));
                    continue;
                }
                if (c == '\'' || c == '#')
                {
                    // 'abc', 'it''s', #13, and concatenations like 'a'#13#10'b'
                    var sb = new StringBuilder();
                    while (i < n && (text[i] == '\'' || text[i] == '#'))
                    {
                        if (text[i] == '#')
                        {
                            i++;
                            var ds = i;
                            while (i < n && char.IsDigit(text[i])) i++;
                            if (ds == i) throw new ScriptException($"{fileName}:{line}: bad character code");
                            sb.Append((char)int.Parse(text.Substring(ds, i - ds), CultureInfo.InvariantCulture));
                            continue;
                        }
                        i++;
                        while (true)
                        {
                            if (i >= n || text[i] == '\n') throw new ScriptException($"{fileName}:{line}: unterminated string");
                            if (text[i] == '\'')
                            {
                                if (i + 1 < n && text[i + 1] == '\'') { sb.Append('\''); i += 2; continue; }
                                i++;
                                break;
                            }
                            sb.Append(text[i++]);
                        }
                    }
                    tokens.Add(new Token(TokenKind.String, sb.ToString(), line, start - lineStart, sb.ToString()));
                    continue;
                }
                if (i + 1 < n)
                {
                    var two = text.Substring(i, 2);
                    if (Array.IndexOf(Symbols2, two) >= 0)
                    {
                        tokens.Add(new Token(TokenKind.Symbol, two, line, start - lineStart));
                        i += 2;
                        continue;
                    }
                }
                tokens.Add(new Token(TokenKind.Symbol, c.ToString(), line, start - lineStart));
                i++;
            }
            tokens.Add(new Token(TokenKind.End, "", line, 0));
            return tokens;
        }
    }
}

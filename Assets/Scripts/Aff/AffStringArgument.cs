using System;
using System.Text;

namespace Arcade.Aff
{
    // AFF string arguments. A backslash in a word/path is literal, not a C-style
    // escape (in particular, "\n" is not a newline). Only quote boundaries need
    // special handling: the lexer counts the parity of preceding backslashes.
    internal static class AffStringArgument
    {
        private static readonly char[] Delimiters = { ',', '(', ')', '{', '}', '[', ']', ';', '\'', '"', '\r', '\n' };

        public static string Encode(string value)
        {
            if (string.IsNullOrEmpty(value)) return "\"\"";
            if (!char.IsWhiteSpace(value[0]) && !char.IsWhiteSpace(value[value.Length - 1])
                && !value.StartsWith("//", StringComparison.Ordinal) && value.IndexOfAny(Delimiters) < 0)
                return value;

            var result = new StringBuilder(value.Length + 2).Append('"');
            for (int i = 0; i < value.Length;)
            {
                char c = value[i++];
                if (c == '\\')
                {
                    int start = i - 1;
                    while (i < value.Length && value[i] == '\\') i++;
                    int count = i - start;
                    // Preserve UNC paths and legacy unknown escapes verbatim. Before
                    // a quote (including the closing delimiter), make slash pairs.
                    if (i == value.Length || IsQuote(value[i])) result.Append('\\', count);
                    result.Append('\\', count);
                }
                else
                {
                    if (c == '"') result.Append('\\');
                    result.Append(c);
                }
            }
            return result.Append('"').ToString();
        }

        // Receives the contents of a single- or double-quoted token, excluding delimiters.
        internal static string Decode(ReadOnlySpan<char> value)
        {
            int first = value.IndexOf('\\');
            if (first < 0) return value.ToString();
            var result = new StringBuilder(value.Length);
            result.Append(value.Slice(0, first));
            for (int i = first; i < value.Length;)
            {
                if (value[i] != '\\') { result.Append(value[i++]); continue; }
                int start = i++;
                while (i < value.Length && value[i] == '\\') i++;
                int count = i - start;
                result.Append('\\', i == value.Length || IsQuote(value[i]) ? count / 2 : count);
            }
            return result.ToString();
        }

        private static bool IsQuote(char c) => c == '"' || c == '\'';
    }
}

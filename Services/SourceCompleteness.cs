namespace NinjaTrader_Xen.Services;

internal static class SourceCompleteness
{
    // Structural protection, not compilation: ignore braces in strings and comments.
    internal static bool HasBalancedBraces(string source)
    {
        var depth = 0;
        var sawBrace = false;
        for (var i = 0; i < source.Length; i++)
        {
            var c = source[i];
            var next = i + 1 < source.Length ? source[i + 1] : '\0';
            if (c == '/' && next == '/')
            {
                while (i + 1 < source.Length && source[i + 1] != '\n') i++;
            }
            else if (c == '/' && next == '*')
            {
                var end = source.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (end < 0) return false;
                i = end + 1;
            }
            else if (c is '"' or '\'')
            {
                var verbatim = c == '"' && i > 0 &&
                    (source[i - 1] == '@' || (source[i - 1] == '$' && i > 1 && source[i - 2] == '@'));
                var closed = false;
                while (++i < source.Length)
                {
                    if (!verbatim && source[i] == '\\') { i++; continue; }
                    if (source[i] != c) continue;
                    if (verbatim && i + 1 < source.Length && source[i + 1] == '"') { i++; continue; }
                    closed = true;
                    break;
                }
                if (!closed) return false;
            }
            else if (c == '{') { depth++; sawBrace = true; }
            else if (c == '}' && --depth < 0) return false;
        }
        return sawBrace && depth == 0;
    }
}

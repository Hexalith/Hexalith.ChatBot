using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Hexalith.ChatBot.Server.Queries;

/// <summary>
/// Deterministic HTML and rich-content sanitizer for authorized email conversation context.
/// Strips active content, comments, hidden markup, event handlers, and dangerous URIs, emitting safe plain text.
/// </summary>
internal static partial class EmailContentSanitizer
{
    internal const int MaxSenderOrRecipientLength = 256;
    internal const int MaxSubjectLength = 512;
    internal const int MaxBodyLength = 4000;

    private static readonly HashSet<string> RawTextDropTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "script",
        "style",
        "noscript",
        "title",
    };

    private static readonly HashSet<string> DropBlockTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "script",
        "style",
        "iframe",
        "object",
        "embed",
        "applet",
        "svg",
        "math",
        "noscript",
        "template",
        "form",
        "head",
        "title",
        "meta",
        "link",
        "base",
    };

    private static readonly HashSet<string> BlockBreakTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "br",
        "p",
        "div",
        "li",
        "tr",
        "h1",
        "h2",
        "h3",
        "h4",
        "h5",
        "h6",
        "blockquote",
        "section",
        "article",
        "header",
        "footer",
        "hr",
    };

    /// <summary>Sanitizes permitted email body content (plain text or HTML) into safe plain text.</summary>
    /// <param name="content">The raw permitted email body.</param>
    /// <param name="mediaType">The declared MIME media type (for example, <c>text/html</c> or <c>text/plain</c>).</param>
    /// <returns>Sanitized plain text, or <see langword="null"/> when empty after sanitization.</returns>
    public static string? SanitizeBody(string? content, string? mediaType)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return null;
        }

        string stripped = ShouldStripMarkup(content, mediaType)
            ? StripHtmlToSafeText(content)
            : StripDangerousPlainText(content);

        string normalized = NormalizeMultilineText(stripped, MaxBodyLength);
        return string.IsNullOrWhiteSpace(normalized) ? null : normalized;
    }

    /// <summary>Sanitizes a permitted single-line email field such as subject, sender, or recipient.</summary>
    /// <param name="value">The raw permitted text.</param>
    /// <param name="maxLength">Maximum character length of the sanitized output.</param>
    /// <returns>Sanitized single-line text, or <see langword="null"/> when empty after sanitization.</returns>
    public static string? SanitizeSingleLine(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string stripped = ShouldStripMarkup(value, mediaType: null)
            ? StripHtmlToSafeText(value)
            : StripDangerousPlainText(value);

        string normalized = NormalizeSingleLineText(stripped, maxLength);
        return string.IsNullOrWhiteSpace(normalized) ? null : normalized;
    }

    /// <summary>Sanitizes a safe media-type essence token (for example, <c>text/plain</c> or <c>text/html</c>).</summary>
    /// <param name="mediaType">The raw media-type string.</param>
    /// <returns>Normalized media-type essence, or <see langword="null"/> when invalid.</returns>
    public static string? SanitizeMediaType(string? mediaType)
    {
        if (string.IsNullOrWhiteSpace(mediaType))
        {
            return null;
        }

        string essence = mediaType.Split(';', 2)[0].Trim().ToLowerInvariant();
        return SafeMediaTypeRegex().IsMatch(essence) ? essence : null;
    }

    private static bool ShouldStripMarkup(string value, string? mediaType)
    {
        if (!string.IsNullOrWhiteSpace(mediaType) &&
            mediaType.Contains("html", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return value.Contains('<', StringComparison.Ordinal) ||
            value.Contains("&lt;", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("&#60;", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("&#x3c;", StringComparison.OrdinalIgnoreCase);
    }

    private static string StripHtmlToSafeText(string input)
    {
        string passOne = StripHtmlPass(input);
        string decoded = WebUtility.HtmlDecode(passOne);
        string passTwo = decoded.Contains('<', StringComparison.Ordinal)
            ? StripHtmlPass(decoded)
            : decoded;
        return StripDangerousPlainText(passTwo);
    }

    private static string StripHtmlPass(string input)
    {
        StringBuilder output = new(input.Length);
        Stack<string> suppressedTags = new();
        int i = 0;

        while (i < input.Length)
        {
            if (input[i] == '<')
            {
                // HTML comment <!-- ... -->
                if (i + 3 < input.Length &&
                    input[i + 1] == '!' &&
                    input[i + 2] == '-' &&
                    input[i + 3] == '-')
                {
                    int commentEnd = input.IndexOf("-->", i + 4, StringComparison.Ordinal);
                    i = commentEnd < 0 ? input.Length : commentEnd + 3;
                    continue;
                }

                // CDATA or declaration <! ... > or processing instruction <? ... >
                if (i + 1 < input.Length && (input[i + 1] == '!' || input[i + 1] == '?'))
                {
                    int declEnd = input.IndexOf('>', i + 2);
                    i = declEnd < 0 ? input.Length : declEnd + 1;
                    continue;
                }

                // A '<' not followed by an ASCII tag/closing-tag start (e.g. "SLA < 4 hours", "Budget < $50k")
                // is literal business text, never markup; keep it when outside suppressed blocks.
                if (i + 1 >= input.Length || (!char.IsAsciiLetter(input[i + 1]) && input[i + 1] != '/'))
                {
                    if (suppressedTags.Count == 0)
                    {
                        output.Append(input[i]);
                    }

                    i++;
                    continue;
                }

                if (input[i + 1] == '/' && (i + 2 >= input.Length || !char.IsAsciiLetter(input[i + 2])))
                {
                    if (suppressedTags.Count == 0)
                    {
                        output.Append(input[i]);
                    }

                    i++;
                    continue;
                }

                int tagEnd = FindTagEnd(input, i + 1);
                if (tagEnd < 0)
                {
                    // Unclosed markup-like '<tag...' — drop remainder to avoid partial tag smuggling.
                    break;
                }

                string rawTag = input[(i + 1)..tagEnd].Trim();
                i = tagEnd + 1;
                if (rawTag.Length == 0)
                {
                    continue;
                }

                bool isClosing = rawTag[0] == '/';
                bool isSelfClosing = !isClosing && rawTag[^1] == '/';
                int nameStart = isClosing ? 1 : 0;
                while (nameStart < rawTag.Length && char.IsWhiteSpace(rawTag[nameStart]))
                {
                    nameStart++;
                }

                int nameEnd = nameStart;
                while (nameEnd < rawTag.Length && IsTagNameChar(rawTag[nameEnd]))
                {
                    nameEnd++;
                }

                if (nameEnd == nameStart)
                {
                    continue;
                }

                string tagName = rawTag[nameStart..nameEnd];
                string attributes = nameEnd < rawTag.Length ? rawTag[nameEnd..] : string.Empty;

                if (isClosing)
                {
                    if (suppressedTags.Count > 0 &&
                        string.Equals(suppressedTags.Peek(), tagName, StringComparison.OrdinalIgnoreCase))
                    {
                        _ = suppressedTags.Pop();
                    }
                    else if (suppressedTags.Count == 0 && BlockBreakTags.Contains(tagName))
                    {
                        AppendNewline(output);
                    }

                    continue;
                }

                if (suppressedTags.Count > 0)
                {
                    if (RawTextDropTags.Contains(tagName) && !isSelfClosing)
                    {
                        i = SkipRawTextBlock(input, i, tagName);
                    }
                    else if (!isSelfClosing &&
                        string.Equals(suppressedTags.Peek(), tagName, StringComparison.OrdinalIgnoreCase))
                    {
                        suppressedTags.Push(tagName);
                    }

                    continue;
                }

                if (RawTextDropTags.Contains(tagName))
                {
                    if (!isSelfClosing)
                    {
                        i = SkipRawTextBlock(input, i, tagName);
                    }

                    continue;
                }

                if (DropBlockTags.Contains(tagName) || IsHiddenElement(attributes))
                {
                    if (!isSelfClosing && !IsVoidHtmlTag(tagName))
                    {
                        suppressedTags.Push(tagName);
                    }

                    continue;
                }

                if (BlockBreakTags.Contains(tagName))
                {
                    AppendNewline(output);
                }

                continue;
            }

            if (suppressedTags.Count == 0)
            {
                output.Append(input[i]);
            }

            i++;
        }

        return output.ToString();
    }

    private static int SkipRawTextBlock(string input, int startIndex, string tagName)
    {
        string closePrefix = $"</{tagName}";
        int search = startIndex;
        while (search < input.Length)
        {
            int idx = input.IndexOf(closePrefix, search, StringComparison.OrdinalIgnoreCase);
            if (idx < 0)
            {
                return input.Length;
            }

            int afterName = idx + closePrefix.Length;
            if (afterName < input.Length && (input[afterName] == '>' || char.IsWhiteSpace(input[afterName]) || input[afterName] == '/'))
            {
                int closeEnd = input.IndexOf('>', afterName);
                return closeEnd < 0 ? input.Length : closeEnd + 1;
            }

            search = afterName;
        }

        return input.Length;
    }

    private static int FindTagEnd(string input, int start)
    {
        char quote = '\0';
        for (int i = start; i < input.Length; i++)
        {
            char c = input[i];
            if (quote != '\0')
            {
                if (c == quote)
                {
                    quote = '\0';
                }

                continue;
            }

            if (c is '"' or '\'')
            {
                quote = c;
                continue;
            }

            if (c == '>')
            {
                return i;
            }
        }

        return -1;
    }

    private static bool IsTagNameChar(char c)
        => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or ':';

    private static bool IsVoidHtmlTag(string tagName)
        => tagName.Equals("area", StringComparison.OrdinalIgnoreCase) ||
            tagName.Equals("base", StringComparison.OrdinalIgnoreCase) ||
            tagName.Equals("br", StringComparison.OrdinalIgnoreCase) ||
            tagName.Equals("col", StringComparison.OrdinalIgnoreCase) ||
            tagName.Equals("embed", StringComparison.OrdinalIgnoreCase) ||
            tagName.Equals("hr", StringComparison.OrdinalIgnoreCase) ||
            tagName.Equals("img", StringComparison.OrdinalIgnoreCase) ||
            tagName.Equals("input", StringComparison.OrdinalIgnoreCase) ||
            tagName.Equals("link", StringComparison.OrdinalIgnoreCase) ||
            tagName.Equals("meta", StringComparison.OrdinalIgnoreCase) ||
            tagName.Equals("param", StringComparison.OrdinalIgnoreCase) ||
            tagName.Equals("source", StringComparison.OrdinalIgnoreCase) ||
            tagName.Equals("track", StringComparison.OrdinalIgnoreCase) ||
            tagName.Equals("wbr", StringComparison.OrdinalIgnoreCase);

    private static bool IsHiddenElement(string attributes)
    {
        if (string.IsNullOrWhiteSpace(attributes))
        {
            return false;
        }

        return HiddenAttributeRegex().IsMatch(attributes) ||
            AriaHiddenTrueRegex().IsMatch(attributes) ||
            HiddenStyleRegex().IsMatch(attributes) ||
            HiddenClassRegex().IsMatch(attributes) ||
            RedactedDataAttributeRegex().IsMatch(attributes);
    }

    private static string StripDangerousPlainText(string value)
        => DangerousSchemeRegex().Replace(value, string.Empty);

    private static void AppendNewline(StringBuilder builder)
    {
        if (builder.Length > 0 && builder[^1] != '\n')
        {
            builder.Append('\n');
        }
    }

    private static string NormalizeMultilineText(string value, int maxLength)
    {
        StringBuilder cleaned = new(Math.Min(value.Length, maxLength));
        int consecutiveNewlines = 0;
        bool lastWasSpace = false;

        foreach (char c in value)
        {
            if (IsDisallowedControlOrBidi(c))
            {
                continue;
            }

            if (c == '\r')
            {
                continue;
            }

            if (c == '\n')
            {
                if (cleaned.Length == 0 || consecutiveNewlines >= 2)
                {
                    continue;
                }

                TrimTrailingSpaces(cleaned);
                cleaned.Append('\n');
                consecutiveNewlines++;
                lastWasSpace = false;
                if (cleaned.Length >= maxLength)
                {
                    break;
                }

                continue;
            }

            if (char.IsWhiteSpace(c))
            {
                if (cleaned.Length == 0 || lastWasSpace || consecutiveNewlines > 0)
                {
                    continue;
                }

                cleaned.Append(' ');
                lastWasSpace = true;
                if (cleaned.Length >= maxLength)
                {
                    break;
                }

                continue;
            }

            consecutiveNewlines = 0;
            lastWasSpace = false;
            cleaned.Append(c);
            if (cleaned.Length >= maxLength)
            {
                break;
            }
        }

        return cleaned.ToString().Trim();
    }

    private static string NormalizeSingleLineText(string value, int maxLength)
    {
        StringBuilder cleaned = new(Math.Min(value.Length, maxLength));
        bool lastWasSpace = false;

        foreach (char c in value)
        {
            if (IsDisallowedControlOrBidi(c))
            {
                continue;
            }

            if (char.IsWhiteSpace(c))
            {
                if (cleaned.Length == 0 || lastWasSpace)
                {
                    continue;
                }

                cleaned.Append(' ');
                lastWasSpace = true;
                if (cleaned.Length >= maxLength)
                {
                    break;
                }

                continue;
            }

            lastWasSpace = false;
            cleaned.Append(c);
            if (cleaned.Length >= maxLength)
            {
                break;
            }
        }

        return cleaned.ToString().Trim();
    }

    private static void TrimTrailingSpaces(StringBuilder builder)
    {
        while (builder.Length > 0 && builder[^1] == ' ')
        {
            builder.Length--;
        }
    }

    private static bool IsDisallowedControlOrBidi(char c)
        => (char.IsControl(c) && c is not ('\n' or '\r' or '\t')) ||
            c is '\u200B' or '\u200C' or '\u200D' or '\u200E' or '\u200F' or '\u202A' or '\u202B' or '\u202C' or '\u202D' or '\u202E' or '\u2066' or '\u2067' or '\u2068' or '\u2069' or '\uFEFF';

    [GeneratedRegex(@"(?:^|[\s/])hidden(?:\s*=\s*(?:""[^""]*""|'[^']*'|[^\s>]+))?(?=$|[\s/>])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HiddenAttributeRegex();

    [GeneratedRegex(@"aria-hidden\s*=\s*(?:""true""|'true'|true)(?=$|[\s/>])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AriaHiddenTrueRegex();

    [GeneratedRegex(@"style\s*=\s*(?:""[^""]*(?:display\s*:\s*none|visibility\s*:\s*hidden|opacity\s*:\s*0(?:\.0+)?(?=\s*[;""])|font-size\s*:\s*0(?:px|em|rem|%)?(?=\s*[;""])|clip\s*:\s*rect|clip-path\s*:\s*inset|text-indent\s*:\s*-\d{3,})[^""]*""|'[^']*(?:display\s*:\s*none|visibility\s*:\s*hidden|opacity\s*:\s*0(?:\.0+)?(?=\s*[;'])|font-size\s*:\s*0(?:px|em|rem|%)?(?=\s*[;'])|clip\s*:\s*rect|clip-path\s*:\s*inset|text-indent\s*:\s*-\d{3,})[^']*')", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HiddenStyleRegex();

    [GeneratedRegex(@"class\s*=\s*(?:""[^""]*\b(?:sr-only|visually-hidden|screen-reader-only|d-none|hidden|redacted-hidden)\b[^""]*""|'[^']*\b(?:sr-only|visually-hidden|screen-reader-only|d-none|hidden|redacted-hidden)\b[^']*')", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HiddenClassRegex();

    [GeneratedRegex(@"(?:^|[\s/])data-(?:redacted|hidden|secret)(?:[-a-z0-9]*)?(?:\s*=\s*(?:""[^""]*""|'[^']*'|[^\s>]+))?(?=$|[\s/>])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RedactedDataAttributeRegex();

    [GeneratedRegex(@"\b(?:(?:javascript|vbscript)\s*:|data\s*:\s*text/html(?:\s*[,;])?)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DangerousSchemeRegex();

    [GeneratedRegex(@"^[a-z0-9][a-z0-9.+-]{0,50}/[a-z0-9][a-z0-9.+-]{0,60}$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeMediaTypeRegex();
}

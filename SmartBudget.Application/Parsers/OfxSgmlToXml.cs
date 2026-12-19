using System.Text;

namespace SmartBudget.Application.Parsers;

/// <summary>
/// Turns an OFX body into well-formed XML. OFX 1.x is SGML, where a value's closing tag is optional
/// (<c>&lt;CODE&gt;0</c>); OFX 2.x is already XML (<c>&lt;CODE&gt;0&lt;/CODE&gt;</c>). Banks send either, and some
/// close their tags in 1.x files too, so both forms are accepted tag by tag.
/// </summary>
public static class OfxSgmlToXml
{
    public static string ConvertToXml(string ofxText)
    {
        // Drop header lines until the first <OFX>
        var start = ofxText.IndexOf("<OFX", StringComparison.OrdinalIgnoreCase);
        if (start < 0) throw new FormatException("No <OFX> root found.");
        var s = ofxText[start..];

        var sb = new StringBuilder(s.Length + 128);
        var i = 0;

        while (i < s.Length)
        {
            if (s[i] != '<')
            {
                sb.Append(s[i++]);
                continue;
            }

            // Read tag
            var tagEnd = s.IndexOf('>', i);
            if (tagEnd < 0) break;

            var rawTag = s.Substring(i + 1, tagEnd - i - 1).Trim();
            var isClose = rawTag.StartsWith("/", StringComparison.Ordinal);
            var tagName = isClose ? rawTag[1..].Trim() : rawTag;

            sb.Append('<').Append(rawTag).Append('>');
            i = tagEnd + 1;

            if (isClose) continue;

            // If next non-whitespace char is '<', it's an aggregate tag (no inline value)
            var j = i;
            while (j < s.Length && char.IsWhiteSpace(s[j])) j++;
            if (j < s.Length && s[j] == '<') continue;

            // Inline value: read until next '<', then auto-close
            var nextTag = s.IndexOf('<', i);
            if (nextTag < 0) nextTag = s.Length;

            // Values may already carry entities (&amp;): decode first so they are not escaped twice.
            var value = System.Net.WebUtility.HtmlDecode(s.Substring(i, nextTag - i).Trim());
            sb.Append(System.Security.SecurityElement.Escape(value) ?? string.Empty);
            sb.Append("</").Append(tagName).Append('>');

            i = nextTag;

            // The file closed the value itself: that closing tag has just been written.
            var close = "</" + tagName + ">";
            if (string.CompareOrdinal(s, i, close, 0, close.Length) == 0)
                i += close.Length;
        }

        return sb.ToString();
    }
}

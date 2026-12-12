using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.RegularExpressions;
using System.Web;

namespace Lottery.Common.Extensions;

public static partial class StringExtensions
{

    [GeneratedRegex(@"^_+")]
    private static partial Regex LeadingUnderscoresRegex { get; }

    [GeneratedRegex(@"([a-z0-9])([A-Z])")]
    private static partial Regex CamelCaseBoundaryRegex { get; }

    public static string ToSnakeCase(this string input)
    {
        if (string.IsNullOrEmpty(input)) { return input; }

        var startUnderscores = LeadingUnderscoresRegex.Match(input);

        return startUnderscores + CamelCaseBoundaryRegex.Replace(input, "$1_$2").ToLower();
    }

    public static string UrlEncode(this string value, Encoding? encoding = null)
        => HttpUtility.UrlEncode(value, encoding ?? Encoding.UTF8);

    public static bool IsNullOrEmpty([NotNullWhen(false)] this string? value)
        => string.IsNullOrEmpty(value);

    public static bool IsNullOrWhiteSpace([NotNullWhen(false)] this string? value)
        => string.IsNullOrWhiteSpace(value);

    public static string TrimEnd(this string value, string valueToRemove)
    {
        var removable = value.Length >= valueToRemove.Length && value.Substring(value.Length - valueToRemove.Length, valueToRemove.Length) == valueToRemove;
        return removable ? value[..^valueToRemove.Length] : value;
    }

    public static string RemoveAccent(this string txt)
    {
        byte[] bytes = Encoding.GetEncoding("Cyrillic").GetBytes(txt);
        return Encoding.ASCII.GetString(bytes);
    }

    [GeneratedRegex(@"[^a-z0-9\s-]")]
    private static partial Regex InvalidSlugCharRegex { get; }

    [GeneratedRegex(@"\s+")]
    private static partial Regex ConsecutiveWhitespaceRegex { get; }

    [GeneratedRegex(@"\s")]
    private static partial Regex SingleWhitespaceRegex { get; }
    public static string Slugify(this string phrase)
    {
        string str = phrase.RemoveAccent().ToLower();
        str = InvalidSlugCharRegex.Replace(str, ""); // Remove all non valid chars          
        str = ConsecutiveWhitespaceRegex.Replace(str, " ").Trim(); // convert multiple spaces into one space  
        str = SingleWhitespaceRegex.Replace(str, "-"); // //Replace spaces by dashes
        return str;
    }
}
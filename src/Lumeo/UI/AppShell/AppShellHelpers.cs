using System.Text.RegularExpressions;

namespace Lumeo;

/// <summary>Shared validation and attribute plumbing for the <see cref="AppShell"/> parts.</summary>
internal static class AppShellHelpers
{
    // A CSS length a caller may hand to ContentWidth / Width. It ends up inside an inline style,
    // so anything outside a plain length, a keyword or a math function over plain tokens is refused.
    private static readonly Regex Length = new(
        @"^(?:0|(?:\d+\.?\d*|\.\d+)(?:px|rem|em|ch|ex|vw|vh|vmin|vmax|dvw|dvh|svw|svh|lvw|lvh|cm|mm|in|pt|pc|%)|" +
        @"(?:calc|min|max|clamp)\([0-9a-zA-Z%.,+\-*/\s()]+\)|" +
        @"var\(--[a-zA-Z0-9_-]+(?:\s*,\s*[0-9a-zA-Z%.\-\s]+)?\)|" +
        @"fit-content|min-content|max-content|none)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>Returns the trimmed value, or <c>null</c> for null/blank. Throws for anything that is not a CSS length.</summary>
    public static string? ValidateLength(string? value, string parameterName)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var v = value.Trim();
        if (!Length.IsMatch(v) || !Balanced(v))
            throw new ArgumentException(
                $"{parameterName} \"{value}\" is not a CSS length. Use a value such as \"72rem\", \"960px\", \"80ch\" or \"min(100%, 70rem)\".",
                parameterName);
        return v;
    }

    private static bool Balanced(string v)
    {
        var depth = 0;
        foreach (var c in v)
        {
            if (c == '(') depth++;
            else if (c == ')' && --depth < 0) return false;
        }
        return depth == 0;
    }

    /// <summary>Merges <paramref name="style"/> in front of any <c>style</c> the caller passed, so the caller wins.</summary>
    public static Dictionary<string, object>? WithStyle(Dictionary<string, object>? attrs, string? style)
    {
        if (string.IsNullOrWhiteSpace(style)) return attrs;
        var result = attrs is null ? new Dictionary<string, object>() : new Dictionary<string, object>(attrs);
        if (result.TryGetValue("style", out var existing) && existing is not null)
        {
            var tail = existing.ToString()!.Trim();
            result["style"] = tail.Length == 0 ? style : style.TrimEnd(';') + "; " + tail;
        }
        else
        {
            result["style"] = style;
        }
        return result;
    }

    public static string BreakpointAttr(Lumeo.Services.Breakpoint bp) => bp switch
    {
        Lumeo.Services.Breakpoint.Xs => "xs",
        Lumeo.Services.Breakpoint.Sm => "sm",
        Lumeo.Services.Breakpoint.Md => "md",
        Lumeo.Services.Breakpoint.Lg => "lg",
        Lumeo.Services.Breakpoint.Xl => "xl",
        _ => "2xl",
    };
}

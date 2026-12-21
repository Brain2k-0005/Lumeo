using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace Lumeo.Tests.Contract;

/// <summary>
/// lumeo.css uses no native CSS nesting. A lost closing brace silently turns every rule after it into a
/// nested rule that matches nothing, which no component test notices.
/// </summary>
public class StylesheetStructureTests
{
    [Fact]
    public void Lumeo_Css_Has_Balanced_Braces_And_No_Rule_Inside_A_Style_Rule()
    {
        var css = Regex.Replace(File.ReadAllText(CssPath()), @"/\*.*?\*/", "", RegexOptions.Singleline);
        var open = new Stack<string>();
        var start = 0;
        for (var i = 0; i < css.Length; i++)
        {
            if (css[i] == '{')
            {
                var selector = css[start..i].Split(';')[^1].Trim();
                Assert.True(open.All(s => s.StartsWith('@')), $"'{selector}' is nested inside '{string.Join(" > ", open.Reverse())}'.");
                open.Push(selector);
                start = i + 1;
            }
            else if (css[i] == '}')
            {
                Assert.True(open.Count > 0, $"Unmatched closing brace at offset {i}.");
                open.Pop();
                start = i + 1;
            }
        }
        Assert.True(open.Count == 0, $"Unclosed: {string.Join(" > ", open.Reverse())}");
    }

    private static string CssPath([CallerFilePath] string here = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "..", "src", "Lumeo", "wwwroot", "css", "lumeo.css"));
}

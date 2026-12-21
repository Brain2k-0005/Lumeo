using System.Reflection;
using Bunit;
using Lumeo.Services;
using Lumeo.Tests.Helpers;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using Xunit;
using L = Lumeo;

namespace Lumeo.Tests.Components.CodeMorphTests;

/// <summary>
/// The FLIP animation lives in code-morph.js and is checked in a real browser. Here: the tokenizer and the token diff (pure
/// functions), the markup, snippet switching, the options bag, callbacks and disposal.
/// </summary>
public class CodeMorphTests : IAsyncLifetime
{
    private const string BarePath = "./_content/Lumeo.Motion/js/code-morph.js";

    private static string ModulePath()
    {
        var asm = typeof(ComponentInteropService).Assembly;
        var v = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                ?? asm.GetName().Version?.ToString() ?? "";
        return $"{BarePath}?v={v}";
    }

    private readonly BunitContext _ctx = new();
    private readonly BunitJSModuleInterop _module;

    public CodeMorphTests()
    {
        _ctx.AddLumeoServices();
        _module = _ctx.JSInterop.SetupModule(ModulePath());
        _module.Mode = JSRuntimeMode.Loose;
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private static readonly IReadOnlyList<L.CodeMorph.CodeSnippet> Steps = new List<L.CodeMorph.CodeSnippet>
    {
        new("var a = 1;", Title: "One", File: "a.cs"),
        new("var a = 1;\nvar b = 2;", Title: "Two", Highlight: "2"),
        new("// third\nreturn a;", Title: "Three"),
    };

    private IRenderedComponent<L.CodeMorph> Render(Action<ComponentParameterCollectionBuilder<L.CodeMorph>>? p = null)
        => _ctx.Render<L.CodeMorph>(b =>
        {
            b.Add(c => c.Snippets, Steps);
            b.Add(c => c.Autoplay, false);
            p?.Invoke(b);
        });

    private static string Join(IEnumerable<CodeToken> toks) => string.Concat(toks.Select(t => t.Text));

    // ---- tokenizer ---------------------------------------------------------------

    [Fact]
    public void Tokenize_Classifies_Keywords_Strings_Numbers_Types_Comments_And_Punctuation()
    {
        var line = CodeMorphEngine.Tokenize("var s = \"hi\"; // note\nCounter x = 42;", "csharp");
        var first = line[0].Where(t => t.Kind != CodeTokenKind.Whitespace).ToList();
        Assert.Equal(CodeTokenKind.Keyword, first[0].Kind);
        Assert.Equal(CodeTokenKind.String, first[3].Kind);
        Assert.Equal("\"hi\"", first[3].Text);
        Assert.Equal(CodeTokenKind.Comment, first[^1].Kind);
        Assert.Equal("// note", first[^1].Text);
        var second = line[1].Where(t => t.Kind != CodeTokenKind.Whitespace).ToList();
        Assert.Equal(CodeTokenKind.Type, second[0].Kind);
        Assert.Equal(CodeTokenKind.Number, second[3].Kind);
        Assert.Equal(CodeTokenKind.Punctuation, second[^1].Kind);
    }

    [Fact]
    public void Tokenize_Gives_Back_Every_Line_Exactly()
    {
        const string code = "int main() {\n    return 0; /* c */\n}\n// \"not a string\"";
        var lines = CodeMorphEngine.Tokenize(code, "c");
        Assert.Equal(code.Split('\n'), lines.Select(Join));
    }

    [Fact]
    public void The_Comment_Style_Follows_The_Language()
    {
        Assert.Equal(CodeTokenKind.Comment, CodeMorphEngine.Tokenize("# hi", "python")[0][0].Kind);
        Assert.Equal(CodeTokenKind.Comment, CodeMorphEngine.Tokenize("-- hi", "sql")[0][0].Kind);
        Assert.NotEqual(CodeTokenKind.Comment, CodeMorphEngine.Tokenize("# hi", "csharp")[0][0].Kind);
        Assert.Equal(CodeTokenKind.Comment, CodeMorphEngine.Tokenize("// hi", null)[0][0].Kind);
    }

    [Fact]
    public void A_Block_Comment_Continues_Over_Lines_And_An_Unterminated_String_Ends_With_The_Line()
    {
        var lines = CodeMorphEngine.Tokenize("a /* one\ntwo */ b\nx = \"open", "csharp");
        Assert.Equal(CodeTokenKind.Comment, lines[1][0].Kind);
        Assert.Equal("two */", lines[1][0].Text);
        Assert.Equal(CodeTokenKind.String, lines[2][^1].Kind);
        Assert.Equal("\"open", lines[2][^1].Text);
    }

    [Fact]
    public void Cap_Cuts_Long_Snippets_By_Characters_And_By_Lines_And_Normalises_Endings()
    {
        Assert.Equal(CodeMorphEngine.MaxChars, CodeMorphEngine.Cap(new string('x', 50_000)).Length);
        var many = string.Join("\r\n", Enumerable.Range(0, 1000).Select(i => "l"));
        Assert.Equal(CodeMorphEngine.MaxLines, CodeMorphEngine.Cap(many).Split('\n').Length);
        Assert.Equal("a\nb", CodeMorphEngine.Cap("a\r\nb\r\n\r\n"));
        Assert.Equal("    x", CodeMorphEngine.Cap("\tx"));
        Assert.Equal(string.Empty, CodeMorphEngine.Cap(null));
    }

    // ---- diff --------------------------------------------------------------------

    private static List<List<CodeToken>> Assigned(string code, List<List<CodeToken>>? previous, ref int counter)
    {
        var lines = CodeMorphEngine.Tokenize(code, "csharp");
        counter = CodeMorphEngine.Assign(lines, previous, counter);
        return lines;
    }

    private static string[] Keys(List<List<CodeToken>> lines) => lines.SelectMany(l => l).Where(t => t.Key is not null).Select(t => t.Key!).ToArray();

    [Fact]
    public void A_First_Snippet_Gets_Unique_Fresh_Keys_And_Whitespace_Gets_None()
    {
        var c = 0;
        var a = Assigned("var a = 1;", null, ref c);
        var keys = Keys(a);
        Assert.Equal(5, keys.Length);
        Assert.Equal(keys.Length, keys.Distinct().Count());
        Assert.All(a[0].Where(t => t.Kind == CodeTokenKind.Whitespace), t => Assert.Null(t.Key));
    }

    [Fact]
    public void Kept_Tokens_Keep_Their_Key_And_New_Tokens_Get_New_Ones()
    {
        var c = 0;
        var a = Assigned("var a = 1;", null, ref c);
        var b = Assigned("var a = 1;\nvar b = 2;", a, ref c);
        var aKeys = Keys(a);
        var bKeys = Keys(b);
        Assert.Equal(aKeys, bKeys.Take(5));                         // the first line is entirely kept
        Assert.Equal(10, bKeys.Length);
        Assert.Equal(10, bKeys.Distinct().Count());                 // unique on the page
        Assert.Empty(aKeys.Intersect(bKeys.Skip(5)));               // the added line has fresh keys
    }

    [Fact]
    public void A_Moved_Token_Keeps_Its_Key_Across_Lines()
    {
        var c = 0;
        var a = Assigned("foo(bar);", null, ref c);
        var b = Assigned("x = 1;\nfoo(bar);", a, ref c);
        var fooA = a[0].First(t => t.Text == "foo").Key;
        var fooB = b[1].First(t => t.Text == "foo").Key;
        Assert.Equal(fooA, fooB);
    }

    [Fact]
    public void A_Token_Of_Another_Kind_Is_Not_Paired_Even_With_The_Same_Text()
    {
        var c = 0;
        var a = Assigned("x = \"a\";", null, ref c);
        var b = Assigned("x = a;", a, ref c);
        var strKey = a[0].First(t => t.Kind == CodeTokenKind.String).Key;
        var idKey = b[0].First(t => t.Text == "a").Key;
        Assert.NotEqual(strKey, idKey);
    }

    [Fact]
    public void Lcs_Pairs_The_Longest_Common_Subsequence_In_Order()
    {
        CodeToken T(string s) => new(CodeTokenKind.Plain, s);
        var a = new[] { T("a"), T("b"), T("c"), T("d") };
        var b = new[] { T("x"), T("a"), T("c"), T("y"), T("d") };
        Assert.Equal(new[] { -1, 0, 2, -1, 3 }, CodeMorphEngine.Lcs(a, b));
        Assert.Equal(new[] { -1 }, CodeMorphEngine.Lcs(Array.Empty<CodeToken>(), new[] { T("z") }));
        Assert.Empty(CodeMorphEngine.Lcs(new[] { T("a") }, Array.Empty<CodeToken>()));
    }

    [Fact]
    public void A_Huge_Diff_Falls_Back_To_No_Middle_Matches_Without_Allocating_The_Table()
    {
        CodeToken T(string s) => new(CodeTokenKind.Plain, s);
        var a = Enumerable.Range(0, 3000).Select(i => T("a" + i)).Prepend(T("head")).Append(T("tail")).ToArray();
        var b = Enumerable.Range(0, 3000).Select(i => T("b" + i)).Prepend(T("head")).Append(T("tail")).ToArray();
        var m = CodeMorphEngine.Lcs(a, b);
        Assert.Equal(0, m[0]);                                      // the common prefix is still matched
        Assert.Equal(a.Length - 1, m[^1]);                          // and the common suffix
        Assert.All(m.Skip(1).Take(3000), x => Assert.Equal(-1, x)); // the middle is not
    }

    // ---- highlight spec ----------------------------------------------------------

    [Fact]
    public void ParseHighlight_Reads_Ranges_And_Single_Lines_And_Ignores_Bad_Parts()
    {
        Assert.Equal(new[] { 2, 3, 4, 7 }, CodeMorphEngine.ParseHighlight("2-4, 7", 10).OrderBy(x => x));
        Assert.Equal(new[] { 1, 2 }, CodeMorphEngine.ParseHighlight("1-99", 2).OrderBy(x => x));
        Assert.Equal(new[] { 3, 4 }, CodeMorphEngine.ParseHighlight("4-3", 10).OrderBy(x => x));
        Assert.Empty(CodeMorphEngine.ParseHighlight("abc, 0, -2, 99", 5));
        Assert.Empty(CodeMorphEngine.ParseHighlight(null, 5));
        Assert.Empty(CodeMorphEngine.ParseHighlight("1", 0));
    }

    // ---- markup ------------------------------------------------------------------

    [Fact]
    public void Without_Snippets_It_Renders_An_Empty_Window_And_Starts_No_Script()
    {
        var cut = _ctx.Render<L.CodeMorph>();
        Assert.Empty(cut.FindAll(".lumeo-cm-line"));
        Assert.Empty(cut.FindAll(".lumeo-cm-copy"));
        Assert.DoesNotContain(_ctx.JSInterop.Invocations, i => i.Identifier == "import");
    }

    [Fact]
    public void Renders_Tokens_With_Keys_And_Kinds_Inside_Lines_With_Numbers()
    {
        var cut = Render();
        var root = cut.Find("[data-slot='code-morph']");
        Assert.Equal("group", root.GetAttribute("role"));
        Assert.Equal("Code window", root.GetAttribute("aria-label"));
        Assert.Single(cut.FindAll(".lumeo-cm-line"));
        Assert.Equal("1", cut.Find(".lumeo-cm-ln").TextContent);
        Assert.Equal("true", cut.Find(".lumeo-cm-ln").GetAttribute("aria-hidden"));
        var tokens = cut.FindAll(".lumeo-cm-t");
        Assert.Equal(5, tokens.Count);
        Assert.Equal("kw", tokens[0].GetAttribute("data-t"));
        Assert.All(tokens, t => Assert.False(string.IsNullOrEmpty(t.GetAttribute("data-k"))));
        Assert.Equal("var a = 1;", cut.Find(".lumeo-cm-lc").TextContent);
    }

    [Fact]
    public void Tabs_Follow_The_Tabs_Pattern()
    {
        var cut = Render();
        var tabs = cut.FindAll("[role='tab']");
        Assert.Equal(3, tabs.Count);
        Assert.Equal(new[] { "One", "Two", "Three" }, tabs.Select(t => t.TextContent.Trim()));
        Assert.Equal("true", tabs[0].GetAttribute("aria-selected"));
        Assert.Equal("false", tabs[1].GetAttribute("aria-selected"));
        Assert.Equal("0", tabs[0].GetAttribute("tabindex"));
        Assert.Equal("-1", tabs[1].GetAttribute("tabindex"));
        Assert.Equal("tablist", cut.Find("[role='tablist']").GetAttribute("role"));
        Assert.Equal("tabpanel", cut.Find(".lumeo-cm-panel").GetAttribute("role"));
        Assert.Equal(tabs[0].Id, cut.Find(".lumeo-cm-panel").GetAttribute("aria-labelledby"));
    }

    [Fact]
    public void Window_Chrome_Shows_Dots_And_The_File_Name_And_None_Shows_No_Bar()
    {
        var win = Render(p => p.Add(c => c.Chrome, L.CodeMorph.CodeMorphChrome.Window));
        Assert.Equal("a.cs", win.Find(".lumeo-cm-file").TextContent);
        Assert.Equal(3, win.FindAll(".lumeo-cm-dots i").Count);
        Assert.Empty(win.FindAll("[role='tab']"));
        var none = Render(p => p.Add(c => c.Chrome, L.CodeMorph.CodeMorphChrome.None));
        Assert.Empty(none.FindAll(".lumeo-cm-bar"));
        Assert.Null(none.Find(".lumeo-cm-panel").GetAttribute("role"));
    }

    [Fact]
    public void Style_Parameters_Are_Reflected_And_Clamped_And_A_Caller_Style_Is_Merged()
    {
        var cut = Render(p => p.Add(c => c.FontSize, 999).Add(c => c.LineHeight, 0.1).Add(c => c.Radius, -4).Add(c => c.Height, 5)
            .Add(c => c.Frame, L.CodeMorph.CodeMorphFrame.Solid).Add(c => c.Dots, L.CodeMorph.CodeMorphDots.Color)
            .AddUnmatched("style", "--lumeo-code-morph-keyword: red").Add(c => c.Class, "mine"));
        var root = cut.Find("[data-slot='code-morph']");
        var style = root.GetAttribute("style")!;
        Assert.Contains("--lumeo-code-morph-font-size:32px", style);
        Assert.Contains("--lumeo-code-morph-line-height:1;", style);
        Assert.Contains("--lumeo-code-morph-radius:0px", style);
        Assert.Contains("--lumeo-code-morph-height:40px", style);
        Assert.Contains("--lumeo-code-morph-lines:2", style);
        Assert.Contains("--lumeo-code-morph-keyword: red", style);
        Assert.Equal("solid", root.GetAttribute("data-frame"));
        Assert.Equal("color", root.GetAttribute("data-dots"));
        Assert.Contains("mine", root.GetAttribute("class"));
    }

    [Fact]
    public void The_Window_Is_As_Tall_As_The_Longest_Snippet()
    {
        var cut = Render();
        Assert.Contains("--lumeo-code-morph-lines:2", cut.Find("[data-slot='code-morph']").GetAttribute("style"));
        Assert.Contains("--lumeo-code-morph-cols:10", cut.Find("[data-slot='code-morph']").GetAttribute("style"));
    }

    [Fact]
    public void Line_Numbers_Copy_And_Pagination_Are_Optional()
    {
        var bare = Render(p => p.Add(c => c.LineNumbers, false).Add(c => c.Copyable, false));
        Assert.Empty(bare.FindAll(".lumeo-cm-ln"));
        Assert.Empty(bare.FindAll(".lumeo-cm-copy"));
        Assert.Empty(bare.FindAll(".lumeo-cm-pdot"));
        var full = Render(p => p.Add(c => c.Pagination, true));
        Assert.Equal(3, full.FindAll(".lumeo-cm-pdot").Count);
        Assert.Single(full.FindAll(".lumeo-cm-copy"));
        Assert.Equal("Show snippet 2", full.FindAll(".lumeo-cm-pdot")[1].GetAttribute("aria-label"));
    }

    [Fact]
    public void Focus_Dims_Lines_Outside_The_Highlight_And_Marks_The_Highlighted_Ones()
    {
        var cut = Render(p => p.Add(c => c.DefaultIndex, 1));
        var lines = cut.FindAll(".lumeo-cm-line");
        Assert.Null(lines[0].GetAttribute("data-hl"));
        Assert.NotNull(lines[0].GetAttribute("data-dim"));
        Assert.NotNull(lines[1].GetAttribute("data-hl"));
        Assert.Null(lines[1].GetAttribute("data-dim"));
        var off = Render(p => p.Add(c => c.DefaultIndex, 1).Add(c => c.Focus, false));
        Assert.Null(off.FindAll(".lumeo-cm-line")[0].GetAttribute("data-dim"));
    }

    [Fact]
    public void Long_Snippets_Are_Capped()
    {
        var big = new List<L.CodeMorph.CodeSnippet> { new(string.Join('\n', Enumerable.Range(0, 900).Select(i => "x;"))) };
        var cut = _ctx.Render<L.CodeMorph>(p => p.Add(c => c.Snippets, big).Add(c => c.Autoplay, false));
        Assert.Equal(CodeMorphEngine.MaxLines, cut.FindAll(".lumeo-cm-line").Count);
    }

    // ---- index -------------------------------------------------------------------

    [Fact]
    public void DefaultIndex_Is_Clamped()
    {
        Assert.Equal("true", Render(p => p.Add(c => c.DefaultIndex, 2)).FindAll("[role='tab']")[2].GetAttribute("aria-selected"));
        Assert.Equal("true", Render(p => p.Add(c => c.DefaultIndex, 99)).FindAll("[role='tab']")[2].GetAttribute("aria-selected"));
        Assert.Equal("true", Render(p => p.Add(c => c.DefaultIndex, -5)).FindAll("[role='tab']")[0].GetAttribute("aria-selected"));
    }

    [Fact]
    public async Task Clicking_A_Tab_Switches_Snippet_Takes_A_Snapshot_And_Reports_The_Index()
    {
        var seen = new List<int>();
        var cut = Render(p => p.Add(c => c.IndexChanged, EventCallback.Factory.Create<int>(this, i => seen.Add(i))));
        await cut.InvokeAsync(() => cut.FindAll("[role='tab']")[1].Click());
        Assert.Equal(new[] { 1 }, seen);
        Assert.Equal("true", cut.FindAll("[role='tab']")[1].GetAttribute("aria-selected"));
        Assert.Equal(2, cut.FindAll(".lumeo-cm-line").Count);
        var ids = _module.Invocations.Select(i => i.Identifier).ToList();
        Assert.True(ids.IndexOf("snapshot") >= 0 && ids.IndexOf("snapshot") < ids.LastIndexOf("play"), "snapshot must come before play");
        Assert.Contains("Snippet 2 of 3", cut.Find(".lumeo-cm-sr").TextContent);
    }

    [Fact]
    public async Task A_Changed_Index_Parameter_Morphs_Without_Raising_IndexChanged()
    {
        var seen = new List<int>();
        var cut = Render(p => p.Add(c => c.Index, 0).Add(c => c.IndexChanged, EventCallback.Factory.Create<int>(this, i => seen.Add(i))));
        cut.Render(p => p.Add(c => c.Index, 2));
        await cut.WaitForAssertionAsync(() => Assert.Equal("true", cut.FindAll("[role='tab']")[2].GetAttribute("aria-selected")));
        Assert.Empty(seen);
        Assert.Contains(_module.Invocations, i => i.Identifier == "play");
    }

    [Fact]
    public async Task Next_And_Prev_Wrap_When_Looping_And_Stop_At_The_Ends_Otherwise()
    {
        var cut = Render();
        await cut.InvokeAsync(() => cut.Instance.PrevAsync());
        Assert.Equal("true", cut.FindAll("[role='tab']")[2].GetAttribute("aria-selected"));
        await cut.InvokeAsync(() => cut.Instance.NextAsync());
        Assert.Equal("true", cut.FindAll("[role='tab']")[0].GetAttribute("aria-selected"));

        var once = Render(p => p.Add(c => c.Loop, false));
        await once.InvokeAsync(() => once.Instance.PrevAsync());
        Assert.Equal("true", once.FindAll("[role='tab']")[0].GetAttribute("aria-selected"));
        await once.InvokeAsync(() => once.Instance.GoToAsync(99));
        Assert.Equal("true", once.FindAll("[role='tab']")[2].GetAttribute("aria-selected"));
        await once.InvokeAsync(() => once.Instance.NextAsync());
        Assert.Equal("true", once.FindAll("[role='tab']")[2].GetAttribute("aria-selected"));
    }

    [Fact]
    public async Task Arrow_Keys_On_The_Tab_List_Move_And_Home_End_Jump()
    {
        var cut = Render();
        await cut.InvokeAsync(() => cut.Find("[role='tablist']").KeyDown(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "ArrowRight" }));
        Assert.Equal("true", cut.FindAll("[role='tab']")[1].GetAttribute("aria-selected"));
        await cut.InvokeAsync(() => cut.Find("[role='tablist']").KeyDown(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "End" }));
        Assert.Equal("true", cut.FindAll("[role='tab']")[2].GetAttribute("aria-selected"));
        await cut.InvokeAsync(() => cut.Find("[role='tablist']").KeyDown(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "Home" }));
        Assert.Equal("true", cut.FindAll("[role='tab']")[0].GetAttribute("aria-selected"));
    }

    [Fact]
    public async Task Kept_Tokens_Keep_Their_Keys_In_The_Dom_After_A_Switch()
    {
        var cut = Render();
        var before = cut.FindAll(".lumeo-cm-t").Select(t => t.GetAttribute("data-k")).ToList();
        await cut.InvokeAsync(() => cut.Instance.GoToAsync(1));
        var after = cut.FindAll(".lumeo-cm-t").Select(t => t.GetAttribute("data-k")).ToList();
        Assert.Equal(before, after.Take(before.Count));
        Assert.Equal(10, after.Distinct().Count());
    }

    // ---- script contract ---------------------------------------------------------

    [Fact]
    public void Init_Gets_Clamped_Options()
    {
        _ctx.Render<L.CodeMorph>(p => p.Add(c => c.Snippets, Steps).Add(c => c.Autoplay, true).Add(c => c.Interval, 1).Add(c => c.Duration, 99999).Add(c => c.Loop, false).Add(c => c.PauseOnHover, false));
        var inv = _module.Invocations.First(i => i.Identifier == "init");
        var o = Assert.IsAssignableFrom<IDictionary<string, object?>>(inv.Arguments[1]);
        Assert.Equal(true, o["autoplay"]);
        Assert.Equal(500, o["interval"]);
        Assert.Equal(5000, o["duration"]);
        Assert.Equal(false, o["loop"]);
        Assert.Equal(false, o["pauseOnHover"]);
        Assert.Equal(3, o["count"]);
    }

    [Fact]
    public void A_Single_Snippet_Never_Autoplays()
    {
        _ctx.Render<L.CodeMorph>(p => p.Add(c => c.Snippets, new List<L.CodeMorph.CodeSnippet> { new("a") }).Add(c => c.Autoplay, true));
        var inv = _module.Invocations.First(i => i.Identifier == "init");
        Assert.Equal(false, Assert.IsAssignableFrom<IDictionary<string, object?>>(inv.Arguments[1])["autoplay"]);
    }

    [Fact]
    public async Task Advance_From_The_Script_Moves_To_The_Next_Snippet_And_Play_Pause_Forward()
    {
        var cut = Render();
        await cut.InvokeAsync(() => cut.Instance.Advance());
        Assert.Equal("true", cut.FindAll("[role='tab']")[1].GetAttribute("aria-selected"));
        await cut.InvokeAsync(() => cut.Instance.PlayAsync());
        await cut.InvokeAsync(() => cut.Instance.PauseAsync());
        var plays = _module.Invocations.Where(i => i.Identifier == "setPlaying").Select(i => i.Arguments[1]).ToList();
        Assert.Equal(new object?[] { true, false }, plays);
    }

    // ---- copy --------------------------------------------------------------------

    [Fact]
    public async Task Copy_Writes_The_Current_Snippet_And_Shows_The_Copied_State()
    {
        var cut = Render(p => p.Add(c => c.DefaultIndex, 1));
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;      // the clipboard call goes through core's shared interop module
        await cut.InvokeAsync(() => cut.Find(".lumeo-cm-copy").Click());
        Assert.NotNull(cut.Find(".lumeo-cm-copy").GetAttribute("data-copied"));
        Assert.Contains("Copied", cut.Find(".lumeo-cm-copy").TextContent);
    }

    // ---- disposal ----------------------------------------------------------------

    [Fact]
    public async Task Dispose_Releases_The_Element_Once_And_Ignores_Later_Advances()
    {
        var cut = Render();
        await cut.Instance.DisposeAsync();
        await cut.Instance.DisposeAsync();
        Assert.Single(_module.Invocations, i => i.Identifier == "dispose");
        await cut.Instance.Advance();
        Assert.DoesNotContain(_module.Invocations, i => i.Identifier == "snapshot");
    }

    [Fact]
    public async Task A_Disconnected_Circuit_During_Dispose_Is_Swallowed()
    {
        _module.SetupVoid("dispose", _ => true).SetException(new JSDisconnectedException("gone"));
        var cut = Render();
        Assert.Null(await Record.ExceptionAsync(() => cut.Instance.DisposeAsync().AsTask()));
    }
}

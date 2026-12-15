using System.Globalization;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using Xunit;
using Lumeo.Tests.Helpers;
using Line = Lumeo.Terminal.TerminalLine;
using Cmd = Lumeo.Terminal.TerminalCommand;
using Kind = Lumeo.Terminal.TerminalLineKind;
using CmdState = Lumeo.Terminal.TerminalCommandState;

namespace Lumeo.Tests.Components.TerminalTests;

public class TerminalTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();
    private readonly BunitJSModuleInterop _module;

    public TerminalTests()
    {
        _module = _ctx.SetupComponentsModule();
        _ctx.AddLumeoServices();
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private IRenderedComponent<Lumeo.Terminal> Render(Action<ComponentParameterCollectionBuilder<Lumeo.Terminal>>? p = null)
        => _ctx.Render<Lumeo.Terminal>(b => p?.Invoke(b));

    private static IReadOnlyList<Line> Sample() => new[]
    {
        new Line("npm install", Kind.Input, "$"),
        new Line("added 3 packages"),
        new Line("deprecated pkg", Kind.Warning),
        new Line("boom", Kind.Error),
    };

    private string? LastCopied() => _module.Invocations
        .Where(i => i.Identifier == "copyToClipboard")
        .Select(i => i.Arguments[0] as string).LastOrDefault();

    // ---- structure --------------------------------------------------------------------

    [Fact]
    public void Renders_Header_With_Default_Title_And_Decorative_Dots()
    {
        var cut = Render(p => p.Add(x => x.Lines, Sample()));
        Assert.Equal("Terminal", cut.Find("[data-slot='terminal-title']").TextContent);
        var dots = cut.Find("[data-slot='terminal-dots']");
        Assert.Equal("true", dots.GetAttribute("aria-hidden"));
        Assert.Equal(3, dots.Children.Length);
    }

    [Fact]
    public void Custom_And_Empty_Title()
    {
        var cut = Render(p => p.Add(x => x.Title, "build.log").Add(x => x.Lines, Sample()));
        Assert.Equal("build.log", cut.Find("[data-slot='terminal-title']").TextContent);
        Assert.Equal("build.log", cut.Find("[role='log']").GetAttribute("aria-label"));

        var empty = Render(p => p.Add(x => x.Title, "").Add(x => x.Lines, Sample()));
        Assert.Equal("", empty.Find("[data-slot='terminal-title']").TextContent);
    }

    [Fact]
    public void ShowHeader_False_Removes_Header_And_Copy_Button()
    {
        var cut = Render(p => p.Add(x => x.ShowHeader, false).Add(x => x.Lines, Sample()));
        Assert.Empty(cut.FindAll("[data-slot='terminal-header']"));
        Assert.Empty(cut.FindAll("[data-action='copy']"));
        Assert.NotNull(cut.Find("[role='log']"));
    }

    [Fact]
    public void Output_Region_Is_A_Focusable_Polite_Log()
    {
        var cut = Render(p => p.Add(x => x.Lines, Sample()));
        var log = cut.Find("[data-slot='terminal-body']");
        Assert.Equal("log", log.GetAttribute("role"));
        Assert.Equal("polite", log.GetAttribute("aria-live"));
        Assert.Equal("0", log.GetAttribute("tabindex"));
    }

    [Fact]
    public void Huge_Output_Stops_Announcing()
    {
        var lines = Enumerable.Range(0, Lumeo.Terminal.LiveRegionLineLimit + 1).Select(i => new Line("l" + i)).ToList();
        var cut = Render(p => p.Add(x => x.Lines, lines));
        Assert.Equal("off", cut.Find("[role='log']").GetAttribute("aria-live"));
    }

    [Fact]
    public void Attributes_And_Class_Land_On_Root()
    {
        var cut = Render(p => p.Add(x => x.Class, "my-term").AddUnmatched("data-testid", "t").AddUnmatched("style", "--lumeo-terminal-bg: red"));
        var root = cut.Find("[data-slot='terminal']");
        Assert.Contains("my-term", root.ClassName);
        Assert.Equal("t", root.GetAttribute("data-testid"));
        var style = root.GetAttribute("style")!;
        Assert.Contains("--lumeo-terminal-bg: red", style);
        Assert.Contains("--lumeo-terminal-max-height:400px", style.Replace(" ", ""));
    }

    // ---- MaxHeight --------------------------------------------------------------------

    [Theory]
    [InlineData("400px", "400px")]
    [InlineData("24rem", "24rem")]
    [InlineData("60vh", "60vh")]
    [InlineData("12.5em", "12.5em")]
    [InlineData("none", "none")]
    [InlineData("  300px ", "300px")]
    [InlineData("", "400px")]
    [InlineData("calc(1px + 2px)", "400px")]
    [InlineData("1px; background: url(x)", "400px")]
    [InlineData("red", "400px")]
    [InlineData("10", "400px")]
    public void MaxHeight_Is_Validated(string input, string expected)
        => Assert.Equal(expected, Lumeo.Terminal.NormalizeMaxHeight(input));

    [Fact]
    public void MaxHeight_Reaches_Root_As_CSS_Variable()
    {
        var cut = Render(p => p.Add(x => x.MaxHeight, "20rem"));
        Assert.Contains("--lumeo-terminal-max-height:20rem", cut.Find("[data-slot='terminal']").GetAttribute("style")!.Replace(" ", ""));
    }

    // ---- mode precedence --------------------------------------------------------------

    private static readonly IReadOnlyList<Cmd> OneCommand = new[] { new Cmd("ls", new[] { new Line("a.txt") }) };

    [Fact]
    public void Commands_Win_Over_Lines_And_ChildContent()
    {
        var cut = Render(p => p
            .Add(x => x.Commands, OneCommand)
            .Add(x => x.Lines, Sample())
            .AddChildContent("<p id='free'>free</p>"));
        Assert.Single(cut.FindAll("[data-slot='terminal-command']"));
        Assert.Empty(cut.FindAll("#free"));
        Assert.DoesNotContain("npm install", cut.Markup);
    }

    [Fact]
    public void Lines_Win_Over_ChildContent()
    {
        var cut = Render(p => p.Add(x => x.Lines, Sample()).AddChildContent("<p id='free'>free</p>"));
        Assert.Equal(4, cut.FindAll("[data-slot='terminal-line']").Count);
        Assert.Empty(cut.FindAll("#free"));
    }

    [Fact]
    public void ChildContent_Shown_When_No_Lines_Or_Commands()
    {
        var cut = Render(p => p.AddChildContent("<p id='free'>free</p>"));
        Assert.NotNull(cut.Find("[data-slot='terminal-content'] #free"));
    }

    [Fact]
    public void Empty_Lists_Fall_Through()
    {
        var cut = Render(p => p
            .Add(x => x.Commands, Array.Empty<Cmd>())
            .Add(x => x.Lines, Array.Empty<Line>())
            .AddChildContent("<p id='free'>free</p>"));
        Assert.NotNull(cut.Find("#free"));
        var lines = Render(p => p.Add(x => x.Commands, Array.Empty<Cmd>()).Add(x => x.Lines, Sample()));
        Assert.Equal(4, lines.FindAll("[data-slot='terminal-line']").Count);
    }

    // ---- lines ------------------------------------------------------------------------

    [Fact]
    public void Line_Kinds_Prefix_And_Error_Announcement()
    {
        var cut = Render(p => p.Add(x => x.Lines, Sample()));
        var rows = cut.FindAll("[data-slot='terminal-line']");
        Assert.Equal(new[] { "input", "output", "warning", "error" }, rows.Select(r => r.GetAttribute("data-kind")));
        var prefix = rows[0].QuerySelector("[data-slot='terminal-line-prefix']")!;
        Assert.Equal("$", prefix.TextContent);
        Assert.Equal("true", prefix.GetAttribute("aria-hidden"));
        Assert.Equal("Error: ", rows[3].QuerySelector(".sr-only")!.TextContent);
        Assert.Equal("Warning: ", rows[2].QuerySelector(".sr-only")!.TextContent);
        Assert.Null(rows[1].QuerySelector(".sr-only"));
    }

    [Fact]
    public void Text_Is_Escaped_Never_Markup()
    {
        var cut = Render(p => p.Add(x => x.Lines, new[] { new Line("<img src=x onerror=alert(1)>") }));
        Assert.Empty(cut.FindAll("img"));
        Assert.Contains("&lt;img", cut.Markup);
    }

    // ---- line numbers -----------------------------------------------------------------

    [Fact]
    public void LineNumbers_Are_Decorative_And_Off_By_Default()
    {
        Assert.Empty(Render(p => p.Add(x => x.Lines, Sample())).FindAll("[data-slot='terminal-gutter']"));

        var cut = Render(p => p.Add(x => x.Lines, Sample()).Add(x => x.ShowLineNumbers, true));
        var gutters = cut.FindAll("[data-slot='terminal-gutter']");
        Assert.Equal(new[] { "1", "2", "3", "4" }, gutters.Select(g => g.TextContent));
        Assert.All(gutters, g => Assert.Equal("true", g.GetAttribute("aria-hidden")));
    }

    [Fact]
    public void LineNumbers_Never_Enter_Copied_Text()
    {
        var cut = Render(p => p.Add(x => x.Lines, Sample()).Add(x => x.ShowLineNumbers, true));
        cut.Find("[data-slot='terminal-header'] [data-action='copy']").Click();
        Assert.Equal("$ npm install\nadded 3 packages\ndeprecated pkg\nboom", LastCopied());
    }

    // ---- ANSI -------------------------------------------------------------------------

    [Fact]
    public void Ansi_Off_Renders_Text_Verbatim()
    {
        var cut = Render(p => p.Add(x => x.Lines, new[] { new Line("\u001b[31mred\u001b[0m") }));
        Assert.Empty(cut.FindAll("[data-slot='terminal-ansi']"));
    }

    [Fact]
    public void Ansi_On_Decodes_Palette_Style_And_Strips_The_Rest()
    {
        var cut = Render(p => p.Add(x => x.Ansi, true).Add(x => x.Lines, new[]
        {
            new Line("ok \u001b[1;32mPASS\u001b[0m \u001b[2J\u001b]0;title\u0007done"),
        }));
        var span = cut.Find("[data-slot='terminal-ansi']");
        Assert.Equal("PASS", span.TextContent);
        Assert.Equal("2", span.GetAttribute("data-fg"));
        Assert.Equal("true", span.GetAttribute("data-bold"));
        Assert.Null(span.GetAttribute("style"));
        Assert.Equal("ok PASS done", cut.Find("[data-slot='terminal-text']").TextContent);
        // Ordinal: ESC has no weight in culture comparisons and would "match" anywhere.
        Assert.DoesNotContain("\u001b", cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Ansi_TrueColour_Becomes_Inline_Style_From_Validated_Numbers_Only()
    {
        var cut = Render(p => p.Add(x => x.Ansi, true).Add(x => x.Lines, new[]
        {
            new Line("\u001b[38;2;10;20;30;48;5;196mx\u001b[0m \u001b[38;2;1;2;999my"),
        }));
        var spans = cut.FindAll("[data-slot='terminal-ansi']");
        Assert.Single(spans);
        var style = spans[0].GetAttribute("style")!.Replace(" ", "");
        Assert.Equal("color:rgb(10,20,30);background-color:rgb(255,0,0)", style);
        Assert.Contains("y", cut.Find("[data-slot='terminal-text']").TextContent);
    }

    [Fact]
    public void Ansi_Markup_In_Text_Stays_Text()
    {
        var cut = Render(p => p.Add(x => x.Ansi, true).Add(x => x.Lines, new[] { new Line("\u001b[31m<b onclick=1>x</b>") }));
        Assert.Empty(cut.FindAll("b"));
        Assert.Contains("&lt;b onclick=1&gt;", cut.Markup);
    }

    [Fact]
    public void Copy_Strips_Ansi_Only_When_Ansi_Is_On()
    {
        var lines = new[] { new Line("\u001b[31mred\u001b[0m", Kind.Output, ">") };
        var on = Render(p => p.Add(x => x.Ansi, true).Add(x => x.Lines, lines));
        on.Find("[data-action='copy']").Click();
        Assert.Equal("> red", LastCopied());
    }

    // ---- command blocks ---------------------------------------------------------------

    private static IReadOnlyList<Cmd> ThreeStates() => new[]
    {
        new Cmd("build", new[] { new Line("compiling") }, CmdState.Running, Key: "a"),
        new Cmd("test", new[] { new Line("12 passed", Kind.Success) }, CmdState.Succeeded, 0, TimeSpan.FromSeconds(2.5), "b"),
        new Cmd("deploy", new[] { new Line("denied", Kind.Error) }, CmdState.Failed, 1, TimeSpan.FromMilliseconds(250), "c"),
    };

    [Fact]
    public void Command_Block_Shows_Prompt_Command_State_And_Meta()
    {
        var cut = Render(p => p.Add(x => x.Commands, ThreeStates()));
        var blocks = cut.FindAll("[data-slot='terminal-command']");
        Assert.Equal(new[] { "running", "succeeded", "failed" }, blocks.Select(b => b.GetAttribute("data-state")));
        Assert.Equal("test", blocks[1].QuerySelector("[data-slot='terminal-command-text']")!.TextContent);
        Assert.Equal("$", blocks[1].QuerySelector("[data-slot='terminal-prompt']")!.TextContent);
        Assert.Equal("Exit code 0 · 2.5 s", blocks[1].QuerySelector("[data-slot='terminal-meta']")!.TextContent);
        Assert.Equal("Exit code 1 · 250 ms", blocks[2].QuerySelector("[data-slot='terminal-meta']")!.TextContent);
        Assert.Null(blocks[0].QuerySelector("[data-slot='terminal-meta']"));
    }

    [Fact]
    public void Running_Uses_The_Lumeo_Spinner_Others_Use_A_Labelled_Icon()
    {
        var cut = Render(p => p.Add(x => x.Commands, ThreeStates()));
        var blocks = cut.FindAll("[data-slot='terminal-command']");
        var spinner = blocks[0].QuerySelector("[data-slot='spinner']")!;
        Assert.Equal("Running", spinner.GetAttribute("aria-label"));
        var ok = blocks[1].QuerySelector("[data-slot='terminal-state']")!;
        Assert.Equal("img", ok.GetAttribute("role"));
        Assert.Equal("Succeeded", ok.GetAttribute("aria-label"));
        Assert.Equal("Failed", blocks[2].QuerySelector("[data-slot='terminal-state']")!.GetAttribute("aria-label"));
        Assert.Null(blocks[1].QuerySelector("[data-slot='spinner']"));
    }

    [Fact]
    public void StateLabel_Func_Renames_States()
    {
        var cut = Render(p => p
            .Add(x => x.Commands, ThreeStates())
            .Add(x => x.StateLabel, s => s switch { CmdState.Running => "läuft", CmdState.Succeeded => "gut", _ => "schlecht" }));
        var states = cut.FindAll("[data-slot='terminal-state']");
        Assert.Equal("läuft", states[0].QuerySelector("[data-slot='spinner']")!.GetAttribute("aria-label"));
        Assert.Equal("gut", states[1].GetAttribute("aria-label"));
        Assert.Equal("schlecht", states[2].GetAttribute("aria-label"));
    }

    [Fact]
    public void Edit_And_RunAgain_Need_A_Handler()
    {
        var cut = Render(p => p.Add(x => x.Commands, ThreeStates()));
        Assert.Empty(cut.FindAll("[data-action='edit']"));
        Assert.Empty(cut.FindAll("[data-action='run-again']"));
        Assert.Equal(3, cut.FindAll("[data-slot='terminal-command'] [data-action='copy']").Count);
    }

    [Fact]
    public void Edit_And_RunAgain_Hidden_While_Running()
    {
        var cut = Render(p => p
            .Add(x => x.Commands, ThreeStates())
            .Add(x => x.OnEdit, EventCallback.Factory.Create<Cmd>(this, _ => { }))
            .Add(x => x.OnRunAgain, EventCallback.Factory.Create<Cmd>(this, _ => { })));
        var blocks = cut.FindAll("[data-slot='terminal-command']");
        Assert.Empty(blocks[0].QuerySelectorAll("[data-action='edit'], [data-action='run-again']"));
        foreach (var b in blocks.Skip(1))
        {
            Assert.NotNull(b.QuerySelector("[data-action='edit']"));
            Assert.NotNull(b.QuerySelector("[data-action='run-again']"));
        }
        // Copy stays available on a running block.
        Assert.NotNull(blocks[0].QuerySelector("[data-action='copy']"));
    }

    [Fact]
    public void Only_The_Supplied_Callback_Gets_A_Button()
    {
        var onlyEdit = Render(p => p
            .Add(x => x.Commands, ThreeStates())
            .Add(x => x.OnEdit, EventCallback.Factory.Create<Cmd>(this, _ => { })));
        Assert.Equal(2, onlyEdit.FindAll("[data-action='edit']").Count);
        Assert.Empty(onlyEdit.FindAll("[data-action='run-again']"));
    }

    [Fact]
    public void Buttons_Raise_Callbacks_With_Their_Command()
    {
        var states = ThreeStates();
        Cmd? edited = null, rerun = null;
        var cut = Render(p => p
            .Add(x => x.Commands, states)
            .Add(x => x.OnEdit, EventCallback.Factory.Create<Cmd>(this, c => edited = c))
            .Add(x => x.OnRunAgain, EventCallback.Factory.Create<Cmd>(this, c => rerun = c)));
        cut.FindAll("[data-slot='terminal-command']")[2].QuerySelector("[data-action='edit']")!.Click();
        Assert.Same(states[2], edited);
        cut.FindAll("[data-slot='terminal-command']")[1].QuerySelector("[data-action='run-again']")!.Click();
        Assert.Same(states[1], rerun);
    }

    [Fact]
    public void Button_Labels_Are_Overridable()
    {
        var cut = Render(p => p
            .Add(x => x.Commands, ThreeStates())
            .Add(x => x.CopyLabel, "Kopieren").Add(x => x.EditLabel, "Ändern").Add(x => x.RunAgainLabel, "Nochmal")
            .Add(x => x.OnEdit, EventCallback.Factory.Create<Cmd>(this, _ => { }))
            .Add(x => x.OnRunAgain, EventCallback.Factory.Create<Cmd>(this, _ => { })));
        var block = cut.FindAll("[data-slot='terminal-command']")[1];
        Assert.Equal("Kopieren", block.QuerySelector("[data-action='copy'] [data-slot='terminal-action-label']")!.TextContent);
        Assert.Equal("Ändern", block.QuerySelector("[data-action='edit']")!.TextContent.Trim());
        Assert.Equal("Nochmal", block.QuerySelector("[data-action='run-again']")!.TextContent.Trim());
    }

    [Fact]
    public void Default_Labels_Follow_The_UI_Culture()
    {
        var original = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-DE");
            var cut = Render(p => p
                .Add(x => x.Commands, ThreeStates())
                .Add(x => x.OnEdit, EventCallback.Factory.Create<Cmd>(this, _ => { })));
            Assert.Equal("Kopieren", cut.Find("[data-slot='terminal-command'] [data-action='copy']").TextContent.Trim());
            Assert.Contains("Bearbeiten", cut.Markup);
            Assert.Equal("Erfolgreich", cut.FindAll("[data-slot='terminal-state']")[1].GetAttribute("aria-label"));
        }
        finally { CultureInfo.CurrentUICulture = original; }
    }

    [Fact]
    public void Commands_Output_Honours_LineNumbers_Per_Block()
    {
        var cmds = new[]
        {
            new Cmd("a", new[] { new Line("x"), new Line("y") }),
            new Cmd("b", new[] { new Line("z") }),
        };
        var cut = Render(p => p.Add(x => x.Commands, cmds).Add(x => x.ShowLineNumbers, true));
        Assert.Equal(new[] { "1", "2", "1" }, cut.FindAll("[data-slot='terminal-gutter']").Select(g => g.TextContent));
    }

    // ---- copy -------------------------------------------------------------------------

    [Fact]
    public void Header_Copy_Copies_Command_Transcripts()
    {
        var cut = Render(p => p.Add(x => x.Commands, ThreeStates()));
        cut.Find("[data-slot='terminal-header'] [data-action='copy']").Click();
        Assert.Equal("$ build\ncompiling\n$ test\n12 passed\n$ deploy\ndenied", LastCopied());
    }

    [Fact]
    public void Block_Copy_Copies_Only_That_Block()
    {
        var cut = Render(p => p.Add(x => x.Commands, ThreeStates()).Add(x => x.Prompt, ">"));
        cut.FindAll("[data-slot='terminal-command']")[1].QuerySelector("[data-action='copy']")!.Click();
        Assert.Equal("> test\n12 passed", LastCopied());
    }

    [Fact]
    public void Copy_Shows_Copied_Then_Raises_OnCopy()
    {
        string? got = null;
        var cut = Render(p => p
            .Add(x => x.Lines, Sample())
            .Add(x => x.OnCopy, EventCallback.Factory.Create<string>(this, t => got = t)));
        var btn = cut.Find("[data-slot='terminal-header'] [data-action='copy']");
        Assert.Equal("Copy", btn.TextContent.Trim());
        btn.Click();
        Assert.Equal("Copied", cut.Find("[data-slot='terminal-header'] [data-action='copy']").TextContent.Trim());
        Assert.StartsWith("$ npm install", got);
    }

    [Fact]
    public void Failed_Clipboard_Write_Neither_Confirms_Nor_Raises()
    {
        _module.SetupVoid("copyToClipboard", _ => true).SetException(new JSException("denied"));
        var raised = false;
        var cut = Render(p => p
            .Add(x => x.Lines, Sample())
            .Add(x => x.OnCopy, EventCallback.Factory.Create<string>(this, _ => raised = true)));
        cut.Find("[data-action='copy']").Click();
        Assert.False(raised);
        Assert.Equal("Copy", cut.Find("[data-action='copy']").TextContent.Trim());
    }

    [Fact]
    public void ShowCopyButton_False_Hides_The_Header_Button()
    {
        var cut = Render(p => p.Add(x => x.Lines, Sample()).Add(x => x.ShowCopyButton, false));
        Assert.Empty(cut.FindAll("[data-slot='terminal-header'] [data-action='copy']"));
    }

    [Fact]
    public void ChildContent_Copy_Needs_CopyText()
    {
        var plain = Render(p => p.AddChildContent("hello"));
        Assert.Empty(plain.FindAll("[data-action='copy']"));

        var withText = Render(p => p.AddChildContent("hello").Add(x => x.CopyText, "hello world"));
        withText.Find("[data-action='copy']").Click();
        Assert.Equal("hello world", LastCopied());
    }

    [Fact]
    public void CopyText_Overrides_The_Computed_Transcript()
    {
        var cut = Render(p => p.Add(x => x.Lines, Sample()).Add(x => x.CopyText, "custom"));
        cut.Find("[data-action='copy']").Click();
        Assert.Equal("custom", LastCopied());
    }

    // ---- auto scroll ------------------------------------------------------------------

    [Fact]
    public void AutoScroll_Registers_The_Shared_Observer_On_The_Body()
    {
        var cut = Render(p => p.Add(x => x.Lines, Sample()));
        var bodyId = cut.Find("[data-slot='terminal-body']").Id;
        cut.WaitForAssertion(() => Assert.Contains(_module.Invocations,
            i => i.Identifier == "ai.observeAutoScroll" && (i.Arguments[0] as string) == bodyId));
    }

    [Fact]
    public void AutoScroll_False_Never_Registers_And_Toggle_Reconciles()
    {
        var cut = Render(p => p.Add(x => x.AutoScroll, false).Add(x => x.Lines, Sample()));
        Assert.DoesNotContain(_module.Invocations, i => i.Identifier == "ai.observeAutoScroll");
        cut.Render(p => p.Add(x => x.AutoScroll, true));
        cut.WaitForAssertion(() => Assert.Contains(_module.Invocations, i => i.Identifier == "ai.observeAutoScroll"));
        cut.Render(p => p.Add(x => x.AutoScroll, false));
        cut.WaitForAssertion(() => Assert.Contains(_module.Invocations, i => i.Identifier == "ai.disposeAutoScroll"));
    }

    [Fact]
    public async Task Dispose_Unregisters_AutoScroll()
    {
        var cut = Render(p => p.Add(x => x.Lines, Sample()));
        cut.WaitForAssertion(() => Assert.Contains(_module.Invocations, i => i.Identifier == "ai.observeAutoScroll"));
        await cut.InvokeAsync(() => ((IAsyncDisposable)cut.Instance).DisposeAsync().AsTask());
        Assert.Contains(_module.Invocations, i => i.Identifier == "ai.disposeAutoScroll");
    }

    // ---- helpers ----------------------------------------------------------------------

    [Theory]
    [InlineData(0, "0 ms")]
    [InlineData(250, "250 ms")]
    [InlineData(1000, "1 s")]
    [InlineData(2500, "2.5 s")]
    [InlineData(61000, "1 min 1 s")]
    public void FormatDuration(int ms, string expected)
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            Assert.Equal(expected, Lumeo.Terminal.FormatDuration(TimeSpan.FromMilliseconds(ms)));
        }
        finally { CultureInfo.CurrentCulture = original; }
    }

    // ---- localization -----------------------------------------------------------------

    [Theory]
    [InlineData("en")] [InlineData("de")] [InlineData("es")] [InlineData("fr")] [InlineData("it")]
    [InlineData("pt")] [InlineData("nl")] [InlineData("pl")] [InlineData("ja")] [InlineData("zh")]
    [InlineData("ko")] [InlineData("ar")] [InlineData("ru")] [InlineData("tr")]
    public void Every_Shipped_Locale_Has_All_Terminal_Keys(string culture)
    {
        var options = new Lumeo.Services.Localization.LumeoLocalizationOptions();
        Lumeo.Services.Localization.LumeoDefaultStrings.ApplyDefaults(options);
        var bucket = options.Translations[culture];
        foreach (var key in new[] { "Title", "Copy", "Copied", "Edit", "RunAgain", "Running", "Succeeded", "Failed", "KindError", "KindWarning", "ExitCode" })
            Assert.True(bucket.ContainsKey("Terminal." + key), $"Terminal.{key} missing in {culture}");
        Assert.Contains("{0}", bucket["Terminal.ExitCode"]);
    }

    [Fact]
    public void Appending_Lines_Rerenders_Without_Throwing()
    {
        var list = new List<Line> { new("one") };
        var cut = Render(p => p.Add(x => x.Lines, list));
        list.Add(new Line("two", Kind.Success));
        cut.Render(p => p.Add(x => x.Lines, list));
        Assert.Equal(2, cut.FindAll("[data-slot='terminal-line']").Count);
    }
}

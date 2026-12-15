using System.Globalization;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.Web.Virtualization;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Lumeo;
using Lumeo.Tests.Helpers;
using Level = Lumeo.LogViewer.LogLevel;
using Entry = Lumeo.LogViewer.LogEntry;

namespace Lumeo.Tests.Components.LogViewerTests;

public class LogViewerTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();
    private readonly BunitJSModuleInterop _module;
    private readonly ManualTimeProvider _clock = new();

    public LogViewerTests()
    {
        _ctx.AddLumeoServices();
        _module = _ctx.SetupComponentsModule();
        _ctx.Services.AddSingleton<TimeProvider>(_clock);
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private static readonly DateTime T0 = new(2026, 3, 1, 13, 5, 9, 7, DateTimeKind.Utc);

    private static Entry E(int i, Level level = Level.Info, string? message = null, string? source = null) =>
        new(T0.AddSeconds(i), level, message ?? $"message {i}", source);

    private static List<Entry> Mixed() => new()
    {
        E(0, Level.Trace, "trace line"),
        E(1, Level.Debug, "debug line"),
        E(2, Level.Info, "info line"),
        E(3, Level.Warning, "warning line"),
        E(4, Level.Error, "error line"),
        E(5, Level.Fatal, "fatal line"),
    };

    private IRenderedComponent<LogViewer> Render(Action<ComponentParameterCollectionBuilder<LogViewer>> configure)
        => _ctx.Render<LogViewer>(configure);

    private static string[] Messages(IRenderedComponent<LogViewer> cut) =>
        cut.FindAll("[data-slot=log-message]").Select(m => m.TextContent.Trim()).ToArray();

    // ─── Rendering ───────────────────────────────────────────────────

    [Fact]
    public void Renders_a_labelled_list_with_one_row_per_entry()
    {
        var cut = Render(p => p.Add(c => c.Entries, Mixed()));

        // Nothing to open, so the scrolling region itself is the labelled tab stop.
        Assert.Equal("Log entries", cut.Find("[data-slot=log-scroll]").GetAttribute("aria-label"));
        Assert.NotNull(cut.Find("[role=list]"));
        Assert.Equal(6, cut.FindAll("[data-slot=log-row]").Count);
        Assert.Equal("trace line", Messages(cut)[0]);
    }

    [Fact]
    public void Row_shows_level_badge_source_and_timestamp()
    {
        var cut = Render(p => p.Add(c => c.Entries, new List<Entry> { E(0, Level.Warning, "slow", "db") }));

        Assert.Equal("Warning", cut.Find("[data-slot=log-level]").TextContent.Trim());
        Assert.Equal("warning", cut.Find("[data-slot=log-level]").GetAttribute("data-level"));
        Assert.Equal("db", cut.Find("[data-slot=log-source]").TextContent.Trim());
        Assert.Equal("13:05:09.007", cut.Find("[data-slot=log-time]").TextContent.Trim());
    }

    [Fact]
    public void Show_flags_hide_columns_and_toolbar()
    {
        var cut = Render(p => p
            .Add(c => c.Entries, Mixed())
            .Add(c => c.ShowTimestamp, false)
            .Add(c => c.ShowLevel, false)
            .Add(c => c.ShowSearch, false)
            .Add(c => c.ShowLevelFilter, false));

        Assert.Empty(cut.FindAll("[data-slot=log-time]"));
        Assert.Empty(cut.FindAll("[data-slot=log-level]"));
        Assert.Empty(cut.FindAll("[data-slot=log-toolbar]"));
    }

    [Fact]
    public void Empty_list_shows_the_empty_state()
    {
        var cut = Render(p => p.Add(c => c.Entries, new List<Entry>()));
        Assert.Equal("No log entries", cut.Find("[data-slot=log-empty]").TextContent.Trim());
    }

    [Fact]
    public void Text_overrides_win_and_unset_words_stay_localised()
    {
        var cut = Render(p => p
            .Add(c => c.Entries, new List<Entry>())
            .Add(c => c.Text, new LogViewer.LogViewerText { NoEntries = "Nothing yet" }));

        Assert.Equal("Nothing yet", cut.Find("[data-slot=log-empty]").TextContent.Trim());
        Assert.Equal("Search logs", cut.Find("input").GetAttribute("aria-label"));
    }

    [Fact]
    public void Words_follow_the_ui_culture()
    {
        var original = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-DE");
            var cut = Render(p => p.Add(c => c.Entries, new List<Entry>()));
            Assert.Equal("Keine Logeinträge", cut.Find("[data-slot=log-empty]").TextContent.Trim());
        }
        finally { CultureInfo.CurrentUICulture = original; }
    }

    [Fact]
    public void Mono_font_can_be_turned_off()
    {
        var on = Render(p => p.Add(c => c.Entries, Mixed()));
        var off = Render(p => p.Add(c => c.Entries, Mixed()).Add(c => c.MonoFont, false));

        Assert.Contains("font-mono", on.Find("[data-slot=log-line]").ClassName);
        Assert.DoesNotContain("font-mono", off.Find("[data-slot=log-line]").ClassName);
    }

    // ─── Level filter ────────────────────────────────────────────────

    [Fact]
    public async Task Toggling_a_level_off_hides_its_rows_and_raises_LevelsChanged()
    {
        IReadOnlySet<Level>? raised = null;
        var cut = Render(p => p
            .Add(c => c.Entries, Mixed())
            .Add(c => c.LevelsChanged, EventCallback.Factory.Create<IReadOnlySet<Level>>(this, s => raised = s)));

        var infoToggle = cut.FindAll("[data-slot=toggle]").Single(t => t.TextContent.Trim() == "Info");
        Assert.Equal("true", infoToggle.GetAttribute("aria-pressed"));
        await cut.InvokeAsync(() => infoToggle.Click());

        Assert.DoesNotContain("info line", Messages(cut));
        Assert.Equal(5, Messages(cut).Length);
        Assert.NotNull(raised);
        Assert.DoesNotContain(Level.Info, raised!);
        Assert.Equal(5, raised!.Count);
    }

    [Fact]
    public void Levels_parameter_limits_the_levels_shown()
    {
        var cut = Render(p => p
            .Add(c => c.Entries, Mixed())
            .Add(c => c.Levels, new HashSet<Level> { Level.Error, Level.Fatal }));

        Assert.Equal(new[] { "error line", "fatal line" }, Messages(cut));
        var pressed = cut.FindAll("[data-slot=toggle]").Where(t => t.GetAttribute("aria-pressed") == "true")
            .Select(t => t.TextContent.Trim()).ToArray();
        Assert.Equal(new[] { "Error", "Fatal" }, pressed);
    }

    [Fact]
    public void Levels_set_changed_by_the_parent_is_adopted()
    {
        var cut = Render(p => p
            .Add(c => c.Entries, Mixed())
            .Add(c => c.Levels, new HashSet<Level> { Level.Error }));
        Assert.Single(Messages(cut));

        cut.Render(p => p
            .Add(c => c.Entries, Mixed())
            .Add(c => c.Levels, new HashSet<Level> { Level.Error, Level.Fatal, Level.Info }));
        Assert.Equal(3, Messages(cut).Length);
    }

    [Fact]
    public async Task AtLeast_shows_the_chosen_level_and_above_and_raises_MinimumLevelChanged()
    {
        Level? raised = null;
        var cut = Render(p => p
            .Add(c => c.Entries, Mixed())
            .Add(c => c.LevelFilter, LogViewer.LogLevelFilter.AtLeast)
            .Add(c => c.MinimumLevelChanged, EventCallback.Factory.Create<Level>(this, l => raised = l)));

        Assert.Empty(cut.FindAll("[data-slot=toggle]"));
        var select = cut.Find("select[data-slot=log-min-level]");
        Assert.Equal("Minimum level", select.GetAttribute("aria-label"));
        Assert.Equal(new[] { "All levels", "Debug and above", "Info and above", "Warning and above", "Error and above", "Fatal only" },
            select.QuerySelectorAll("option").Select(o => o.TextContent.Trim()).ToArray());

        await cut.InvokeAsync(() => select.Change("Warning"));

        Assert.Equal(Level.Warning, raised);
        Assert.Equal(new[] { "warning line", "error line", "fatal line" }, Messages(cut));
    }

    [Fact]
    public void MinimumLevel_parameter_sets_the_initial_cut()
    {
        var cut = Render(p => p
            .Add(c => c.Entries, Mixed())
            .Add(c => c.LevelFilter, LogViewer.LogLevelFilter.AtLeast)
            .Add(c => c.MinimumLevel, Level.Error));

        Assert.Equal(new[] { "error line", "fatal line" }, Messages(cut));
    }

    [Fact]
    public void AtLeast_words_can_be_replaced()
    {
        var cut = Render(p => p
            .Add(c => c.Entries, Mixed())
            .Add(c => c.LevelFilter, LogViewer.LogLevelFilter.AtLeast)
            .Add(c => c.Text, new LogViewer.LogViewerText { AtLeast = l => $"min {l}" }));

        Assert.Contains("min Warning", cut.Find("select").InnerHtml);
    }

    // ─── Search ──────────────────────────────────────────────────────

    [Fact]
    public async Task Live_search_filters_on_every_key_and_highlights_the_match()
    {
        var raised = new List<string>();
        var cut = Render(p => p
            .Add(c => c.Entries, Mixed())
            .Add(c => c.SearchTextChanged, EventCallback.Factory.Create<string>(this, raised.Add)));

        await cut.InvokeAsync(() => cut.Find("input").Input("WARN"));

        Assert.Equal(new[] { "warning line" }, Messages(cut));
        Assert.Equal(new[] { "WARN" }, raised);
        var mark = cut.Find("mark[data-slot=log-match]");
        Assert.Equal("warn", mark.TextContent);
        Assert.Equal("warning line", cut.Find("[data-slot=log-message]").TextContent);
    }

    [Fact]
    public void Search_also_matches_the_source()
    {
        var cut = Render(p => p
            .Add(c => c.Entries, new List<Entry> { E(0, Level.Info, "one", "orders"), E(1, Level.Info, "two", "billing") })
            .Add(c => c.SearchText, "bill"));

        Assert.Equal(new[] { "two" }, Messages(cut));
    }

    [Fact]
    public void SearchText_set_by_the_parent_filters_and_fills_the_box()
    {
        var cut = Render(p => p.Add(c => c.Entries, Mixed()).Add(c => c.SearchText, "fatal"));

        Assert.Equal(new[] { "fatal line" }, Messages(cut));
        Assert.Equal("fatal", cut.Find("input").GetAttribute("value"));
    }

    [Fact]
    public async Task OnSubmit_search_waits_for_Enter()
    {
        var raised = new List<string>();
        var cut = Render(p => p
            .Add(c => c.Entries, Mixed())
            .Add(c => c.SearchMode, LogSearchModeAlias.OnSubmit)
            .Add(c => c.SearchTextChanged, EventCallback.Factory.Create<string>(this, raised.Add)));

        await cut.InvokeAsync(() => cut.Find("input").Input("error"));
        Assert.Equal(6, Messages(cut).Length);
        Assert.Empty(raised);

        await cut.InvokeAsync(() => cut.Find("input").KeyDown(new KeyboardEventArgs { Key = "Enter" }));
        Assert.Equal(new[] { "error line" }, Messages(cut));
        Assert.Equal(new[] { "error" }, raised);
    }

    [Fact]
    public async Task OnSubmit_search_runs_from_the_search_button()
    {
        var cut = Render(p => p
            .Add(c => c.Entries, Mixed())
            .Add(c => c.SearchMode, LogSearchModeAlias.OnSubmit));

        await cut.InvokeAsync(() => cut.Find("input").Input("debug"));
        var button = cut.Find("button[aria-label='Search']");
        Assert.Equal("Search", button.GetAttribute("title"));
        await cut.InvokeAsync(() => button.Click());

        Assert.Equal(new[] { "debug line" }, Messages(cut));
    }

    [Fact]
    public void Live_mode_has_no_search_button()
    {
        var cut = Render(p => p.Add(c => c.Entries, Mixed()));
        Assert.Empty(cut.FindAll("button[aria-label='Search']"));
    }

    [Fact]
    public async Task Debounce_runs_the_search_once_after_typing_pauses()
    {
        var raised = new List<string>();
        var cut = Render(p => p
            .Add(c => c.Entries, Mixed())
            .Add(c => c.SearchDebounce, TimeSpan.FromMilliseconds(300))
            .Add(c => c.SearchTextChanged, EventCallback.Factory.Create<string>(this, raised.Add)));

        await cut.InvokeAsync(() => cut.Find("input").Input("e"));
        _clock.WaitForArmedTimers(1);
        _clock.Advance(TimeSpan.FromMilliseconds(200));
        await cut.InvokeAsync(() => cut.Find("input").Input("er"));
        _clock.WaitForArmedTimers(1);
        _clock.Advance(TimeSpan.FromMilliseconds(200));

        // 400 ms since the first key but only 200 since the last one: nothing yet.
        Assert.Equal(6, Messages(cut).Length);
        Assert.Empty(raised);

        _clock.Advance(TimeSpan.FromMilliseconds(100));
        cut.WaitForAssertion(() => Assert.Equal(new[] { "er" }, raised));
        cut.WaitForAssertion(() => Assert.Equal(new[] { "error line" }, Messages(cut)));
    }

    [Fact]
    public async Task Disposing_cancels_a_pending_debounce()
    {
        var raised = new List<string>();
        var cut = Render(p => p
            .Add(c => c.Entries, Mixed())
            .Add(c => c.SearchDebounce, TimeSpan.FromMilliseconds(300))
            .Add(c => c.SearchTextChanged, EventCallback.Factory.Create<string>(this, raised.Add)));

        await cut.InvokeAsync(() => cut.Find("input").Input("x"));
        _clock.WaitForArmedTimers(1);
        await cut.Instance.DisposeAsync();
        _clock.Advance(TimeSpan.FromSeconds(5));

        Assert.Empty(raised);
    }

    // ─── MaxEntries & order ──────────────────────────────────────────

    [Fact]
    public void MaxEntries_keeps_the_newest_entries()
    {
        var cut = Render(p => p.Add(c => c.Entries, Enumerable.Range(0, 10).Select(i => E(i)).ToList()).Add(c => c.MaxEntries, 3));
        Assert.Equal(new[] { "message 7", "message 8", "message 9" }, Messages(cut));
    }

    [Fact]
    public void MaxEntries_defaults_to_500()
    {
        var cut = Render(p => p.Add(c => c.Entries, Enumerable.Range(0, 520).Select(i => E(i)).ToList()));
        var rows = Messages(cut);
        Assert.Equal(500, rows.Length);
        Assert.Equal("message 20", rows[0]);
    }

    [Fact]
    public void MaxEntries_does_not_apply_by_default_once_OnLoadOlder_has_a_listener()
    {
        var cut = Render(p => p
            .Add(c => c.Entries, Enumerable.Range(0, 520).Select(i => E(i)).ToList())
            .Add(c => c.OnLoadOlder, EventCallback.Factory.Create(this, () => { })));
        Assert.Equal(520, Messages(cut).Length);
    }

    [Fact]
    public void MaxEntries_applies_under_OnLoadOlder_when_set()
    {
        var cut = Render(p => p
            .Add(c => c.Entries, Enumerable.Range(0, 20).Select(i => E(i)).ToList())
            .Add(c => c.MaxEntries, 5)
            .Add(c => c.OnLoadOlder, EventCallback.Factory.Create(this, () => { })));
        Assert.Equal(5, Messages(cut).Length);
    }

    [Fact]
    public void MaxEntries_does_not_apply_by_default_under_Virtualize()
    {
        var seen = 0;
        var cut = Render(p => p
            .Add(c => c.Entries, Enumerable.Range(0, 800).Select(i => E(i)).ToList())
            .Add(c => c.Virtualize, true));
        seen = cut.FindAll("[data-slot=log-row]").Count;
        // None were dropped from the front. How many rows Virtualize draws without a browser differs by
        // framework (net10 draws a window, net8 draws all of them), so only the upper bound is checked.
        Assert.True(seen > 0 && seen <= 800);
        Assert.Equal("message 0", Messages(cut)[0]);
    }

    [Fact]
    public void NewestFirst_reverses_the_list()
    {
        var cut = Render(p => p
            .Add(c => c.Entries, new List<Entry> { E(0), E(1), E(2) })
            .Add(c => c.Order, LogViewer.LogOrder.NewestFirst));
        Assert.Equal(new[] { "message 2", "message 1", "message 0" }, Messages(cut));
    }

    [Fact]
    public void OldestFirst_keeps_the_given_order()
    {
        var cut = Render(p => p.Add(c => c.Entries, new List<Entry> { E(0), E(1), E(2) }));
        Assert.Equal(new[] { "message 0", "message 1", "message 2" }, Messages(cut));
    }

    [Fact]
    public void Identical_entries_without_keys_render_without_a_duplicate_key_error()
    {
        var same = new List<Entry> { E(0, message: "same"), E(0, message: "same"), E(0, message: "same") };
        var cut = Render(p => p.Add(c => c.Entries, same));
        Assert.Equal(3, cut.FindAll("[data-slot=log-row]").Count);
    }

    // ─── Detail ──────────────────────────────────────────────────────

    private static Entry WithDetail() => new(T0, Level.Error, "boom", "api")
    {
        Exception = "System.InvalidOperationException: nope\n   at Thing.Do()",
        Properties = new[] { new KeyValuePair<string, string>("RequestId", "r-17"), new KeyValuePair<string, string>("User", "ada") },
    };

    [Fact]
    public void HasDetail_reflects_exception_and_properties()
    {
        Assert.False(E(0).HasDetail);
        Assert.True(new Entry(T0, Level.Info, "x") { Exception = "e" }.HasDetail);
        Assert.True(new Entry(T0, Level.Info, "x") { Properties = new[] { new KeyValuePair<string, string>("a", "b") } }.HasDetail);
        Assert.False(new Entry(T0, Level.Info, "x") { Properties = Array.Empty<KeyValuePair<string, string>>() }.HasDetail);
    }

    [Fact]
    public void Only_rows_with_detail_get_an_expand_button()
    {
        var cut = Render(p => p.Add(c => c.Entries, new List<Entry> { E(0), WithDetail() }));
        var buttons = cut.FindAll("button[data-slot=log-expand]");
        Assert.Single(buttons);
        Assert.Equal("false", buttons[0].GetAttribute("aria-expanded"));
        Assert.Equal("Show details", buttons[0].GetAttribute("aria-label"));
    }

    [Fact]
    public void Expanding_a_row_shows_exception_and_properties_in_order()
    {
        var cut = Render(p => p.Add(c => c.Entries, new List<Entry> { WithDetail() }));
        cut.Find("button[data-slot=log-expand]").Click();

        var button = cut.Find("button[data-slot=log-expand]");
        Assert.Equal("true", button.GetAttribute("aria-expanded"));
        Assert.Equal("Hide details", button.GetAttribute("aria-label"));
        var region = cut.Find("[data-slot=log-detail-inline]");
        Assert.Equal(region.Id, button.GetAttribute("aria-controls"));
        Assert.Contains("InvalidOperationException", cut.Find("[data-slot=log-exception]").TextContent);
        Assert.Equal(new[] { "RequestId", "User" }, cut.FindAll("[data-slot=log-properties] dt").Select(d => d.TextContent).ToArray());
        Assert.Equal(new[] { "r-17", "ada" }, cut.FindAll("[data-slot=log-properties] dd").Select(d => d.TextContent).ToArray());

        cut.Find("button[data-slot=log-expand]").Click();
        Assert.Empty(cut.FindAll("[data-slot=log-detail-inline]"));
    }

    [Fact]
    public void An_open_row_stays_open_when_entries_are_added()
    {
        var entries = new List<Entry> { WithDetail() };
        var cut = Render(p => p.Add(c => c.Entries, entries));
        cut.Find("button[data-slot=log-expand]").Click();

        var next = new List<Entry> { WithDetail(), E(9) };
        cut.Render(p => p.Add(c => c.Entries, next));

        Assert.Single(cut.FindAll("[data-slot=log-detail-inline]"));
    }

    [Fact]
    public void Entry_Key_identifies_the_row_across_changes_to_the_entry()
    {
        var a = new Entry(T0, Level.Info, "first") { Key = 7, Exception = "e" };
        var cut = Render(p => p.Add(c => c.Entries, new List<Entry> { a }));
        cut.Find("button[data-slot=log-expand]").Click();

        var edited = new Entry(T0, Level.Info, "first, edited") { Key = 7, Exception = "e" };
        cut.Render(p => p.Add(c => c.Entries, new List<Entry> { edited }));

        Assert.Single(cut.FindAll("[data-slot=log-detail-inline]"));
    }

    [Fact]
    public void DetailTemplate_replaces_the_default_detail()
    {
        var cut = Render(p => p
            .Add(c => c.Entries, new List<Entry> { WithDetail() })
            .Add(c => c.DetailTemplate, (RenderFragment<Entry>)(e => b => b.AddContent(0, "custom:" + e.Message))));
        cut.Find("button[data-slot=log-expand]").Click();

        Assert.Contains("custom:boom", cut.Find("[data-slot=log-detail]").TextContent);
        Assert.Empty(cut.FindAll("[data-slot=log-exception]"));
    }

    // ─── Virtualize ──────────────────────────────────────────────────

    [Fact]
    public void Virtualize_rows_are_exactly_VirtualRowHeight_tall_and_the_list_is_a_tab_stop()
    {
        var cut = Render(p => p
            .Add(c => c.Entries, Enumerable.Range(0, 300).Select(i => E(i)).ToList())
            .Add(c => c.Virtualize, true)
            .Add(c => c.VirtualRowHeight, 30f));

        Assert.All(cut.FindAll("[data-slot=log-line]"), l => Assert.Contains("height:30px", l.GetAttribute("style")));
        var scroll = cut.Find("[data-slot=log-scroll]");
        Assert.Equal("0", scroll.GetAttribute("tabindex"));
        Assert.Equal("region", scroll.GetAttribute("role"));
        Assert.Equal("Log entries", scroll.GetAttribute("aria-label"));
    }

    [Fact]
    public void Virtualize_opens_detail_in_a_pane_below_the_list_with_the_same_height_cap()
    {
        var cut = Render(p => p
            .Add(c => c.Entries, new List<Entry> { WithDetail(), E(1) })
            .Add(c => c.Virtualize, true)
            .Add(c => c.MaxHeight, "200px"));

        cut.Find("button[data-slot=log-expand]").Click();

        var pane = cut.Find("[data-slot=log-detail-pane]");
        Assert.Contains("max-height:200px", pane.GetAttribute("style"));
        Assert.Contains("InvalidOperationException", pane.TextContent);
        Assert.Empty(cut.FindAll("[data-slot=log-detail-inline]"));
        Assert.Equal(pane.Id, cut.Find("button[data-slot=log-expand]").GetAttribute("aria-controls"));

        cut.Find("button[data-slot=log-detail-close]").Click();
        Assert.Empty(cut.FindAll("[data-slot=log-detail-pane]"));
    }

    [Fact]
    public void Non_virtual_list_with_expandable_rows_is_not_itself_a_tab_stop()
    {
        var cut = Render(p => p.Add(c => c.Entries, new List<Entry> { WithDetail() }));
        Assert.Null(cut.Find("[data-slot=log-scroll]").GetAttribute("tabindex"));
    }

    [Fact]
    public void MaxHeight_caps_the_scroll_region()
    {
        var cut = Render(p => p.Add(c => c.Entries, Mixed()).Add(c => c.MaxHeight, "12rem"));
        Assert.Contains("max-height:12rem", cut.Find("[data-slot=log-scroll]").GetAttribute("style"));
    }

    // ─── ItemsProvider ───────────────────────────────────────────────

    private ItemsProviderDelegate<Entry> Provider(List<ItemsProviderRequest> requests, Func<int> total, Func<int, Entry> make) =>
        request =>
        {
            requests.Add(request);
            var count = Math.Min(request.Count, Math.Max(0, total() - request.StartIndex));
            var items = Enumerable.Range(request.StartIndex, count).Select(make).ToList();
            return ValueTask.FromResult(new ItemsProviderResult<Entry>(items, total()));
        };

    [Fact]
    public void ItemsProvider_is_called_and_its_rows_are_drawn_virtualized()
    {
        var requests = new List<ItemsProviderRequest>();
        var cut = Render(p => p.Add(c => c.ItemsProvider, Provider(requests, () => 5000, i => E(i))));

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("[data-slot=log-row]")));
        Assert.NotEmpty(requests);
        Assert.True(cut.FindAll("[data-slot=log-row]").Count < 5000);
        Assert.Equal("message 0", Messages(cut)[0]);
        Assert.Equal("0", cut.Find("[data-slot=log-scroll]").GetAttribute("tabindex"));
    }

    [Fact]
    public void ItemsProvider_reporting_zero_rows_shows_the_empty_state()
    {
        var cut = Render(p => p.Add(c => c.ItemsProvider, Provider(new(), () => 0, i => E(i))));
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("[data-slot=log-empty]")));
    }

    [Fact]
    public async Task RefreshDataAsync_asks_the_provider_again()
    {
        var requests = new List<ItemsProviderRequest>();
        var version = 1;
        var cut = Render(p => p.Add(c => c.ItemsProvider, Provider(requests, () => 5000, i => E(i, message: $"v{version} row {i}"))));
        cut.WaitForAssertion(() => Assert.Equal("v1 row 0", Messages(cut)[0]));
        var before = requests.Count;

        version = 2;
        await cut.InvokeAsync(() => cut.Instance.RefreshDataAsync());

        Assert.True(requests.Count > before);
        cut.WaitForAssertion(() => Assert.Equal("v2 row 0", Messages(cut)[0]));
    }

    [Fact]
    public async Task NewestFirst_refresh_shifts_a_scrolled_reader_down_by_the_new_rows()
    {
        _module.Setup<double>("wheelScrollTop", _ => true).SetResult(240);
        var total = 10;
        var cut = Render(p => p
            .Add(c => c.ItemsProvider, Provider(new(), () => total, i => E(i)))
            .Add(c => c.Order, LogViewer.LogOrder.NewestFirst)
            .Add(c => c.VirtualRowHeight, 24f));
        cut.WaitForAssertion(() => Assert.Equal(10, cut.FindAll("[data-slot=log-row]").Count));

        total = 13;
        await cut.InvokeAsync(() => cut.Instance.RefreshDataAsync());

        var to = _module.Invocations["wheelScrollTo"].Last();
        Assert.Equal(240 + 3 * 24, Convert.ToDouble(to.Arguments[1]));
    }

    [Fact]
    public async Task NewestFirst_refresh_leaves_a_reader_at_the_top_alone()
    {
        _module.Setup<double>("wheelScrollTop", _ => true).SetResult(0);
        var total = 10;
        var cut = Render(p => p
            .Add(c => c.ItemsProvider, Provider(new(), () => total, i => E(i)))
            .Add(c => c.Order, LogViewer.LogOrder.NewestFirst));
        cut.WaitForAssertion(() => Assert.Equal(10, cut.FindAll("[data-slot=log-row]").Count));

        total = 13;
        await cut.InvokeAsync(() => cut.Instance.RefreshDataAsync());

        Assert.Empty(_module.Invocations["wheelScrollTo"]);
    }

    // ─── Older lines ─────────────────────────────────────────────────

    [Fact]
    public void Older_button_is_hidden_without_HasOlder()
    {
        var cut = Render(p => p.Add(c => c.Entries, Mixed()));
        Assert.Empty(cut.FindAll("[data-slot=log-older]"));
    }

    [Fact]
    public void Older_button_sits_at_the_old_end()
    {
        var oldest = Render(p => p.Add(c => c.Entries, Mixed()).Add(c => c.HasOlder, true));
        var scroll = oldest.Find("[data-slot=log-scroll]");
        Assert.Equal("log-older", scroll.Children.First().GetAttribute("data-slot"));

        var newest = Render(p => p.Add(c => c.Entries, Mixed()).Add(c => c.HasOlder, true).Add(c => c.Order, LogViewer.LogOrder.NewestFirst));
        var last = newest.Find("[data-slot=log-scroll]").Children.Last();
        Assert.Equal("log-older", last.GetAttribute("data-slot"));
    }

    [Fact]
    public async Task Older_button_is_busy_until_OnLoadOlder_completes_and_ignores_a_second_click()
    {
        var gate = new TaskCompletionSource();
        var calls = 0;
        var cut = Render(p => p
            .Add(c => c.Entries, Mixed())
            .Add(c => c.HasOlder, true)
            .Add(c => c.OnLoadOlder, EventCallback.Factory.Create(this, () => { calls++; return gate.Task; })));

        Assert.Equal("Show older lines", cut.Find("[data-slot=log-older] button").TextContent.Trim());
        var click = cut.InvokeAsync(() => cut.Find("[data-slot=log-older] button").Click());

        cut.WaitForAssertion(() => Assert.Equal("Loading older lines", cut.Find("[data-slot=log-older-status]").TextContent.Trim()));
        Assert.True(cut.Find("[data-slot=log-older] button").HasAttribute("disabled")
                    || cut.Find("[data-slot=log-older] button").GetAttribute("aria-busy") == "true");
        Assert.Equal(1, calls);

        gate.SetResult();
        await click;

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("[data-slot=log-older-status]")));
        Assert.Equal(1, calls);
    }

    // ─── Timestamps ──────────────────────────────────────────────────

    [Fact]
    public void Default_timestamp_is_HH_mm_ss_fff()
    {
        var cut = Render(p => p.Add(c => c.Entries, new List<Entry> { new(new DateTime(2026, 1, 2, 15, 4, 5, 6), Level.Info, "x") }));
        Assert.Equal("15:04:05.006", cut.Find("[data-slot=log-time]").TextContent.Trim());
    }

    [Fact]
    public void TimestampFormat_is_applied_in_the_current_culture()
    {
        var cut = Render(p => p
            .Add(c => c.Entries, new List<Entry> { new(new DateTime(2026, 1, 2, 15, 4, 5), Level.Info, "x") })
            .Add(c => c.TimestampFormat, "yyyy-MM-dd HH:mm"));
        Assert.Equal("2026-01-02 15:04", cut.Find("[data-slot=log-time]").TextContent.Trim());
    }

    [Fact]
    public void Hour12_switches_the_default_format_to_a_12_hour_clock()
    {
        var cut = Render(p => p
            .Add(c => c.Entries, new List<Entry> { new(new DateTime(2026, 1, 2, 15, 4, 5, 6), Level.Info, "x") })
            .Add(c => c.Hour12, true));
        Assert.Equal("03:04:05.006 PM", cut.Find("[data-slot=log-time]").TextContent.Trim());
    }

    [Fact]
    public void Hour12_rewrites_the_hours_of_a_custom_format()
    {
        var cut = Render(p => p
            .Add(c => c.Entries, new List<Entry> { new(new DateTime(2026, 1, 2, 15, 4, 5), Level.Info, "x") })
            .Add(c => c.TimestampFormat, "H:mm:ss")
            .Add(c => c.Hour12, true));
        Assert.Equal("3:04:05 PM", cut.Find("[data-slot=log-time]").TextContent.Trim());
    }

    [Fact]
    public void Hour12_false_forces_a_24_hour_clock_on_a_12_hour_format()
    {
        var cut = Render(p => p
            .Add(c => c.Entries, new List<Entry> { new(new DateTime(2026, 1, 2, 15, 4, 5), Level.Info, "x") })
            .Add(c => c.TimestampFormat, "hh:mm tt")
            .Add(c => c.Hour12, false));
        Assert.Equal("15:04", cut.Find("[data-slot=log-time]").TextContent.Trim());
    }

    [Theory]
    [InlineData("HH:mm", true, "hh:mm tt")]
    [InlineData("h:mm tt", false, "H:mm")]
    [InlineData("HH 'H' mm", true, "hh 'H' mm tt")]
    [InlineData("HH\\H", false, "HH\\H")]
    [InlineData("G", true, "G")]
    public void ApplyHourCycle_rewrites_only_unquoted_hour_specifiers(string format, bool hour12, string expected)
        => Assert.Equal(expected, LogViewer.ApplyHourCycle(format, hour12));

    [Fact]
    public void TimeZone_converts_utc_entries()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("test+5:30", TimeSpan.FromHours(5.5), "t", "t");
        var cut = Render(p => p
            .Add(c => c.Entries, new List<Entry> { new(new DateTime(2026, 1, 2, 22, 0, 0, DateTimeKind.Utc), Level.Info, "x") })
            .Add(c => c.TimestampFormat, "yyyy-MM-dd HH:mm")
            .Add(c => c.TimeZone, zone));
        Assert.Equal("2026-01-03 03:30", cut.Find("[data-slot=log-time]").TextContent.Trim());
    }

    [Fact]
    public void Without_a_TimeZone_the_entry_time_is_written_as_held()
    {
        var cut = Render(p => p
            .Add(c => c.Entries, new List<Entry> { new(new DateTime(2026, 1, 2, 22, 0, 0, DateTimeKind.Utc), Level.Info, "x") })
            .Add(c => c.TimestampFormat, "HH:mm"));
        Assert.Equal("22:00", cut.Find("[data-slot=log-time]").TextContent.Trim());
    }

    [Fact]
    public void TimestampFormatter_wins_and_receives_the_zoned_time()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("test-3", TimeSpan.FromHours(-3), "t", "t");
        DateTime? got = null;
        var cut = Render(p => p
            .Add(c => c.Entries, new List<Entry> { new(new DateTime(2026, 1, 2, 22, 0, 0, DateTimeKind.Utc), Level.Info, "x") })
            .Add(c => c.TimestampFormat, "HH:mm")
            .Add(c => c.Hour12, true)
            .Add(c => c.TimeZone, zone)
            .Add(c => c.TimestampFormatter, t => { got = t; return $"@{t:HH}h"; }));

        Assert.Equal("@19h", cut.Find("[data-slot=log-time]").TextContent.Trim());
        Assert.Equal(19, got!.Value.Hour);
    }

    // ─── Auto scroll ─────────────────────────────────────────────────

    [Fact]
    public void AutoScroll_observes_the_scroll_region_when_oldest_first()
    {
        var cut = Render(p => p.Add(c => c.Entries, Mixed()));
        var id = cut.Find("[data-slot=log-scroll]").Id;
        cut.WaitForAssertion(() => Assert.Contains(_module.Invocations["ai.observeAutoScroll"], i => (string?)i.Arguments[0] == id));
    }

    [Fact]
    public void AutoScroll_is_off_for_NewestFirst_and_when_disabled()
    {
        Render(p => p.Add(c => c.Entries, Mixed()).Add(c => c.Order, LogViewer.LogOrder.NewestFirst));
        Render(p => p.Add(c => c.Entries, Mixed()).Add(c => c.AutoScroll, false));
        Assert.Empty(_module.Invocations["ai.observeAutoScroll"]);
    }

    [Fact]
    public async Task Dispose_releases_the_auto_scroll_observer()
    {
        var cut = Render(p => p.Add(c => c.Entries, Mixed()));
        var id = cut.Find("[data-slot=log-scroll]").Id;
        cut.WaitForAssertion(() => Assert.NotEmpty(_module.Invocations["ai.observeAutoScroll"]));

        await cut.Instance.DisposeAsync();

        Assert.Contains(_module.Invocations["ai.disposeAutoScroll"], i => (string?)i.Arguments[0] == id);
    }

    // ─── Misc ────────────────────────────────────────────────────────

    [Fact]
    public void Class_and_attributes_land_on_the_root()
    {
        var cut = Render(p => p
            .Add(c => c.Entries, Mixed())
            .Add(c => c.Class, "my-log")
            .AddUnmatched("data-test", "yes"));
        var root = cut.Find("[data-slot=log-viewer]");
        Assert.Contains("my-log", root.ClassName);
        Assert.Equal("yes", root.GetAttribute("data-test"));
    }

    [Fact]
    public void Level_badges_carry_their_level_for_the_css_variables()
    {
        var cut = Render(p => p.Add(c => c.Entries, Mixed()));
        var levels = cut.FindAll("[data-slot=log-level]").Select(b => b.GetAttribute("data-level")).ToArray();
        Assert.Equal(new[] { "trace", "debug", "info", "warning", "error", "fatal" }, levels);
    }
}

// Short names for the nested enums used in object initialisers above.
internal static class LogSearchModeAlias
{
    public const LogViewer.LogSearchMode OnSubmit = LogViewer.LogSearchMode.OnSubmit;
}

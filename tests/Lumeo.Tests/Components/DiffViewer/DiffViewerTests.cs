using Bunit;
using Xunit;
using Lumeo;
using Lumeo.Tests.Helpers;
using Kind = Lumeo.DiffViewer.DiffLineKind;
using Line = Lumeo.DiffViewer.DiffLine;

namespace Lumeo.Tests.Components.DiffViewerTests;

public class DiffAlgorithmTests
{
    private static string Render(IEnumerable<Line> lines) => string.Join("|", lines.Select(l =>
        (l.Kind == Kind.Added ? "+" : l.Kind == Kind.Removed ? "-" : " ") + l.Text));

    [Fact]
    public void Identical_texts_are_all_unchanged() =>
        Assert.Equal(" a| b| c", Render(DiffAlgorithm.DiffText("a\nb\nc", "a\nb\nc")));

    [Fact]
    public void All_added_when_old_is_empty() =>
        Assert.Equal("+a|+b", Render(DiffAlgorithm.DiffText("", "a\nb")));

    [Fact]
    public void All_removed_when_new_is_empty() =>
        Assert.Equal("-a|-b", Render(DiffAlgorithm.DiffText("a\nb", "")));

    [Fact]
    public void Null_texts_are_empty()
    {
        Assert.Empty(DiffAlgorithm.DiffText(null, null));
        Assert.Equal("+a", Render(DiffAlgorithm.DiffText(null, "a")));
        Assert.Equal("-a", Render(DiffAlgorithm.DiffText("a", null)));
    }

    [Fact]
    public void Both_empty_yield_nothing() => Assert.Empty(DiffAlgorithm.DiffText("", ""));

    [Fact]
    public void Interleaved_changes()
    {
        var result = Render(DiffAlgorithm.DiffText("a\nb\nc\nd\ne", "a\nB\nc\nd\nE\nf"));
        Assert.Equal(" a|-b|+B| c| d|-e|+E|+f", result);
    }

    [Fact]
    public void Removed_lines_come_before_added_in_a_block()
    {
        var result = DiffAlgorithm.DiffText("x\ny\nz", "q\nr\ns");
        Assert.Equal("-x|-y|-z|+q|+r|+s", Render(result));
    }

    [Fact]
    public void Insertion_in_the_middle()
        => Assert.Equal(" a|+b| c", Render(DiffAlgorithm.DiffText("a\nc", "a\nb\nc")));

    [Fact]
    public void Crlf_and_cr_are_normalised()
    {
        Assert.Equal(" a| b", Render(DiffAlgorithm.DiffText("a\r\nb", "a\nb")));
        Assert.Equal(" a| b", Render(DiffAlgorithm.DiffText("a\rb", "a\r\nb")));
    }

    [Fact]
    public void Trailing_newline_makes_no_phantom_line()
    {
        Assert.Equal(" a| b", Render(DiffAlgorithm.DiffText("a\nb\n", "a\nb")));
        Assert.Equal(" a| b", Render(DiffAlgorithm.DiffText("a\nb", "a\nb\n")));
        Assert.Equal(new[] { "a", "b" }, DiffAlgorithm.SplitLines("a\nb\n"));
    }

    [Fact]
    public void Interior_blank_lines_are_kept()
        => Assert.Equal(new[] { "a", "", "b" }, DiffAlgorithm.SplitLines("a\n\nb"));

    [Fact]
    public void Over_budget_falls_back_to_remove_then_add()
    {
        var a = string.Join("\n", Enumerable.Range(0, 50).Select(i => "a" + i));
        var b = string.Join("\n", Enumerable.Range(0, 50).Select(i => "b" + i));
        var lines = DiffAlgorithm.Diff(DiffAlgorithm.SplitLines(a), DiffAlgorithm.SplitLines(b), maxEditDistance: 10);
        Assert.Equal(100, lines.Count);
        Assert.All(lines.Take(50), l => Assert.Equal(Kind.Removed, l.Kind));
        Assert.All(lines.Skip(50), l => Assert.Equal(Kind.Added, l.Kind));
    }

    [Fact]
    public void Large_unrelated_inputs_finish()
    {
        var a = string.Join("\n", Enumerable.Range(0, 5000).Select(i => "a" + i));
        var b = string.Join("\n", Enumerable.Range(0, 5000).Select(i => "b" + i));
        Assert.Equal(10000, DiffAlgorithm.DiffText(a, b).Count);
    }

    [Fact]
    public void Diff_reconstructs_both_sides()
    {
        var rnd = new Random(7);
        for (var t = 0; t < 40; t++)
        {
            var a = Enumerable.Range(0, rnd.Next(0, 30)).Select(_ => "l" + rnd.Next(6)).ToArray();
            var b = Enumerable.Range(0, rnd.Next(0, 30)).Select(_ => "l" + rnd.Next(6)).ToArray();
            var diff = DiffAlgorithm.Diff(a, b);
            Assert.Equal(a, diff.Where(l => l.Kind != Kind.Added).Select(l => l.Text));
            Assert.Equal(b, diff.Where(l => l.Kind != Kind.Removed).Select(l => l.Text));
        }
    }
}

public class DiffViewerTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();
    public DiffViewerTests() => _ctx.AddLumeoServices();
    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private IRenderedComponent<Lumeo.DiffViewer> Cut(Action<ComponentParameterCollectionBuilder<Lumeo.DiffViewer>> p) => _ctx.Render<Lumeo.DiffViewer>(p);

    private static List<string[]> Numbers(IRenderedComponent<Lumeo.DiffViewer> cut) =>
        cut.FindAll("[data-slot=diff-line]")
            .Select(r => r.QuerySelectorAll("[data-slot=diff-line-number]").Select(n => n.TextContent).ToArray()).ToList();

    [Fact]
    public void Renders_a_row_per_diff_line_with_kinds()
    {
        var cut = Cut(p => p.Add(x => x.OldText, "a\nb").Add(x => x.NewText, "a\nc"));
        var rows = cut.FindAll("[data-slot=diff-line]");
        Assert.Equal(new[] { "unchanged", "removed", "added" }, rows.Select(r => r.GetAttribute("data-kind")));
    }

    [Fact]
    public void Changed_lines_carry_sr_only_labels_unchanged_do_not()
    {
        var cut = Cut(p => p.Add(x => x.OldText, "a\nb").Add(x => x.NewText, "a\nc"));
        var rows = cut.FindAll("[data-slot=diff-line]");
        Assert.Empty(rows[0].QuerySelectorAll(".sr-only"));
        Assert.Contains("Removed", rows[1].QuerySelector(".sr-only")!.TextContent);
        Assert.Contains("Added", rows[2].QuerySelector(".sr-only")!.TextContent);
    }

    [Fact]
    public void Custom_labels_are_used()
    {
        var cut = Cut(p => p.Add(x => x.OldText, "a").Add(x => x.NewText, "b")
            .Add(x => x.AddedLabel, "Neu").Add(x => x.RemovedLabel, "Entfernt"));
        var labels = cut.FindAll(".sr-only").Select(e => e.TextContent).ToList();
        Assert.Contains(labels, l => l.Contains("Entfernt"));
        Assert.Contains(labels, l => l.Contains("Neu"));
    }

    [Fact]
    public void Markers_are_shown_by_default_and_aria_hidden()
    {
        var cut = Cut(p => p.Add(x => x.OldText, "a").Add(x => x.NewText, "b"));
        var markers = cut.FindAll("[data-slot=diff-marker]");
        Assert.Equal(new[] { "-", "+" }, markers.Select(m => m.TextContent));
        Assert.All(markers, m => Assert.Equal("true", m.GetAttribute("aria-hidden")));
    }

    [Fact]
    public void Markers_can_be_hidden()
    {
        var cut = Cut(p => p.Add(x => x.OldText, "a").Add(x => x.NewText, "b").Add(x => x.ShowMarkers, false));
        Assert.Empty(cut.FindAll("[data-slot=diff-marker]"));
    }

    [Fact]
    public void Line_numbers_are_hidden_by_default()
    {
        var cut = Cut(p => p.Add(x => x.OldText, "a").Add(x => x.NewText, "b"));
        Assert.Empty(cut.FindAll("[data-slot=diff-line-number]"));
    }

    [Fact]
    public void Line_numbers_follow_each_side_and_blank_the_other()
    {
        var cut = Cut(p => p.Add(x => x.OldText, "a\nb\nc").Add(x => x.NewText, "a\nB\nc").Add(x => x.ShowLineNumbers, true));
        var nums = Numbers(cut);
        Assert.Equal(new[] { "1", "1" }, nums[0]);
        Assert.Equal(new[] { "2", "" }, nums[1]);
        Assert.Equal(new[] { "", "2" }, nums[2]);
        Assert.Equal(new[] { "3", "3" }, nums[3]);
    }

    [Fact]
    public void Start_line_offsets_are_applied()
    {
        var cut = Cut(p => p.Add(x => x.OldText, "a\nb").Add(x => x.NewText, "a\nc")
            .Add(x => x.ShowLineNumbers, true).Add(x => x.OldStartLine, 10).Add(x => x.NewStartLine, 40));
        var nums = Numbers(cut);
        Assert.Equal(new[] { "10", "40" }, nums[0]);
        Assert.Equal(new[] { "11", "" }, nums[1]);
        Assert.Equal(new[] { "", "41" }, nums[2]);
    }

    [Fact]
    public void Lines_take_precedence_over_texts()
    {
        var lines = new[] { new Line(Kind.Added, "only"), new Line(Kind.Unchanged, "same") };
        var cut = Cut(p => p.Add(x => x.OldText, "xx1").Add(x => x.NewText, "yy2").Add(x => x.Lines, lines));
        var rows = cut.FindAll("[data-slot=diff-line]");
        Assert.Equal(2, rows.Count);
        Assert.Contains("only", rows[0].TextContent);
        Assert.DoesNotContain("xx1", cut.Markup);
        Assert.DoesNotContain("yy2", cut.Markup);
    }

    [Fact]
    public void Texts_update_when_parameters_change()
    {
        var cut = Cut(p => p.Add(x => x.OldText, "a").Add(x => x.NewText, "a"));
        Assert.Single(cut.FindAll("[data-slot=diff-line]"));
        cut.Render(p => p.Add(x => x.OldText, "a").Add(x => x.NewText, "a\nb"));
        Assert.Equal(2, cut.FindAll("[data-slot=diff-line]").Count);
    }

    [Fact]
    public void Empty_inputs_render_no_rows()
    {
        var cut = Cut(p => { });
        Assert.Empty(cut.FindAll("[data-slot=diff-line]"));
    }

    [Fact]
    public void MaxHeight_sets_style_and_makes_region_focusable_with_a_name()
    {
        var cut = Cut(p => p.Add(x => x.OldText, "a").Add(x => x.NewText, "b").Add(x => x.MaxHeight, "12rem"));
        var root = cut.Find("[data-slot=diff-viewer]");
        Assert.Contains("max-height:12rem", root.GetAttribute("style"));
        Assert.Equal("0", root.GetAttribute("tabindex"));
        Assert.Equal("region", root.GetAttribute("role"));
        Assert.Equal("Diff", root.GetAttribute("aria-label"));
    }

    [Fact]
    public void Wrap_without_max_height_is_not_a_tab_stop_and_wraps_text()
    {
        var cut = Cut(p => p.Add(x => x.OldText, "a").Add(x => x.NewText, "b").Add(x => x.Wrap, true));
        Assert.Null(cut.Find("[data-slot=diff-viewer]").GetAttribute("tabindex"));
        Assert.Contains("whitespace-pre-wrap", cut.Find("[data-slot=diff-text]").ClassName);
    }

    [Fact]
    public void Nowrap_keeps_lines_on_one_row()
    {
        var cut = Cut(p => p.Add(x => x.OldText, "a").Add(x => x.NewText, "b"));
        var cls = cut.Find("[data-slot=diff-text]").ClassName!;
        Assert.Contains("whitespace-pre", cls);
        Assert.DoesNotContain("whitespace-pre-wrap", cls);
    }

    [Fact]
    public void Class_and_additional_attributes_reach_the_root_and_style_merges()
    {
        var cut = Cut(p => p.Add(x => x.OldText, "a").Add(x => x.NewText, "b").Add(x => x.Class, "my-x").Add(x => x.MaxHeight, "5rem")
            .AddUnmatched("data-foo", "bar").AddUnmatched("style", "width:50%"));
        var root = cut.Find("[data-slot=diff-viewer]");
        Assert.Contains("my-x", root.ClassName);
        Assert.Equal("bar", root.GetAttribute("data-foo"));
        Assert.Contains("max-height:5rem", root.GetAttribute("style"));
        Assert.Contains("width:50%", root.GetAttribute("style"));
    }

    [Fact]
    public void Row_colours_come_from_css_variables_not_utility_colours()
    {
        var cut = Cut(p => p.Add(x => x.OldText, "a").Add(x => x.NewText, "b"));
        Assert.DoesNotContain("bg-success", cut.Markup);
        Assert.DoesNotContain("bg-destructive", cut.Markup);
        var css = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Lumeo", "wwwroot", "css", "lumeo.css"));
        foreach (var v in new[] { "added-bg", "added-fg", "added-marker", "removed-bg", "removed-fg", "removed-marker" })
            Assert.Contains($"var(--lumeo-diff-{v},", css);
        Assert.Contains("color-mix(in oklab, var(--color-success) 10%, transparent)", css);
        Assert.Contains("color-mix(in oklab, var(--color-destructive) 10%, transparent)", css);
    }
}

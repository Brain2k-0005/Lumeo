using Bunit;
using Xunit;
using Lumeo;
using Lumeo.Tests.Helpers;

namespace Lumeo.Tests.Components.Progress;

public class ProgressSegmentsTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();
    public ProgressSegmentsTests() { _ctx.AddLumeoServices(); }
    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private IRenderedComponent<Lumeo.Progress> Render(IReadOnlyList<Lumeo.Progress.ProgressSegment>? segs,
        Action<ComponentParameterCollectionBuilder<Lumeo.Progress>>? more = null) =>
        _ctx.Render<Lumeo.Progress>(p => { p.Add(b => b.Segments, segs); more?.Invoke(p); });

    private static readonly Lumeo.Progress.ProgressSegment[] Three =
    {
        new(25, "Prompt"), new(40, "Files"), new(15, "Reply"),
    };

    [Fact]
    public void Segments_RenderOneElementPerSegmentWithWidths()
    {
        var cut = Render(Three);
        var parts = cut.FindAll("[data-slot='progress-segment']");
        Assert.Equal(3, parts.Count);
        Assert.Contains("width: 25%", parts[0].GetAttribute("style"));
        Assert.Contains("width: 40%", parts[1].GetAttribute("style"));
        Assert.Contains("width: 15%", parts[2].GetAttribute("style"));
    }

    [Fact]
    public void Segments_DefaultColourComesFromPositionVariable()
    {
        var cut = Render(Three);
        var parts = cut.FindAll("[data-slot='progress-segment']");
        Assert.Contains("var(--lumeo-progress-segment-1)", parts[0].GetAttribute("style"));
        Assert.Contains("var(--lumeo-progress-segment-3)", parts[2].GetAttribute("style"));
    }

    [Fact]
    public void Segments_VariantRoleOverridesPositionColour()
    {
        var cut = Render(new[] { new Lumeo.Progress.ProgressSegment(30, null, Lumeo.Progress.ProgressVariant.Destructive) });
        Assert.Contains("var(--color-destructive)", cut.Find("[data-slot='progress-segment']").GetAttribute("style"));
    }

    [Fact]
    public void Segments_AriaValueNowIsSumAndValueTextListsLabels()
    {
        var bar = Render(Three).Find("[role='progressbar']");
        Assert.Equal("80", bar.GetAttribute("aria-valuenow"));
        Assert.Equal("Prompt: 25, Files: 40, Reply: 15", bar.GetAttribute("aria-valuetext"));
    }

    [Fact]
    public void Segments_OverflowIsTrimmedAtMax()
    {
        var cut = Render(new[] { new Lumeo.Progress.ProgressSegment(70), new Lumeo.Progress.ProgressSegment(70), new Lumeo.Progress.ProgressSegment(10) });
        var parts = cut.FindAll("[data-slot='progress-segment']");
        Assert.Equal(2, parts.Count);
        Assert.Contains("width: 30%", parts[1].GetAttribute("style"));
        Assert.Equal("100", cut.Find("[role='progressbar']").GetAttribute("aria-valuenow"));
    }

    [Fact]
    public void Segments_NegativeAndZeroSegmentsRenderNothing()
    {
        var cut = Render(new[] { new Lumeo.Progress.ProgressSegment(-5), new Lumeo.Progress.ProgressSegment(0) });
        Assert.Empty(cut.FindAll("[data-slot='progress-segment']"));
        Assert.Equal("0", cut.Find("[role='progressbar']").GetAttribute("aria-valuenow"));
    }

    [Fact]
    public void Segments_RespectCustomMax()
    {
        var cut = Render(new[] { new Lumeo.Progress.ProgressSegment(50) }, p => p.Add(b => b.Max, 200));
        Assert.Contains("width: 25%", cut.Find("[data-slot='progress-segment']").GetAttribute("style"));
    }

    [Fact]
    public void Segments_ReplaceValueAndDriveTheLabel()
    {
        var cut = Render(Three, p => p.Add(b => b.Value, 5).Add(b => b.ShowLabel, true));
        Assert.Contains("80%", cut.Markup);
    }

    [Fact]
    public void NoSegments_KeepsPlainIndicatorAndNoValueText()
    {
        var cut = Render(null, p => p.Add(b => b.Value, 40));
        Assert.Empty(cut.FindAll("[data-slot='progress-segment']"));
        Assert.Null(cut.Find("[role='progressbar']").GetAttribute("aria-valuetext"));
        Assert.Contains("width: 40%", cut.Markup);
    }

    [Fact]
    public void Segments_AreIgnoredWhenIndeterminateOrCircular()
    {
        Assert.Empty(Render(Three, p => p.Add(b => b.IsIndeterminate, true)).FindAll("[data-slot='progress-segment']"));
        Assert.Empty(Render(Three, p => p.Add(b => b.Shape, Lumeo.Progress.ProgressShape.Circular)).FindAll("[data-slot='progress-segment']"));
    }

    [Fact]
    public void Segments_ClassIsApplied()
    {
        var cut = Render(new[] { new Lumeo.Progress.ProgressSegment(10, null, null, "my-seg") });
        Assert.Contains("my-seg", cut.Find("[data-slot='progress-segment']").ClassName);
    }
}

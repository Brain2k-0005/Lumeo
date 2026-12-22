using Bunit;
using Lumeo.Tests.Helpers;
using Microsoft.AspNetCore.Components;
using Xunit;

namespace Lumeo.Tests.Components.Envelope;

public class EnvelopePartsTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();

    public EnvelopePartsTests() => _ctx.AddLumeoServices();

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    // ── Barcode ───────────────────────────────────────────────────────────────

    [Fact]
    public void Barcode_Pattern_Is_Deterministic_For_The_Same_Code()
    {
        Assert.Equal(EnvelopeBarcode.Pattern("TX-4471-0092"), EnvelopeBarcode.Pattern("TX-4471-0092"));
    }

    [Fact]
    public void Barcode_Pattern_Differs_Between_Codes()
    {
        Assert.NotEqual(EnvelopeBarcode.Pattern("TX-4471-0092"), EnvelopeBarcode.Pattern("TX-4471-0093"));
    }

    [Fact]
    public void Barcode_Without_A_Code_Draws_A_Neutral_Pattern_And_No_Text()
    {
        var cut = _ctx.Render<EnvelopeBarcode>();

        Assert.NotEmpty(cut.FindAll("rect"));
        Assert.Empty(cut.FindAll(".lumeo-envelope-barcode-code"));
        Assert.Equal(EnvelopeBarcode.Pattern(null), EnvelopeBarcode.Pattern("  "));
    }

    [Fact]
    public void Barcode_Renders_Identical_Markup_Twice_And_Prints_The_Code_In_Current_Colour()
    {
        var first = _ctx.Render<EnvelopeBarcode>(p => p.Add(x => x.Code, "0042-7781"));
        var second = _ctx.Render<EnvelopeBarcode>(p => p.Add(x => x.Code, "0042-7781"));

        Assert.Equal(first.Find("svg").InnerHtml, second.Find("svg").InnerHtml);
        Assert.All(first.FindAll("rect"), r => Assert.Equal("currentColor", r.GetAttribute("fill")));
        Assert.Equal("0042-7781", first.Find(".lumeo-envelope-barcode-code").TextContent);
    }

    [Fact]
    public void Barcode_ShowCode_False_Hides_The_Text()
    {
        var cut = _ctx.Render<EnvelopeBarcode>(p =>
        {
            p.Add(x => x.Code, "0042");
            p.Add(x => x.ShowCode, false);
        });
        Assert.Empty(cut.FindAll(".lumeo-envelope-barcode-code"));
    }

    [Fact]
    public void Barcode_Bars_Never_Overlap_And_Stay_Inside_The_View_Box()
    {
        var cut = _ctx.Render<EnvelopeBarcode>(p => p.Add(x => x.Code, "ABC-123"));
        var width = int.Parse(cut.Find("svg").GetAttribute("viewBox")!.Split(' ')[2]);
        var end = -1;
        foreach (var r in cut.FindAll("rect"))
        {
            var x = int.Parse(r.GetAttribute("x")!);
            var w = int.Parse(r.GetAttribute("width")!);
            Assert.True(x >= end, "bars must not overlap");
            Assert.True(x + w <= width);
            end = x + w;
        }
    }

    [Fact]
    public void Barcode_Only_Shapes_The_First_Characters_Of_A_Very_Long_Code()
    {
        var longCode = new string('7', 500);
        var capped = EnvelopeBarcode.Pattern(longCode);
        Assert.Equal(EnvelopeBarcode.Pattern(new string('7', EnvelopeBarcode.MaxBarCodeLength)), capped);
    }

    // ── Parts that render nothing when empty ──────────────────────────────────

    [Fact]
    public void Badge_Emblem_Label_Stamp_And_Title_Render_Nothing_Without_Content()
    {
        Assert.Empty(_ctx.Render<EnvelopeBadge>().Markup.Trim());
        Assert.Empty(_ctx.Render<EnvelopeEmblem>().Markup.Trim());
        Assert.Empty(_ctx.Render<EnvelopeLabel>().Markup.Trim());
        Assert.Empty(_ctx.Render<EnvelopeStamp>().Markup.Trim());
        Assert.Empty(_ctx.Render<EnvelopeTitle>().Markup.Trim());
    }

    [Fact]
    public void Badge_Renders_Its_Content()
    {
        var cut = _ctx.Render<EnvelopeBadge>(p => p.AddChildContent("New"));
        Assert.Equal("New", cut.Find("[data-slot=envelope-badge]").TextContent);
    }

    [Fact]
    public void Title_Renders_Title_And_Subtitle_Independently()
    {
        var both = _ctx.Render<EnvelopeTitle>(p => p.AddChildContent("Main").Add(x => x.Subtitle, "Sub"));
        Assert.Equal("Main", both.Find(".lumeo-envelope-title-main").TextContent);
        Assert.Equal("Sub", both.Find(".lumeo-envelope-title-sub").TextContent);

        var subOnly = _ctx.Render<EnvelopeTitle>(p => p.Add(x => x.Subtitle, "Sub"));
        Assert.Empty(subOnly.FindAll(".lumeo-envelope-title-main"));
        Assert.Single(subOnly.FindAll(".lumeo-envelope-title-sub"));
    }

    [Fact]
    public void Stamp_Renders_The_Word_And_The_Note()
    {
        var cut = _ctx.Render<EnvelopeStamp>(p => p.AddChildContent("Cleared").Add(x => x.Note, "per request"));
        Assert.Equal("Cleared", cut.Find(".lumeo-envelope-stamp-text").TextContent);
        Assert.Equal("per request", cut.Find(".lumeo-envelope-stamp-note").TextContent);
    }

    [Fact]
    public void Stat_Needs_A_Value_And_Shows_The_Label_Above_It()
    {
        Assert.Empty(_ctx.Render<EnvelopeStat>(p => p.Add(x => x.Label, "Seat")).Markup.Trim());

        var cut = _ctx.Render<EnvelopeStat>(p => p.Add(x => x.Label, "Seat").Add(x => x.Value, "12A"));
        Assert.Equal("Seat", cut.Find(".lumeo-envelope-stat-label").TextContent);
        Assert.Equal("12A", cut.Find(".lumeo-envelope-stat-value").TextContent);
    }

    [Fact]
    public void StatList_Skips_Empty_Rows_And_Renders_Nothing_When_All_Are_Empty()
    {
        var cut = _ctx.Render<EnvelopeStatList>(p => p.Add(x => x.Items, new[]
        {
            new EnvelopeStatList.EnvelopeStatItem("Gate", "B7"),
            new EnvelopeStatList.EnvelopeStatItem("Seat", null),
            new EnvelopeStatList.EnvelopeStatItem("Zone", "  "),
        }));
        Assert.Single(cut.FindAll("[data-slot=envelope-stat]"));

        var empty = _ctx.Render<EnvelopeStatList>(p => p.Add(x => x.Items, new[] { new EnvelopeStatList.EnvelopeStatItem("A", null) }));
        Assert.Empty(empty.Markup.Trim());
        Assert.Empty(_ctx.Render<EnvelopeStatList>().Markup.Trim());
    }

    [Fact]
    public void Band_Renders_Icon_Text_And_Aside_In_Order()
    {
        var cut = _ctx.Render<EnvelopeBand>(p => p
            .AddChildContent("Ticket")
            .Add(x => x.Icon, (RenderFragment)(b => b.AddMarkupContent(0, "<svg></svg>")))
            .Add(x => x.Aside, (RenderFragment)(b => b.AddContent(0, "No. 7"))));

        var kids = cut.Find("[data-slot=envelope-band]").Children.Select(c => c.ClassList.First()).ToArray();
        Assert.Equal(new[] { "lumeo-envelope-band-icon", "lumeo-envelope-band-text", "lumeo-envelope-band-aside" }, kids);
    }

    [Fact]
    public void Sleeve_Adds_A_Tab_Only_When_Asked()
    {
        Assert.Empty(_ctx.Render<EnvelopeSleeve>().FindAll(".lumeo-envelope-tab"));
        Assert.Single(_ctx.Render<EnvelopeSleeve>(p => p.Add(x => x.Tab, true)).FindAll(".lumeo-envelope-tab"));
    }

    [Fact]
    public void Faces_Carry_Their_Tone()
    {
        var cut = _ctx.Render<EnvelopeFront>(p => p.Add(x => x.Tone, Lumeo.Envelope.EnvelopeFaceTone.Dark));
        Assert.Equal("dark", cut.Find("[data-slot=envelope-front]").GetAttribute("data-tone"));
        Assert.Equal("paper", _ctx.Render<EnvelopeBack>().Find("[data-slot=envelope-back]").GetAttribute("data-tone"));
    }

    // ── Ready-made designs: no sample copy, empty fields do not render ───────

    [Fact]
    public void Designs_With_No_Fields_Render_No_Text_On_The_Card()
    {
        foreach (var markup in new[]
        {
            _ctx.Render<VoucherEnvelope>().Find("[data-slot=envelope-card]").TextContent,
            _ctx.Render<FolderEnvelope>().Find("[data-slot=envelope-card]").TextContent,
            _ctx.Render<TrainTicketEnvelope>().Find("[data-slot=envelope-card]").TextContent,
            _ctx.Render<BoardingPassEnvelope>().Find("[data-slot=envelope-card]").TextContent,
        })
        {
            Assert.Equal("", markup.Trim());
        }
    }

    [Fact]
    public void Designs_With_No_Fields_Render_No_Bands_Stamps_Titles_Or_Barcodes()
    {
        var cuts = new IRenderedComponent<EnvelopeDesign>[]
        {
            _ctx.Render<VoucherEnvelope>(), _ctx.Render<FolderEnvelope>(), _ctx.Render<SmartCardEnvelope>(),
            _ctx.Render<TrainTicketEnvelope>(), _ctx.Render<BoardingPassEnvelope>(),
        };
        foreach (var cut in cuts)
        {
            Assert.Empty(cut.FindAll("[data-slot=envelope-band]"));
            Assert.Empty(cut.FindAll("[data-slot=envelope-stamp]"));
            Assert.Empty(cut.FindAll("[data-slot=envelope-stat]"));
            Assert.Empty(cut.FindAll(".lumeo-envelope-barcode-code"));
            Assert.Empty(cut.FindAll("[data-slot=envelope-title]"));
        }
    }

    [Fact]
    public void Smart_Card_With_No_Fields_Shows_No_Field_Labels()
    {
        var cut = _ctx.Render<SmartCardEnvelope>();
        Assert.Equal("", cut.Find("[data-slot=envelope-card]").TextContent.Trim());
    }

    [Fact]
    public void Voucher_Renders_Only_The_Fields_It_Is_Given()
    {
        var cut = _ctx.Render<VoucherEnvelope>(p => p
            .Add(x => x.FrontBadge, "Gift")
            .Add(x => x.FrontTitle, "Spring offer")
            .Add(x => x.BarcodeText, "GFT-0001")
            .Add(x => x.SleeveTitle, "Pack")
            .Add(x => x.SleeveSubtitle, "for you"));

        Assert.Equal("Gift", cut.Find("[data-slot=envelope-band] .lumeo-envelope-band-text").TextContent);
        Assert.Equal("Spring offer", cut.Find("[data-slot=envelope-front] .lumeo-envelope-title-main").TextContent);
        Assert.Equal("GFT-0001", cut.Find("[data-slot=envelope-front] .lumeo-envelope-barcode-code").TextContent);
        Assert.Empty(cut.FindAll("[data-slot=envelope-stamp]"));
        Assert.Equal("Pack", cut.Find(".lumeo-envelope-box > .lumeo-envelope-title .lumeo-envelope-title-main").TextContent);
        Assert.Equal("for you", cut.Find(".lumeo-envelope-box > .lumeo-envelope-title .lumeo-envelope-title-sub").TextContent);
    }

    [Fact]
    public void Folder_Uses_The_Tabbed_Sleeve_And_Its_Fields()
    {
        var cut = _ctx.Render<FolderEnvelope>(p => p
            .Add(x => x.Tagline, "Quarterly file")
            .Add(x => x.StampBadge, "Filed")
            .Add(x => x.DossierNumber, "No. 12"));

        Assert.Single(cut.FindAll(".lumeo-envelope-tab"));
        Assert.Equal("Quarterly file", cut.Find("[data-slot=envelope-front] .lumeo-envelope-title-main").TextContent);
        Assert.Equal("Filed", cut.Find("[data-slot=envelope-stamp]").TextContent);
        Assert.Equal("No. 12", cut.Find("[data-slot=envelope-back] [data-slot=envelope-band]").TextContent.Trim());
    }

    [Fact]
    public void Smart_Card_Back_Lists_Localised_Labels_For_The_Values_That_Exist()
    {
        var cut = _ctx.Render<SmartCardEnvelope>(p => p.Add(x => x.AccessId, "A-17").Add(x => x.ExpiryDate, "2031"));
        var labels = cut.FindAll("[data-slot=envelope-back] .lumeo-envelope-stat-label").Select(l => l.TextContent).ToArray();
        Assert.Equal(new[] { "ID", "Expires" }, labels);
    }

    [Fact]
    public void Train_Ticket_Shows_A_Stat_Only_For_Each_Given_Value()
    {
        var cut = _ctx.Render<TrainTicketEnvelope>(p => p.Add(x => x.SeatNumber, "14C").Add(x => x.PassengerName, "A. Rivers"));
        var labels = cut.FindAll("[data-slot=envelope-front] .lumeo-envelope-stat-label").Select(l => l.TextContent).ToArray();
        Assert.Equal(new[] { "Passenger", "Seat" }, labels);
    }

    [Fact]
    public void Boarding_Pass_Prefers_Origin_And_Destination_Over_The_Route_Text()
    {
        var pair = _ctx.Render<BoardingPassEnvelope>(p => p
            .Add(x => x.Origin, "AAA").Add(x => x.Destination, "BBB").Add(x => x.FlightRoute, "ignored"));
        Assert.Contains("AAA", pair.Find(".lumeo-envelope-route-pair").TextContent);
        Assert.DoesNotContain("ignored", pair.Markup);

        var text = _ctx.Render<BoardingPassEnvelope>(p => p.Add(x => x.FlightRoute, "AAA to BBB"));
        Assert.Equal("AAA to BBB", text.Find(".lumeo-envelope-route").TextContent);
        Assert.Empty(text.FindAll(".lumeo-envelope-route-pair"));
    }

    [Fact]
    public void Metrics_Appear_On_The_Back_And_Empty_Metrics_Do_Not()
    {
        var cut = _ctx.Render<VoucherEnvelope>(p => p.Add(x => x.Metrics, new[]
        {
            new EnvelopeStatList.EnvelopeStatItem("Valid", "30 days"),
        }));
        Assert.Equal("30 days", cut.Find("[data-slot=envelope-back] .lumeo-envelope-stat-value").TextContent);
        Assert.Empty(_ctx.Render<VoucherEnvelope>(p => p.Add(x => x.Metrics, Array.Empty<EnvelopeStatList.EnvelopeStatItem>())).FindAll("[data-slot=envelope-stat-list]"));
    }

    [Fact]
    public void CenterIcon_Replaces_The_Emblem_And_CardClass_Reaches_The_Card()
    {
        var cut = _ctx.Render<VoucherEnvelope>(p => p
            .Add(x => x.CenterIcon, (RenderFragment)(b => b.AddMarkupContent(0, "<svg data-test='icon'></svg>")))
            .Add(x => x.CardClass, "my-card"));

        Assert.Single(cut.FindAll("[data-slot=envelope-emblem] svg[data-test=icon]"));
        Assert.Contains("my-card", cut.Find("[data-slot=envelope-card]").GetAttribute("class"));
        Assert.Empty(_ctx.Render<VoucherEnvelope>().FindAll("[data-slot=envelope-emblem]"));
    }

    [Fact]
    public void Designs_Forward_The_Envelope_Parameters()
    {
        var changes = new List<bool>();
        var cut = _ctx.Render<TrainTicketEnvelope>(p => p
            .Add(x => x.InteractionMode, Lumeo.Envelope.EnvelopeInteractionMode.AutoFlip)
            .Add(x => x.Preset, Lumeo.Envelope.EnvelopePreset.Rose)
            .Add(x => x.CardVariant, Lumeo.Envelope.EnvelopeCardVariant.Ivory)
            .Add(x => x.Label, "Journey")
            .Add(x => x.Class, "mine")
            .Add(x => x.OnOpenChanged, EventCallback.Factory.Create<bool>(this, v => changes.Add(v))));

        var button = cut.Find("button");
        Assert.Equal("auto-flip", button.GetAttribute("data-mode"));
        Assert.Equal("ivory", button.GetAttribute("data-variant"));
        Assert.Contains("lumeo-envelope-rose", button.GetAttribute("class"));
        Assert.Contains("mine", button.GetAttribute("class"));
        Assert.StartsWith("Journey.", button.GetAttribute("aria-label"));

        button.Click();
        Assert.Equal("flipped", cut.Find("button").GetAttribute("data-stage"));
        Assert.Equal(new[] { true }, changes);
    }

    [Fact]
    public void Designs_Keep_Their_Own_State_When_Open_Is_Not_Bound()
    {
        var cut = _ctx.Render<FolderEnvelope>();
        cut.Find("button").Click();
        Assert.Equal("open", cut.Find("button").GetAttribute("data-stage"));
        cut.Render();
        Assert.Equal("open", cut.Find("button").GetAttribute("data-stage"));
    }

    [Fact]
    public void Designs_Support_Controlled_Open()
    {
        var open = false;
        var cut = _ctx.Render<FolderEnvelope>(p => p
            .Add(x => x.Open, open)
            .Add(x => x.OpenChanged, EventCallback.Factory.Create<bool>(this, v => open = v)));

        cut.Find("button").Click();
        Assert.True(open);
    }
}

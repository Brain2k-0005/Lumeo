using System.Globalization;
using System.Reflection;
using Bunit;
using Lumeo.Services;
using Lumeo.Tests.Helpers;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using Xunit;
using L = Lumeo;

namespace Lumeo.Tests.Components.ReceiptPrinterTests;

/// <summary>
/// The paper feed, the tear gesture and the print copy live in receipt-printer.js and are checked in a real browser;
/// here the .NET side is covered: the receipt lines and their culture-aware formatting, markup, the interop contract,
/// the receipt counter, callbacks, the tear button and disposal.
/// </summary>
public class ReceiptPrinterTests : IAsyncLifetime
{
    private const string BarePath = "./_content/Lumeo.Motion/js/receipt-printer.js";

    private static string ModulePath()
    {
        var asm = typeof(ComponentInteropService).Assembly;
        var v = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                ?? asm.GetName().Version?.ToString() ?? "";
        return $"{BarePath}?v={v}";
    }

    private readonly BunitContext _ctx = new();
    private readonly BunitJSModuleInterop _module;
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");

    public ReceiptPrinterTests()
    {
        _ctx.AddLumeoServices();
        _module = _ctx.JSInterop.SetupModule(ModulePath());
        _module.Mode = JSRuntimeMode.Loose;
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private static readonly List<L.ReceiptPrinter.ReceiptItem> Items = new()
    {
        new("Loaf", 5.50m, 2),
        new("Coffee", 3.80m),
    };

    private IRenderedComponent<L.ReceiptPrinter> Render(Action<ComponentParameterCollectionBuilder<L.ReceiptPrinter>>? p = null, List<L.ReceiptPrinter.ReceiptItem>? items = null, CultureInfo? culture = null)
        => _ctx.Render<L.ReceiptPrinter>(b =>
        {
            b.Add(c => c.Culture, culture ?? En);
            b.Add(c => c.Items, items ?? Items);
            b.Add(c => c.Title, "LEDGER");
            p?.Invoke(b);
        });

    private IDictionary<string, object?> InitOptions()
    {
        var inv = _module.Invocations.First(i => i.Identifier == "init");
        return Assert.IsAssignableFrom<IDictionary<string, object?>>(inv.Arguments[1]);
    }

    private static string[] Rows(IRenderedComponent<L.ReceiptPrinter> cut)
        => cut.FindAll(".lumeo-rp-row").Select(r => r.QuerySelector(".lumeo-rp-row-label")!.TextContent + "|" + r.QuerySelector(".lumeo-rp-row-value")!.TextContent).ToArray();

    // ---- an empty printer ------------------------------------------------------

    [Fact]
    public void Without_Any_Content_It_Renders_An_Empty_Printer_Without_Sample_Text_Or_Script()
    {
        var cut = _ctx.Render<L.ReceiptPrinter>();
        var root = cut.Find("[data-slot='receipt-printer']");
        Assert.Equal("true", root.GetAttribute("data-empty"));
        Assert.Empty(cut.FindAll(".lumeo-rp-sheet"));
        Assert.Empty(cut.FindAll(".lumeo-rp-tear-btn"));
        Assert.NotEmpty(cut.FindAll(".lumeo-rp-body"));
        Assert.DoesNotContain(_ctx.JSInterop.Invocations, i => i.Identifier == "import");
    }

    [Fact]
    public async Task Methods_Are_No_Ops_Without_Content()
    {
        var cut = _ctx.Render<L.ReceiptPrinter>();
        await cut.InvokeAsync(() => cut.Instance.PrintAsync());
        await cut.InvokeAsync(() => cut.Instance.TearAsync());
        await cut.InvokeAsync(() => cut.Instance.PrintDocumentAsync());
        Assert.Empty(_module.Invocations);
    }

    // ---- structured receipt ----------------------------------------------------

    [Fact]
    public void Items_Are_Printed_With_Quantity_Subtotal_Tax_And_Total()
    {
        var cut = Render(p => p.Add(c => c.Currency, "$").Add(c => c.TaxRate, 0.08m).Add(c => c.Order, 4821).Add(c => c.Timestamp, new DateTime(2026, 3, 14, 9, 5, 0)));
        Assert.Equal("LEDGER", cut.Find(".lumeo-rp-title").TextContent);
        var rows = Rows(cut);
        Assert.Contains("2 × Loaf|$11.00", rows);
        Assert.Contains("Coffee|$3.80", rows);
        Assert.Contains("Subtotal|$14.80", rows);
        Assert.Contains("Tax (8%)|$1.18", rows);                    // 14.80 * 0.08 = 1.184
        Assert.Contains("Total|$15.98", rows);
        Assert.Equal("Order #4821|" + new DateTime(2026, 3, 14, 9, 5, 0).ToString("g", En), rows[0]);
    }

    [Fact]
    public void No_Tax_Rate_Hides_The_Subtotal_And_Tax_Lines()
    {
        var cut = Render(p => p.Add(c => c.Currency, "$"));
        var rows = Rows(cut);
        Assert.DoesNotContain(rows, r => r.StartsWith("Subtotal") || r.StartsWith("Tax"));
        Assert.Contains("Total|$14.80", rows);
    }

    [Fact]
    public void Tax_Is_Rounded_Away_From_Zero_To_The_Currency_Digits()
    {
        var items = new List<L.ReceiptPrinter.ReceiptItem> { new("A", 10.05m) };
        var cut = Render(p => p.Add(c => c.Currency, "$").Add(c => c.TaxRate, 0.0825m), items);
        Assert.Contains("Tax (8.25%)|$0.83", Rows(cut));            // 0.829125
        Assert.Contains("Total|$10.88", Rows(cut));
        var half = new List<L.ReceiptPrinter.ReceiptItem> { new("B", 0.50m) };
        var cut2 = Render(p => p.Add(c => c.Currency, "$").Add(c => c.TaxRate, 0.01m), half);
        Assert.Contains("Tax (1%)|$0.01", Rows(cut2));              // 0.005 rounds up
    }

    [Fact]
    public void Quantity_Is_Clamped_And_A_Quantity_Of_One_Prints_No_Prefix()
    {
        var items = new List<L.ReceiptPrinter.ReceiptItem> { new("Zero", 1m, 0), new("Many", 1m, 5000) };
        var rows = Rows(Render(p => p.Add(c => c.Currency, "$"), items));
        Assert.Contains("Zero|$1.00", rows);
        Assert.Contains("999 × Many|$999.00", rows);
    }

    [Fact]
    public void Amounts_Follow_The_Culture_And_The_Currency_Symbol_Can_Be_Replaced()
    {
        var items = new List<L.ReceiptPrinter.ReceiptItem> { new("Big", 1234.5m) };
        foreach (var name in new[] { "en-US", "de-DE", "fr-FR", "ja-JP" })
        {
            var culture = CultureInfo.GetCultureInfo(name);
            var cut = Render(null, items, culture);
            Assert.Contains("Total|" + 1234.5m.ToString("C", culture), Rows(cut));
        }
        var euro = Render(p => p.Add(c => c.Currency, "€"), items);
        Assert.Contains("Total|€1,234.50", Rows(euro));
        var none = Render(null, items, CultureInfo.InvariantCulture);
        Assert.Contains("Total|1,234.50", Rows(none));              // the invariant culture's generic ¤ is dropped
    }

    [Fact]
    public void Order_And_Time_Are_Optional_And_A_Footer_And_Subtitle_Are_Printed_As_Written()
    {
        var plain = Render();
        Assert.DoesNotContain(plain.FindAll(".lumeo-rp-row"), r => r.TextContent.Contains("Order"));
        Assert.Empty(plain.FindAll("[data-slot='barcode']"));
        var cut = Render(p => p.Add(c => c.Subtitle, "12 Mill Lane").Add(c => c.Footer, "See you soon.").Add(c => c.Order, 7).Add(c => c.ShowTimestamp, false));
        Assert.Contains(cut.FindAll(".lumeo-rp-text"), t => t.TextContent == "12 Mill Lane" && t.GetAttribute("data-align") == "center");
        Assert.Contains(cut.FindAll(".lumeo-rp-text"), t => t.TextContent == "See you soon.");
        Assert.Contains(cut.FindAll(".lumeo-rp-text"), t => t.TextContent == "Order #7");
    }

    [Fact]
    public void The_Barcode_Is_Made_From_The_Order_Number_And_Can_Be_Switched_Off()
    {
        var cut = Render(p => p.Add(c => c.Order, 4821));
        Assert.Contains("4821", cut.Find("[data-slot='barcode']").GetAttribute("aria-label"));
        Assert.Empty(Render(p => p.Add(c => c.Order, 4821).Add(c => c.Barcode, false)).FindAll("[data-slot='barcode']"));
    }

    [Fact]
    public void At_Most_500_Items_Are_Printed()
    {
        var many = Enumerable.Range(0, 800).Select(i => new L.ReceiptPrinter.ReceiptItem("Item " + i, 1m)).ToList();
        var cut = Render(null, many);
        Assert.Equal(501, cut.FindAll(".lumeo-rp-row").Count);      // 500 items + the total
    }

    // ---- custom lines ----------------------------------------------------------

    [Fact]
    public void Custom_Lines_Replace_The_Item_Layout_And_Render_Every_Kind()
    {
        var lines = new List<L.ReceiptPrinter.ReceiptLine>
        {
            new L.ReceiptPrinter.ReceiptTitle("YEAR"),
            new L.ReceiptPrinter.ReceiptText("right", L.ReceiptPrinter.LineAlign.Right, true),
            new L.ReceiptPrinter.ReceiptRow("Visits", "212", true),
            new L.ReceiptPrinter.ReceiptDivider(L.ReceiptPrinter.DividerKind.Double),
            new L.ReceiptPrinter.ReceiptBarcode("ABC123"),
            new L.ReceiptPrinter.ReceiptQr("https://example.com", 500),
            new L.ReceiptPrinter.ReceiptSpace(999),
        };
        var cut = Render(p => p.Add(c => c.Lines, lines));
        Assert.Equal("YEAR", cut.Find(".lumeo-rp-title").TextContent);
        Assert.DoesNotContain(cut.FindAll(".lumeo-rp-line"), l => l.TextContent.Contains("LEDGER"));      // Title and Items are ignored
        var text = cut.Find(".lumeo-rp-text");
        Assert.Equal("right", text.GetAttribute("data-align"));
        Assert.Equal("true", text.GetAttribute("data-bold"));
        Assert.Equal(new[] { "Visits|212" }, Rows(cut));
        Assert.Equal("true", cut.Find(".lumeo-rp-row").GetAttribute("data-bold"));
        Assert.Equal("double", cut.Find(".lumeo-rp-divider").GetAttribute("data-kind"));
        Assert.Contains("ABC123", cut.Find("[data-slot='barcode']").GetAttribute("aria-label"));
        Assert.NotEmpty(cut.FindAll("[data-slot='qr-code']"));
        Assert.Contains("width: 200px", cut.Find("[data-slot='qr-code']").GetAttribute("style"));          // clamped
        Assert.Equal("height:200px", cut.Find(".lumeo-rp-space").GetAttribute("style"));
    }

    [Fact]
    public void Null_Lines_Are_Skipped_And_At_Most_1000_Are_Printed()
    {
        var lines = new List<L.ReceiptPrinter.ReceiptLine?> { null };
        for (var i = 0; i < 1500; i++) lines.Add(new L.ReceiptPrinter.ReceiptText("t" + i));
        var cut = Render(p => p.Add(c => c.Lines, lines.Cast<L.ReceiptPrinter.ReceiptLine>().ToList()));
        Assert.Equal(1000, cut.FindAll(".lumeo-rp-text").Count);
    }

    [Fact]
    public void ChildContent_Is_Printed_After_The_Structured_Lines_Or_On_Its_Own()
    {
        var cut = Render(p => p.Add(c => c.ChildContent, (RenderFragment)(b => b.AddMarkupContent(0, "<b id='free'>free</b>"))));
        Assert.Equal("free", cut.Find(".lumeo-rp-custom #free").TextContent);
        var own = _ctx.Render<L.ReceiptPrinter>(p => p.Add(c => c.ChildContent, (RenderFragment)(b => b.AddContent(0, "only me"))));
        Assert.Contains("only me", own.Find(".lumeo-rp-sheet").TextContent);
        Assert.Null(own.Find("[data-slot='receipt-printer']").GetAttribute("data-empty"));
    }

    // ---- markup ----------------------------------------------------------------

    [Fact]
    public void Root_Is_A_Labelled_Group_And_The_Width_Is_A_Clamped_Variable_Merged_With_The_Callers_Style()
    {
        var cut = Render(p => p.Add(c => c.Width, 5000).Add(c => c.Class, "mx-auto").AddUnmatched("data-testid", "rp").AddUnmatched("style", "--lumeo-receipt-printer-ink: red"));
        var root = cut.Find("[data-slot='receipt-printer']");
        Assert.Equal("group", root.GetAttribute("role"));
        Assert.Equal("Receipt printer", root.GetAttribute("aria-label"));
        Assert.Contains("mx-auto", root.ClassName);
        Assert.Equal("rp", root.GetAttribute("data-testid"));
        var style = root.GetAttribute("style")!;
        Assert.StartsWith("--lumeo-receipt-printer-w:600px;", style);
        Assert.EndsWith("--lumeo-receipt-printer-ink: red", style);
        Assert.StartsWith("--lumeo-receipt-printer-w:160px;", Render(p => p.Add(c => c.Width, 10)).Find("[data-slot='receipt-printer']").GetAttribute("style"));
        Assert.Equal("Till", Render(p => p.Add(c => c.AriaLabel, "Till")).Find("[data-slot='receipt-printer']").GetAttribute("aria-label"));
    }

    [Fact]
    public void The_Intro_Flag_Follows_The_Parameter()
    {
        Assert.Equal("true", Render().Find("[data-slot='receipt-printer']").GetAttribute("data-intro"));
        Assert.Null(Render(p => p.Add(c => c.Intro, false)).Find("[data-slot='receipt-printer']").GetAttribute("data-intro"));
    }

    // ---- interop contract ------------------------------------------------------

    [Fact]
    public void Init_Imports_The_Module_And_Passes_Clamped_Options()
    {
        Render();
        Assert.Contains(_ctx.JSInterop.Invocations, i => i.Identifier == "import" && i.Arguments.Any(a => a is string s && s.StartsWith(BarePath)));
        var o = InitOptions();
        Assert.Equal(1.0, o["speed"]);
        Assert.Equal(2600, o["hold"]);
        Assert.Equal(false, o["autoplay"]);
        Assert.Equal(true, o["intro"]);
        Assert.Equal(0.5, o["curl"]);
        Assert.Equal(true, o["tearable"]);
        Assert.Equal(true, o["hasContent"]);
    }

    [Fact]
    public void Out_Of_Range_Values_Are_Clamped_Before_They_Reach_The_Module()
    {
        Render(p => p.Add(c => c.Speed, 99).Add(c => c.Hold, -5).Add(c => c.Curl, 50));
        var o = InitOptions();
        Assert.Equal(10.0, o["speed"]);
        Assert.Equal(0, o["hold"]);
        Assert.Equal(1.5, o["curl"]);
        Render(p => p.Add(c => c.Speed, double.NaN).Add(c => c.Hold, 9_999_999).Add(c => c.Curl, -1));
        var o2 = (IDictionary<string, object?>)_module.Invocations.Last(i => i.Identifier == "init").Arguments[1]!;
        Assert.Equal(1.0, o2["speed"]);
        Assert.Equal(60000, o2["hold"]);
        Assert.Equal(0.0, o2["curl"]);
    }

    [Fact]
    public void Changing_A_Setting_Pushes_Configure_And_A_Rerender_With_The_Same_Values_Does_Not()
    {
        var cut = Render();
        cut.Render(p => p.Add(c => c.Culture, En).Add(c => c.Items, Items).Add(c => c.Title, "LEDGER"));
        Assert.DoesNotContain(_module.Invocations, i => i.Identifier == "configure");
        cut.Render(p => p.Add(c => c.Culture, En).Add(c => c.Items, Items).Add(c => c.Title, "LEDGER").Add(c => c.Speed, 3));
        var cfg = Assert.Single(_module.Invocations, i => i.Identifier == "configure");
        Assert.Equal(3.0, ((IDictionary<string, object?>)cfg.Arguments[1]!)["speed"]);
    }

    // ---- receipts, callbacks, the tear button ----------------------------------

    [Fact]
    public async Task PrintAsync_Counts_The_Order_Up_Moves_The_Time_On_A_Minute_And_Runs_The_Feed()
    {
        var cut = Render(p => p.Add(c => c.Order, 4821).Add(c => c.Timestamp, new DateTime(2026, 3, 14, 9, 5, 0)));
        string At(int minute) => "Order #" + (4821 + minute) + "|" + new DateTime(2026, 3, 14, 9, 5 + minute, 0).ToString("g", En);
        Assert.Equal(At(0), Rows(cut)[0]);
        await cut.InvokeAsync(() => cut.Instance.PrintAsync());
        Assert.Equal(At(1), Rows(cut)[0]);
        Assert.Contains("4822", cut.Find("[data-slot='barcode']").GetAttribute("aria-label"));
        var print = Assert.Single(_module.Invocations, i => i.Identifier == "print");
        Assert.IsType<ElementReference>(print.Arguments[0]);
        await cut.InvokeAsync(() => cut.Instance.PrintAsync());
        Assert.Equal(At(2), Rows(cut)[0]);
    }

    [Fact]
    public async Task RequestNext_Moves_To_The_Next_Receipt_And_Returns_After_It_Is_Rendered()
    {
        var cut = Render(p => p.Add(c => c.Order, 10).Add(c => c.ShowTimestamp, false));
        await cut.InvokeAsync(() => cut.Instance.RequestNext());
        Assert.Contains("Order #11", cut.Find(".lumeo-rp-sheet").TextContent);
        Assert.DoesNotContain(_module.Invocations, i => i.Identifier == "print");           // the module drives that feed itself
    }

    [Fact]
    public async Task NotifyPrinted_Raises_OnPrinted_Enables_The_Tear_Button_And_Announces()
    {
        var printed = 0;
        var cut = Render(p => p.Add(c => c.OnPrinted, EventCallback.Factory.Create(this, () => printed++)));
        Assert.True(cut.Find(".lumeo-rp-tear-btn").HasAttribute("disabled"));
        await cut.InvokeAsync(() => cut.Instance.NotifyPrinted());
        Assert.Equal(1, printed);
        Assert.False(cut.Find(".lumeo-rp-tear-btn").HasAttribute("disabled"));
        Assert.Equal("Receipt printed", cut.Find(".lumeo-rp-live").TextContent);
    }

    [Fact]
    public async Task The_Tear_Button_Tears_The_Finished_Receipt_And_NotifyTorn_Raises_OnTear()
    {
        var torn = 0;
        var cut = Render(p => p.Add(c => c.OnTear, EventCallback.Factory.Create(this, () => torn++)));
        var btn = cut.Find(".lumeo-rp-tear-btn");
        Assert.Equal("Tear off the receipt", btn.TextContent);
        await btn.ClickAsync(new MouseEventArgs());                                           // not printed yet: ignored
        Assert.DoesNotContain(_module.Invocations, i => i.Identifier == "tear");
        await cut.InvokeAsync(() => cut.Instance.NotifyPrinted());
        await cut.Find(".lumeo-rp-tear-btn").ClickAsync(new MouseEventArgs());
        Assert.Single(_module.Invocations, i => i.Identifier == "tear");
        await cut.InvokeAsync(() => cut.Instance.NotifyTorn());
        Assert.Equal(1, torn);
        Assert.True(cut.Find(".lumeo-rp-tear-btn").HasAttribute("disabled"));
        Assert.Equal("Receipt torn off", cut.Find(".lumeo-rp-live").TextContent);
    }

    [Fact]
    public async Task Tearable_False_Removes_The_Tear_Button_And_Is_Passed_To_The_Module()
    {
        var cut = Render(p => p.Add(c => c.Tearable, false));
        Assert.Empty(cut.FindAll(".lumeo-rp-tear-btn"));
        Assert.Equal(false, InitOptions()["tearable"]);
        await cut.InvokeAsync(() => cut.Instance.NotifyPrinted());
        Assert.Empty(cut.FindAll(".lumeo-rp-tear-btn"));
    }

    [Fact]
    public async Task TearAsync_And_PrintDocumentAsync_Call_The_Module()
    {
        var cut = Render();
        await cut.InvokeAsync(() => cut.Instance.TearAsync());
        await cut.InvokeAsync(() => cut.Instance.PrintDocumentAsync());
        Assert.Single(_module.Invocations, i => i.Identifier == "tear");
        var pd = Assert.Single(_module.Invocations, i => i.Identifier == "printDocument");
        Assert.IsType<ElementReference>(pd.Arguments[0]);
    }

    [Fact]
    public async Task The_Print_Button_Is_Optional_And_Prints_The_Receipt_On_Paper()
    {
        Assert.Empty(Render().FindAll(".lumeo-rp-actions"));
        var cut = Render(p => p.Add(c => c.ShowPrintButton, true));
        var button = cut.Find(".lumeo-rp-actions button");
        Assert.Contains("Print receipt", button.TextContent);
        await button.ClickAsync(new MouseEventArgs());
        Assert.Single(_module.Invocations, i => i.Identifier == "printDocument");
        Assert.Empty(_ctx.Render<L.ReceiptPrinter>(p => p.Add(c => c.ShowPrintButton, true)).FindAll(".lumeo-rp-actions"));   // nothing to print
    }

    [Fact]
    public async Task Content_Appearing_Later_Starts_The_Module()
    {
        var cut = _ctx.Render<L.ReceiptPrinter>();
        Assert.DoesNotContain(_module.Invocations, i => i.Identifier == "init");
        cut.Render(p => p.Add(c => c.Items, Items).Add(c => c.Culture, En));
        Assert.Contains(_module.Invocations, i => i.Identifier == "init");
        await Task.CompletedTask;
    }

    // ---- disposal --------------------------------------------------------------

    [Fact]
    public async Task Disposal_Tells_The_Module_And_Ignores_Late_Callbacks()
    {
        var hits = 0;
        var cut = Render(p => p
            .Add(c => c.OnPrinted, EventCallback.Factory.Create(this, () => hits++))
            .Add(c => c.OnTear, EventCallback.Factory.Create(this, () => hits++)));
        await cut.Instance.DisposeAsync();
        Assert.Single(_module.Invocations, i => i.Identifier == "dispose");
        await cut.Instance.DisposeAsync();                                                    // idempotent
        await cut.InvokeAsync(() => cut.Instance.NotifyPrinted());
        await cut.InvokeAsync(() => cut.Instance.NotifyTorn());
        await cut.InvokeAsync(() => cut.Instance.RequestNext());
        Assert.Equal(0, hits);
        Assert.Single(_module.Invocations, i => i.Identifier == "dispose");
    }

    [Fact]
    public async Task A_Disposed_Printer_Does_Not_Wait_For_A_Render_That_Never_Comes()
    {
        var cut = Render();
        await cut.Instance.DisposeAsync();
        var done = cut.InvokeAsync(() => cut.Instance.PrintAsync());
        Assert.Same(done, await Task.WhenAny(done, Task.Delay(2000)));
    }

    [Fact]
    public async Task A_Disconnected_Circuit_During_Dispose_Is_Swallowed()
    {
        _module.SetupVoid("dispose", _ => true).SetException(new JSDisconnectedException("gone"));
        var cut = Render();
        var ex = await Record.ExceptionAsync(() => cut.Instance.DisposeAsync().AsTask());
        Assert.Null(ex);
    }
}

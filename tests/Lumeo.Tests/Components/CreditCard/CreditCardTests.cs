using Bunit;
using Microsoft.AspNetCore.Components;
using Xunit;
using Lumeo.Tests.Helpers;
using L = Lumeo;

namespace Lumeo.Tests.Components.CreditCardTests;

public class CreditCardFormatTests
{
    [Theory]
    [InlineData("", "unknown")]
    [InlineData("4", "visa")]
    [InlineData("4242", "visa")]
    [InlineData("5", "unknown")]
    [InlineData("50", "unknown")]
    [InlineData("51", "mastercard")]
    [InlineData("55", "mastercard")]
    [InlineData("56", "unknown")]
    [InlineData("222", "unknown")]
    [InlineData("2220", "unknown")]
    [InlineData("2221", "mastercard")]
    [InlineData("2500", "mastercard")]
    [InlineData("2720", "mastercard")]
    [InlineData("2721", "unknown")]
    [InlineData("33", "unknown")]
    [InlineData("34", "amex")]
    [InlineData("37", "amex")]
    [InlineData("35", "unknown")]
    [InlineData("6", "unknown")]
    [InlineData("60", "unknown")]
    [InlineData("601", "unknown")]
    [InlineData("6011", "discover")]
    [InlineData("6012", "unknown")]
    [InlineData("64", "unknown")]
    [InlineData("643", "unknown")]
    [InlineData("644", "discover")]
    [InlineData("649", "discover")]
    [InlineData("650", "discover")]
    [InlineData("65", "discover")]
    [InlineData("659", "discover")]
    [InlineData("66", "unknown")]
    [InlineData("4242 4242", "visa")]
    public void Detect_follows_the_prefix_table(string number, string expected)
        => Assert.Equal(expected, L.CreditCardFormat.Detect(number));

    [Theory]
    [InlineData("4242424242424242", "4242 4242 4242 4242")]
    [InlineData("4242", "4242")]
    [InlineData("42424", "4242 4")]
    [InlineData("4242 4242 4242 4242 99", "4242 4242 4242 4242")]
    [InlineData("4242-4242-abcd-4242", "4242 4242 4242")]
    [InlineData("378282246310005", "3782 822463 10005")]
    [InlineData("37828", "3782 8")]
    [InlineData("3782822463", "3782 822463")]
    [InlineData("37828224631000599", "3782 822463 10005")]
    [InlineData("9999999999999999", "9999 9999 9999 9999")]
    [InlineData("", "")]
    public void FormatNumber_groups_by_type_and_caps_the_length(string input, string expected)
        => Assert.Equal(expected, L.CreditCardFormat.FormatNumber(input));

    [Theory]
    [InlineData("visa", 3)]
    [InlineData("mastercard", 3)]
    [InlineData("discover", 3)]
    [InlineData("unknown", 3)]
    [InlineData("amex", 4)]
    public void CvvLength_is_four_only_for_amex(string type, int expected)
        => Assert.Equal(expected, L.CreditCardFormat.CvvLength(type));

    [Theory]
    [InlineData("12345", "visa", "123")]
    [InlineData("12345", "amex", "1234")]
    [InlineData("1a2", "visa", "12")]
    public void FormatCvv_keeps_digits_up_to_the_type_length(string input, string type, string expected)
        => Assert.Equal(expected, L.CreditCardFormat.FormatCvv(input, type));

    [Theory]
    [InlineData("", "")]
    [InlineData("1", "1")]
    [InlineData("12", "12")]
    [InlineData("123", "12/3")]
    [InlineData("1225", "12/25")]
    [InlineData("12/25", "12/25")]
    [InlineData("122599", "12/25")]
    [InlineData("ab12", "12")]
    public void FormatExpiry_adds_the_slash_with_the_first_year_digit(string input, string expected)
        => Assert.Equal(expected, L.CreditCardFormat.FormatExpiry(input));

    [Fact]
    public void PreviewNumber_pads_with_bullets_in_the_groups_of_the_type()
    {
        Assert.Equal("4242 •••• •••• ••••", L.CreditCardFormat.PreviewNumber("4242", "visa"));
        Assert.Equal("3782 •••••• •••••", L.CreditCardFormat.PreviewNumber("3782", "amex"));
    }
}

public class CreditCardTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();

    public CreditCardTests() => _ctx.AddLumeoServices();
    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private static string NumberSel => "input[autocomplete='cc-number']";
    private static string ExpirySel => "input[autocomplete='cc-exp']";
    private static string CvvSel => "input[autocomplete='cc-csc']";
    private static string NameSel => "input[autocomplete='cc-name']";

    [Fact]
    public void Renders_four_fields_with_autocomplete_tokens_and_numeric_keyboards()
    {
        var cut = _ctx.Render<L.CreditCard>();
        Assert.Equal(4, cut.FindAll("input").Count);
        Assert.Equal("numeric", cut.Find(NumberSel).GetAttribute("inputmode"));
        Assert.Equal("numeric", cut.Find(ExpirySel).GetAttribute("inputmode"));
        Assert.Equal("numeric", cut.Find(CvvSel).GetAttribute("inputmode"));
        Assert.Null(cut.Find(NameSel).GetAttribute("inputmode"));
    }

    [Fact]
    public void Every_field_has_a_visible_label_tied_by_for_and_id()
    {
        var cut = _ctx.Render<L.CreditCard>();
        foreach (var sel in new[] { NumberSel, ExpirySel, CvvSel, NameSel })
        {
            var id = cut.Find(sel).GetAttribute("id");
            Assert.False(string.IsNullOrEmpty(id));
            var label = cut.Find($"label[for='{id}']");
            Assert.False(string.IsNullOrWhiteSpace(label.TextContent));
        }
    }

    [Fact]
    public void Two_instances_do_not_share_ids()
    {
        var a = _ctx.Render<L.CreditCard>();
        var b = _ctx.Render<L.CreditCard>();
        Assert.NotEqual(a.Find(NumberSel).GetAttribute("id"), b.Find(NumberSel).GetAttribute("id"));
    }

    [Fact]
    public void Fields_carry_no_name_so_a_native_form_post_cannot_send_them()
    {
        var cut = _ctx.Render<L.CreditCard>();
        foreach (var input in cut.FindAll("input"))
            Assert.Null(input.GetAttribute("name"));
    }

    [Fact]
    public void Label_defaults_to_Card_Details_and_null_hides_it()
    {
        var cut = _ctx.Render<L.CreditCard>();
        Assert.Equal("Card Details", cut.Find("[data-slot='credit-card-label']").TextContent.Trim());
        Assert.NotNull(cut.Find("[data-slot='credit-card']").GetAttribute("aria-labelledby"));

        var hidden = _ctx.Render<L.CreditCard>(p => p.Add(c => c.Label, null));
        Assert.Empty(hidden.FindAll("[data-slot='credit-card-label']"));
        Assert.Null(hidden.Find("[data-slot='credit-card']").GetAttribute("aria-labelledby"));
    }

    [Fact]
    public void ShowCardPreview_false_removes_the_picture()
    {
        var shown = _ctx.Render<L.CreditCard>();
        Assert.Single(shown.FindAll("[data-slot='credit-card-preview']"));

        var hidden = _ctx.Render<L.CreditCard>(p => p.Add(c => c.ShowCardPreview, false));
        Assert.Empty(hidden.FindAll("[data-slot='credit-card-preview']"));
    }

    [Fact]
    public void Preview_is_hidden_from_assistive_tech()
    {
        var cut = _ctx.Render<L.CreditCard>();
        Assert.Equal("true", cut.Find("[data-slot='credit-card-preview']").GetAttribute("aria-hidden"));
    }

    [Fact]
    public void Typing_a_number_formats_it_and_raises_CardNumberChanged_with_the_formatted_value()
    {
        string? last = null;
        var cut = _ctx.Render<L.CreditCard>(p => p
            .Add(c => c.CardNumberChanged, EventCallback.Factory.Create<string>(this, v => last = v)));

        cut.Find(NumberSel).Input("4242424242424242");

        Assert.Equal("4242 4242 4242 4242", last);
        Assert.Equal("4242 4242 4242 4242", cut.Find(NumberSel).GetAttribute("value"));
        Assert.Equal("4242 4242 4242 4242", cut.Find("[data-slot='credit-card-preview-number']").TextContent.Trim());
    }

    [Fact]
    public void Number_field_uses_the_amex_grouping_for_34_and_37()
    {
        string? last = null;
        var cut = _ctx.Render<L.CreditCard>(p => p
            .Add(c => c.CardNumberChanged, EventCallback.Factory.Create<string>(this, v => last = v)));

        cut.Find(NumberSel).Input("378282246310005");

        Assert.Equal("3782 822463 10005", last);
    }

    [Fact]
    public void CardNumber_parameter_is_displayed_formatted_even_when_given_raw()
    {
        var cut = _ctx.Render<L.CreditCard>(p => p.Add(c => c.CardNumber, "4242424242424242"));
        Assert.Equal("4242 4242 4242 4242", cut.Find(NumberSel).GetAttribute("value"));
    }

    [Fact]
    public void Letters_in_the_number_field_are_dropped()
    {
        string? last = null;
        var cut = _ctx.Render<L.CreditCard>(p => p
            .Add(c => c.CardNumberChanged, EventCallback.Factory.Create<string>(this, v => last = v)));

        cut.Find(NumberSel).Input("42ab42");

        Assert.Equal("4242", last);
        Assert.Equal("4242", cut.Find(NumberSel).GetAttribute("value"));
    }

    [Fact]
    public void Expiry_gets_its_slash_and_raises_ExpiryDateChanged()
    {
        string? last = null;
        var cut = _ctx.Render<L.CreditCard>(p => p
            .Add(c => c.ExpiryDateChanged, EventCallback.Factory.Create<string>(this, v => last = v)));

        cut.Find(ExpirySel).Input("1225");

        Assert.Equal("12/25", last);
        Assert.Equal("12/25", cut.Find(ExpirySel).GetAttribute("value"));
        Assert.Equal("12/25", cut.Find("[data-slot='credit-card-preview-expiry']").TextContent.Trim());
    }

    [Fact]
    public void Expiry_with_two_digits_has_no_slash_yet()
    {
        string? last = null;
        var cut = _ctx.Render<L.CreditCard>(p => p
            .Add(c => c.ExpiryDateChanged, EventCallback.Factory.Create<string>(this, v => last = v)));

        cut.Find(ExpirySel).Input("12");

        Assert.Equal("12", last);
    }

    [Fact]
    public void Cvv_is_three_digits_for_visa()
    {
        string? last = null;
        var cut = _ctx.Render<L.CreditCard>(p => p
            .Add(c => c.CardNumber, "4242")
            .Add(c => c.CvvChanged, EventCallback.Factory.Create<string>(this, v => last = v)));

        cut.Find(CvvSel).Input("12345");

        Assert.Equal("123", last);
    }

    [Fact]
    public void Cvv_is_four_digits_for_amex()
    {
        string? last = null;
        var cut = _ctx.Render<L.CreditCard>(p => p
            .Add(c => c.CardNumber, "3782")
            .Add(c => c.CvvChanged, EventCallback.Factory.Create<string>(this, v => last = v)));

        cut.Find(CvvSel).Input("12345");

        Assert.Equal("1234", last);
    }

    [Fact]
    public void Switching_from_amex_to_a_three_digit_type_shortens_the_cvv()
    {
        string? cvv = null;
        var cut = _ctx.Render<L.CreditCard>(p => p
            .Add(c => c.CardNumber, "3782")
            .Add(c => c.Cvv, "1234")
            .Add(c => c.CvvChanged, EventCallback.Factory.Create<string>(this, v => cvv = v)));

        cut.Find(NumberSel).Input("4");

        Assert.Equal("123", cvv);
    }

    [Fact]
    public void Name_raises_CardholderNameChanged()
    {
        string? last = null;
        var cut = _ctx.Render<L.CreditCard>(p => p
            .Add(c => c.CardholderNameChanged, EventCallback.Factory.Create<string>(this, v => last = v)));

        cut.Find(NameSel).Input("Ada Lovelace");

        Assert.Equal("Ada Lovelace", last);
        Assert.Equal("Ada Lovelace", cut.Find("[data-slot='credit-card-preview-name']").TextContent.Trim());
    }

    [Fact]
    public void Bound_parameters_flow_back_into_the_fields()
    {
        var cut = _ctx.Render<L.CreditCard>(p => p
            .Add(c => c.CardNumber, "4242424242424242")
            .Add(c => c.ExpiryDate, "1230")
            .Add(c => c.Cvv, "123")
            .Add(c => c.CardholderName, "Grace Hopper"));

        Assert.Equal("4242 4242 4242 4242", cut.Find(NumberSel).GetAttribute("value"));
        Assert.Equal("12/30", cut.Find(ExpirySel).GetAttribute("value"));
        Assert.Equal("123", cut.Find(CvvSel).GetAttribute("value"));
        Assert.Equal("Grace Hopper", cut.Find(NameSel).GetAttribute("value"));
    }

    [Fact]
    public void OnCardTypeDetected_fires_once_per_change_not_per_keystroke()
    {
        var seen = new List<string>();
        var cut = _ctx.Render<L.CreditCard>(p => p
            .Add(c => c.OnCardTypeDetected, EventCallback.Factory.Create<string>(this, t => seen.Add(t))));

        var number = cut.Find(NumberSel);
        number.Input("4");
        number.Input("42");
        number.Input("424");
        Assert.Equal(new[] { "visa" }, seen);

        number.Input("5");
        number.Input("51");
        number.Input("512");
        Assert.Equal(new[] { "visa", "unknown", "mastercard" }, seen);
    }

    [Fact]
    public void OnCardTypeDetected_does_not_fire_for_the_initial_value()
    {
        var seen = new List<string>();
        _ctx.Render<L.CreditCard>(p => p
            .Add(c => c.CardNumber, "4242")
            .Add(c => c.OnCardTypeDetected, EventCallback.Factory.Create<string>(this, t => seen.Add(t))));
        Assert.Empty(seen);
    }

    [Fact]
    public void OnCardTypeDetected_reports_each_supported_type()
    {
        var seen = new List<string>();
        var cut = _ctx.Render<L.CreditCard>(p => p
            .Add(c => c.OnCardTypeDetected, EventCallback.Factory.Create<string>(this, t => seen.Add(t))));
        var number = cut.Find(NumberSel);

        number.Input("4");
        number.Input("51");
        number.Input("37");
        number.Input("6011");
        number.Input("9");

        Assert.Equal(new[] { "visa", "mastercard", "amex", "discover", "unknown" }, seen);
    }

    [Fact]
    public void Disabled_disables_all_four_fields()
    {
        var cut = _ctx.Render<L.CreditCard>(p => p.Add(c => c.Disabled, true));
        foreach (var input in cut.FindAll("input"))
            Assert.True(input.HasAttribute("disabled"));
    }

    [Fact]
    public void Enabled_by_default()
    {
        var cut = _ctx.Render<L.CreditCard>();
        foreach (var input in cut.FindAll("input"))
            Assert.False(input.HasAttribute("disabled"));
    }

    [Fact]
    public void Preview_never_prints_the_cvv_in_clear()
    {
        var cut = _ctx.Render<L.CreditCard>(p => p
            .Add(c => c.CardNumber, "4242424242424242")
            .Add(c => c.Cvv, "739"));

        var preview = cut.Find("[data-slot='credit-card-preview']");
        Assert.DoesNotContain("739", preview.TextContent);
        Assert.Equal("•••", cut.Find("[data-slot='credit-card-preview-cvv']").TextContent.Trim());
    }

    [Fact]
    public void Preview_shows_no_cvv_cell_until_something_is_typed()
    {
        var cut = _ctx.Render<L.CreditCard>();
        Assert.Empty(cut.FindAll("[data-slot='credit-card-preview-cvv']"));
    }

    [Theory]
    [InlineData("4242", "visa")]
    [InlineData("5100", "mastercard")]
    [InlineData("3782", "amex")]
    [InlineData("6011", "discover")]
    [InlineData("9999", "unknown")]
    public void Auto_style_follows_the_detected_type(string number, string expected)
    {
        var cut = _ctx.Render<L.CreditCard>(p => p.Add(c => c.CardNumber, number));
        var preview = cut.Find("[data-slot='credit-card-preview']");
        Assert.Equal(expected, preview.GetAttribute("data-card-type"));
        Assert.Contains("lumeo-cc--" + expected, preview.GetAttribute("class"));
    }

    [Theory]
    [InlineData(L.CreditCard.CreditCardStyle.Dark, "dark")]
    [InlineData(L.CreditCard.CreditCardStyle.Light, "light")]
    [InlineData(L.CreditCard.CreditCardStyle.Neon, "neon")]
    [InlineData(L.CreditCard.CreditCardStyle.Gold, "gold")]
    [InlineData(L.CreditCard.CreditCardStyle.Platinum, "platinum")]
    [InlineData(L.CreditCard.CreditCardStyle.Rose, "rose")]
    [InlineData(L.CreditCard.CreditCardStyle.Ocean, "ocean")]
    [InlineData(L.CreditCard.CreditCardStyle.Sunset, "sunset")]
    [InlineData(L.CreditCard.CreditCardStyle.Minimal, "minimal")]
    public void Explicit_style_overrides_the_detected_type(L.CreditCard.CreditCardStyle style, string cls)
    {
        var cut = _ctx.Render<L.CreditCard>(p => p
            .Add(c => c.CardNumber, "4242")
            .Add(c => c.CardStyle, style));
        Assert.Contains("lumeo-cc--" + cls, cut.Find("[data-slot='credit-card-preview']").GetAttribute("class"));
    }

    [Fact]
    public void Custom_style_passes_background_and_text_color_inline()
    {
        var cut = _ctx.Render<L.CreditCard>(p => p
            .Add(c => c.CardStyle, L.CreditCard.CreditCardStyle.Custom)
            .Add(c => c.CustomCardBackground, "linear-gradient(45deg, red, blue)")
            .Add(c => c.CustomCardTextColor, "black"));

        var preview = cut.Find("[data-slot='credit-card-preview']");
        Assert.Contains("lumeo-cc--custom", preview.GetAttribute("class"));
        var style = preview.GetAttribute("style") ?? "";
        Assert.Contains("--lumeo-cc-bg:linear-gradient(45deg, red, blue)", style);
        Assert.Contains("--lumeo-cc-fg:black", style);
    }

    [Fact]
    public void Custom_background_is_ignored_for_other_styles()
    {
        var cut = _ctx.Render<L.CreditCard>(p => p
            .Add(c => c.CardStyle, L.CreditCard.CreditCardStyle.Gold)
            .Add(c => c.CustomCardBackground, "red"));
        Assert.Null(cut.Find("[data-slot='credit-card-preview']").GetAttribute("style"));
    }

    [Fact]
    public void Merges_class_and_forwards_additional_attributes_to_the_root()
    {
        var cut = _ctx.Render<L.CreditCard>(p => p
            .Add(c => c.Class, "my-card")
            .Add(c => c.AdditionalAttributes, new Dictionary<string, object> { ["data-testid"] = "cc" }));
        var root = cut.Find("[data-slot='credit-card']");
        Assert.Contains("my-card", root.GetAttribute("class"));
        Assert.Equal("cc", root.GetAttribute("data-testid"));
    }

    [Fact]
    public void Labels_can_be_translated()
    {
        var cut = _ctx.Render<L.CreditCard>(p => p
            .Add(c => c.Labels, new L.CreditCard.FieldLabels { CardNumber = "Kartennummer", Cvv = "Pruefzahl" }));
        Assert.Contains("Kartennummer", cut.Markup);
        Assert.Contains("Pruefzahl", cut.Markup);
    }
}

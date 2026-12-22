using Bunit;
using Lumeo.Tests.Helpers;
using Xunit;
using T = Lumeo.Testimonial;

namespace Lumeo.Tests.Components.TestimonialTests;

public class TestimonialTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();

    public TestimonialTests() => _ctx.AddLumeoServices();

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private static T Sample(string author = "Priya Raman", string quote = "It replaced three tools for us.") =>
        new(quote, author, "Head of Platform", "Northwind", Rating: 4.5);

    private static T[] Many(int n) => Enumerable.Range(1, n).Select(i => new T($"Quote {i}", $"Author {i}")).ToArray();

    // ---- record helpers -------------------------------------------------------------------

    [Theory]
    [InlineData("Priya Raman", "PR")]
    [InlineData("priya", "P")]
    [InlineData("  Ada   Lovelace  Byron ", "AB")]
    [InlineData("", "")]
    public void Initials_come_from_first_and_last_word(string author, string expected)
        => Assert.Equal(expected, new T("q", author).Initials);

    [Theory]
    [InlineData("Lead", "Acme", "Lead, Acme")]
    [InlineData("Lead", null, "Lead")]
    [InlineData(null, "Acme", "Acme")]
    [InlineData(" ", " ", null)]
    [InlineData(null, null, null)]
    public void Byline_joins_role_and_company(string? role, string? company, string? expected)
        => Assert.Equal(expected, new T("q", "a", role, company).Byline);

    [Theory]
    [InlineData(null, null)]
    [InlineData(-2.0, 0.0)]
    [InlineData(3.5, 3.5)]
    [InlineData(9.0, 5.0)]
    [InlineData(double.NaN, 0.0)]
    public void Rating_is_clamped(double? input, double? expected)
        => Assert.Equal(expected, new T("q", "a", Rating: input).ClampedRating);

    [Theory]
    [InlineData("https://example.com/story", "https://example.com/story")]
    [InlineData("http://example.com", "http://example.com")]
    [InlineData("/customers/acme", "/customers/acme")]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("JAVASCRIPT:alert(1)", null)]
    [InlineData("data:text/html,x", null)]
    [InlineData("//evil.example/x", null)]
    [InlineData("/\\evil.example/x", null)]
    [InlineData("\\\\evil.example\\x", null)]
    [InlineData("/", "/")]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Only_safe_urls_become_links(string? url, string? expected)
        => Assert.Equal(expected, new T("q", "a", Url: url).SafeUrl);

    // ---- card -------------------------------------------------------------------------------

    [Fact]
    public void Card_uses_figure_blockquote_and_figcaption()
    {
        var cut = _ctx.Render<TestimonialCard>(p => p.Add(c => c.Testimonial, Sample()));

        var figure = cut.Find("figure[data-slot='testimonial-card']");
        Assert.Contains("lumeo-testimonial", figure.ClassName);
        Assert.Equal("It replaced three tools for us.", figure.QuerySelector("blockquote > p")!.TextContent);
        var caption = figure.QuerySelector("figcaption")!;
        Assert.Equal("Priya Raman", caption.QuerySelector("[data-slot='testimonial-name']")!.TextContent.Trim());
        Assert.Equal("Head of Platform, Northwind", caption.QuerySelector("[data-slot='testimonial-byline']")!.TextContent.Trim());
    }

    [Fact]
    public void Card_without_testimonial_renders_nothing()
    {
        var cut = _ctx.Render<TestimonialCard>();
        Assert.Empty(cut.FindAll("figure"));
    }

    [Fact]
    public void Card_without_role_or_company_omits_the_byline()
    {
        var cut = _ctx.Render<TestimonialCard>(p => p.Add(c => c.Testimonial, new T("q", "Solo")));
        Assert.Empty(cut.FindAll("[data-slot='testimonial-byline']"));
        Assert.Empty(cut.FindAll("[data-slot='testimonial-rating']"));
    }

    [Fact]
    public void Card_rating_has_text_alternative_and_fill_per_star()
    {
        var cut = _ctx.Render<TestimonialCard>(p => p.Add(c => c.Testimonial, Sample()));
        var rating = cut.Find("[data-slot='testimonial-rating']");
        Assert.Equal("img", rating.GetAttribute("role"));
        Assert.Equal("Rated 4.5 out of 5", rating.GetAttribute("aria-label"));
        var fills = rating.QuerySelectorAll(".lumeo-testimonial-star-fill").Select(f => f.GetAttribute("style")).ToArray();
        Assert.Equal(new[] { "width:100%", "width:100%", "width:100%", "width:100%", "width:50%" }, fills);
    }

    [Fact]
    public void Card_rating_zero_still_renders_five_empty_stars_and_integer_label()
    {
        var cut = _ctx.Render<TestimonialCard>(p => p.Add(c => c.Testimonial, new T("q", "a", Rating: 0)));
        Assert.Equal("Rated 0 out of 5", cut.Find("[data-slot='testimonial-rating']").GetAttribute("aria-label"));
        Assert.Equal(5, cut.FindAll(".lumeo-testimonial-star-fill").Count);
        Assert.All(cut.FindAll(".lumeo-testimonial-star-fill"), f => Assert.Equal("width:0%", f.GetAttribute("style")));
    }

    [Fact]
    public void Card_shows_initials_when_there_is_no_avatar_url()
    {
        var cut = _ctx.Render<TestimonialCard>(p => p.Add(c => c.Testimonial, Sample()));
        Assert.Contains("PR", cut.Find("[data-slot='avatar']").TextContent);
        Assert.Empty(cut.FindAll("img"));
    }

    [Fact]
    public void Card_renders_avatar_image_when_url_given()
    {
        var cut = _ctx.Render<TestimonialCard>(p => p.Add(c => c.Testimonial, new T("q", "Ada Lovelace", AvatarUrl: "/img/ada.png")));
        Assert.Contains("/img/ada.png", cut.Markup);
    }

    [Fact]
    public void Card_links_the_author_only_for_safe_urls()
    {
        var linked = _ctx.Render<TestimonialCard>(p => p.Add(c => c.Testimonial, new T("q", "Ada", Url: "https://example.com/ada")));
        var a = linked.Find("a[data-slot='testimonial-name']");
        Assert.Equal("https://example.com/ada", a.GetAttribute("href"));
        Assert.Contains("noopener", a.GetAttribute("rel"));
        Assert.Equal("https://example.com/ada", linked.Find("blockquote").GetAttribute("cite"));

        var unsafeUrl = _ctx.Render<TestimonialCard>(p => p.Add(c => c.Testimonial, new T("q", "Ada", Url: "javascript:alert(1)")));
        Assert.Empty(unsafeUrl.FindAll("a"));
        Assert.Null(unsafeUrl.Find("blockquote").GetAttribute("cite"));
    }

    [Fact]
    public void Card_encodes_markup_in_the_quote()
    {
        var cut = _ctx.Render<TestimonialCard>(p => p.Add(c => c.Testimonial, new T("<b onclick=x>bold</b>", "<i>a</i>")));
        Assert.Empty(cut.FindAll("blockquote b"));
        Assert.Empty(cut.FindAll("figcaption i"));
        Assert.Contains("<b onclick=x>bold</b>", cut.Find("blockquote").TextContent);
    }

    [Fact]
    public void Card_class_and_attributes_reach_the_figure()
    {
        var cut = _ctx.Render<TestimonialCard>(p => p
            .Add(c => c.Testimonial, Sample())
            .Add(c => c.Class, "w-80")
            .AddUnmatched("data-testid", "t1"));
        var fig = cut.Find("figure");
        Assert.Contains("w-80", fig.ClassName);
        Assert.Equal("t1", fig.GetAttribute("data-testid"));
    }

    // ---- grid -------------------------------------------------------------------------------

    [Fact]
    public void Grid_renders_one_card_per_testimonial_in_a_list()
    {
        var cut = _ctx.Render<TestimonialGrid>(p => p.Add(c => c.Testimonials, Many(5)));
        Assert.Equal(5, cut.FindAll("ul > li > figure[data-slot='testimonial-card']").Count);
        Assert.Equal("2", cut.Find("[data-slot='testimonial-grid']").GetAttribute("data-columns"));
        Assert.Equal("Customer testimonials", cut.Find("[data-slot='testimonial-grid']").GetAttribute("aria-label"));
    }

    [Theory]
    [InlineData(1, "1")]
    [InlineData(2, "2")]
    [InlineData(3, "3")]
    [InlineData(0, "1")]
    [InlineData(-3, "1")]
    [InlineData(9, "3")]
    public void Grid_columns_are_clamped_to_one_through_three(int columns, string expected)
    {
        var cut = _ctx.Render<TestimonialGrid>(p => p.Add(c => c.Testimonials, Many(2)).Add(c => c.Columns, columns));
        Assert.Equal(expected, cut.Find("[data-slot='testimonial-grid']").GetAttribute("data-columns"));
    }

    [Fact]
    public void Grid_title_becomes_the_accessible_name()
    {
        var cut = _ctx.Render<TestimonialGrid>(p => p.Add(c => c.Testimonials, Many(1)).Add(c => c.Title, "What teams say"));
        var heading = cut.Find("h2[data-slot='testimonial-title']");
        Assert.Equal("What teams say", heading.TextContent.Trim());
        var root = cut.Find("[data-slot='testimonial-grid']");
        Assert.Equal(heading.Id, root.GetAttribute("aria-labelledby"));
        Assert.Null(root.GetAttribute("aria-label"));
    }

    [Fact]
    public void Grid_without_data_renders_empty_list()
    {
        var cut = _ctx.Render<TestimonialGrid>();
        Assert.Empty(cut.FindAll("figure"));
        Assert.Single(cut.FindAll("ul"));
    }

    // ---- marquee ----------------------------------------------------------------------------

    [Fact]
    public void Marquee_duplicates_the_track_and_hides_the_copy_from_assistive_technology()
    {
        var cut = _ctx.Render<TestimonialMarquee>(p => p.Add(c => c.Testimonials, Many(3)));
        var groups = cut.FindAll("ul.lumeo-testimonial-marquee-group");
        Assert.Equal(2, groups.Count);
        Assert.Equal(3, groups[0].QuerySelectorAll("figure").Length);
        Assert.Equal(3, groups[1].QuerySelectorAll("figure").Length);
        Assert.Null(groups[0].GetAttribute("aria-hidden"));
        Assert.Equal("true", groups[1].GetAttribute("aria-hidden"));
        Assert.NotNull(groups[1].GetAttribute("inert"));
        Assert.Equal("testimonial-marquee-clone", groups[1].GetAttribute("data-slot"));
    }

    [Fact]
    public void Marquee_defaults_to_left_40s_and_pause_on_hover()
    {
        var cut = _ctx.Render<TestimonialMarquee>(p => p.Add(c => c.Testimonials, Many(2)));
        var root = cut.Find("[data-slot='testimonial-marquee']");
        Assert.Equal("left", root.GetAttribute("data-direction"));
        Assert.Equal("true", root.GetAttribute("data-pause-on-hover"));
        Assert.Contains("--lumeo-testimonial-marquee-duration:40s", root.GetAttribute("style"));
        Assert.Equal("Customer testimonials", root.GetAttribute("aria-label"));
    }

    [Fact]
    public void Marquee_direction_and_pause_flags_are_reflected()
    {
        var cut = _ctx.Render<TestimonialMarquee>(p => p
            .Add(c => c.Testimonials, Many(2))
            .Add(c => c.Direction, TestimonialMarquee.MarqueeDirection.Right)
            .Add(c => c.PauseOnHover, false));
        var root = cut.Find("[data-slot='testimonial-marquee']");
        Assert.Equal("right", root.GetAttribute("data-direction"));
        Assert.Equal("false", root.GetAttribute("data-pause-on-hover"));
    }

    [Theory]
    [InlineData(40.0, null, 40.0)]       // default
    [InlineData(25.0, null, 25.0)]       // explicit duration
    [InlineData(25.0, 2.0, 20.0)]        // speed overrides duration: 40 / 2
    [InlineData(40.0, 0.5, 80.0)]
    [InlineData(10.0, 4.0, 10.0)]
    [InlineData(40.0, 1000.0, 2.0)]      // speed clamped to 20x -> 2 s
    [InlineData(40.0, 0.0001, 800.0)]    // speed clamped to 0.05x -> 800 s
    [InlineData(40.0, 0.0, 40.0)]        // zero speed is ignored
    [InlineData(40.0, -3.0, 40.0)]       // negative speed is ignored
    [InlineData(0.0, null, 40.0)]        // zero duration falls back to the default
    [InlineData(-5.0, null, 40.0)]
    [InlineData(0.2, null, 1.0)]         // very short durations are floored at 1 s
    [InlineData(999999.0, null, 3600.0)] // and capped at one hour
    [InlineData(double.NaN, null, 40.0)]
    public void Duration_math(double duration, double? speed, double expected)
        => Assert.Equal(expected, TestimonialMarquee.ComputeDuration(duration, speed), 3);

    [Fact]
    public void Marquee_style_carries_the_computed_duration()
    {
        var withSpeed = _ctx.Render<TestimonialMarquee>(p => p.Add(c => c.Testimonials, Many(1)).Add(c => c.DurationSeconds, 10).Add(c => c.Speed, 4.0));
        Assert.Contains("--lumeo-testimonial-marquee-duration:10s", withSpeed.Find("section").GetAttribute("style"));

        var withDuration = _ctx.Render<TestimonialMarquee>(p => p.Add(c => c.Testimonials, Many(1)).Add(c => c.DurationSeconds, 12.5));
        Assert.Contains("--lumeo-testimonial-marquee-duration:12.5s", withDuration.Find("section").GetAttribute("style"));
    }

    [Fact]
    public void Marquee_duration_is_culture_invariant()
    {
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("de-DE");
            var cut = _ctx.Render<TestimonialMarquee>(p => p.Add(c => c.Testimonials, Many(1)).Add(c => c.DurationSeconds, 12.5));
            Assert.Contains("12.5s", cut.Find("section").GetAttribute("style"));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Marquee_title_labels_the_region()
    {
        var cut = _ctx.Render<TestimonialMarquee>(p => p.Add(c => c.Testimonials, Many(1)).Add(c => c.Title, "Loved by teams"));
        var heading = cut.Find("h2");
        Assert.Equal("Loved by teams", heading.TextContent.Trim());
        Assert.Equal(heading.Id, cut.Find("section").GetAttribute("aria-labelledby"));
    }

    [Fact]
    public void Marquee_merges_a_caller_style_without_losing_the_duration()
    {
        var cut = _ctx.Render<TestimonialMarquee>(p => p
            .Add(c => c.Testimonials, Many(1))
            .Add(c => c.DurationSeconds, 30)
            .AddUnmatched("data-testid", "m1")
            .AddUnmatched("style", "--lumeo-testimonial-gap: 2rem"));
        Assert.Equal("m1", cut.Find("section").GetAttribute("data-testid"));
        var style = cut.Find("section").GetAttribute("style");
        Assert.Contains("--lumeo-testimonial-marquee-duration:30s", style);
        Assert.Contains("--lumeo-testimonial-gap: 2rem", style);
    }

    [Fact]
    public void Marquee_without_data_renders_empty_groups()
    {
        var cut = _ctx.Render<TestimonialMarquee>();
        Assert.Empty(cut.FindAll("figure"));
        Assert.Equal(2, cut.FindAll("ul").Count);
    }
}

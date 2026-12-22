using Microsoft.AspNetCore.Components;

namespace Lumeo;

/// <summary>
/// What the five ready-made designs (<c>VoucherEnvelope</c>, <c>FolderEnvelope</c>, <c>SmartCardEnvelope</c>,
/// <c>TrainTicketEnvelope</c>, <c>BoardingPassEnvelope</c>) share: every <see cref="Envelope"/> parameter plus the
/// sleeve text, the card back metrics, the sleeve icon and the card class. No field has a default text; a field
/// that is null or empty does not render.
/// </summary>
public abstract class EnvelopeDesign : ComponentBase
{
    /// <summary>Whether a click needs three steps (slide, flip, close) or two (slide and flip, close).</summary>
    [Parameter] public Envelope.EnvelopeInteractionMode InteractionMode { get; set; } = Envelope.EnvelopeInteractionMode.StepFlip;

    /// <summary>Pixels the card shows past the sleeve edge at rest. Capped at 14% of the sleeve width.</summary>
    [Parameter] public double InitialPeek { get; set; } = 38;

    /// <summary>Pixels the card slides out on hover. Capped at 30% of the sleeve width.</summary>
    [Parameter] public double HoverPeek { get; set; } = 88;

    /// <summary>Card stock colours.</summary>
    [Parameter] public Envelope.EnvelopeCardVariant CardVariant { get; set; } = Envelope.EnvelopeCardVariant.Adaptive;

    /// <summary>Ready-made accent colour set. None uses the theme primary.</summary>
    [Parameter] public Envelope.EnvelopePreset Preset { get; set; } = Envelope.EnvelopePreset.None;

    /// <summary>Accessible name of the envelope. Defaults to the localised "Envelope".</summary>
    [Parameter] public string? Label { get; set; }

    /// <summary>Shows the small caption under the sleeve.</summary>
    [Parameter] public bool ShowCaption { get; set; } = true;

    /// <summary>Starts with the card already out on the sleeve.</summary>
    [Parameter] public bool DefaultOpen { get; set; }

    /// <summary>Whether the card is out. Bind with <c>@@bind-Open</c> for controlled use.</summary>
    [Parameter] public bool Open { get; set; }

    /// <summary>Two-way callback for <see cref="Open"/>.</summary>
    [Parameter] public EventCallback<bool> OpenChanged { get; set; }

    /// <summary>Called when the card starts to open or to go back in.</summary>
    [Parameter] public EventCallback<bool> OnOpenChanged { get; set; }

    /// <summary>Legacy alias for <see cref="OnOpenChanged"/>.</summary>
    [Obsolete("Use OnOpenChanged instead. OnOpenChange will be removed in 7.0.")]
    [Parameter] public EventCallback<bool> OnOpenChange { get => OnOpenChanged; set => OnOpenChanged = value; }

    /// <summary>Additional CSS classes for the outer button.</summary>
    [Parameter] public string? Class { get; set; }

    /// <summary>Additional CSS classes for the sleeve box.</summary>
    [Parameter] public string? SleeveClass { get; set; }

    /// <summary>Additional CSS classes for the moving card.</summary>
    [Parameter] public string? CardClass { get; set; }

    /// <summary>Rows printed on the back of the card.</summary>
    [Parameter] public IEnumerable<EnvelopeStatList.EnvelopeStatItem>? Metrics { get; set; }

    /// <summary>Replaces the emblem in the middle of the sleeve.</summary>
    [Parameter] public RenderFragment? CenterIcon { get; set; }

    /// <summary>The sleeve title, bottom left on the sleeve.</summary>
    [Parameter] public string? SleeveTitle { get; set; }

    /// <summary>The line under the sleeve title.</summary>
    [Parameter] public string? SleeveSubtitle { get; set; }

    /// <summary>Unmatched attributes are splatted onto the root button element.</summary>
    [Parameter(CaptureUnmatchedValues = true)] public Dictionary<string, object>? AdditionalAttributes { get; set; }

    /// <summary>The parameters to splat onto the inner <see cref="Envelope"/>.</summary>
    protected IReadOnlyDictionary<string, object> EnvelopeParameters
    {
        get
        {
            var d = new Dictionary<string, object>
            {
                ["InteractionMode"] = InteractionMode,
                ["InitialPeek"] = InitialPeek,
                ["HoverPeek"] = HoverPeek,
                ["CardVariant"] = CardVariant,
                ["Preset"] = Preset,
                ["ShowCaption"] = ShowCaption,
                ["DefaultOpen"] = DefaultOpen,
                ["OnOpenChanged"] = OnOpenChanged,
            };
            if (Label is not null) d["Label"] = Label;
            if (Class is not null) d["Class"] = Class;
            if (SleeveClass is not null) d["SleeveClass"] = SleeveClass;
            // Passing OpenChanged makes the envelope controlled, so only a bound Open is forwarded together with it.
            if (OpenChanged.HasDelegate) { d["Open"] = Open; d["OpenChanged"] = OpenChanged; }
            else if (Open) d["Open"] = true;
            if (AdditionalAttributes is not null)
                foreach (var kv in AdditionalAttributes) d.TryAdd(kv.Key, kv.Value);
            return d;
        }
    }

    /// <summary>True when the text has something to show.</summary>
    protected static bool Has(string? text) => !string.IsNullOrWhiteSpace(text);

    /// <summary>The text as content, or null when it is empty, so a part given null renders nothing.</summary>
    protected static RenderFragment? Text(string? text)
        => string.IsNullOrWhiteSpace(text) ? null : builder => builder.AddContent(0, text);
}

using Microsoft.AspNetCore.Components;

namespace Lumeo;

/// <summary>
/// One entry of a <see cref="BranchedMenu"/>. With <paramref name="Children"/> it is a section that folds;
/// without, it is a leaf that selects. Only one level of nesting is shown: the children of a child are ignored.
/// </summary>
/// <param name="Value">What <see cref="BranchedMenu.Active"/> and the select callback report. Defaults to <paramref name="Label"/> when null or empty.</param>
/// <param name="Label">The text shown.</param>
/// <param name="Icon">Optional content shown before the label, such as an <c>SvgGlyph</c>.</param>
/// <param name="Children">The entries a section branches into; null or empty makes the item a leaf.</param>
public sealed record BranchedMenuItem(
    string? Value,
    string Label,
    RenderFragment? Icon = null,
    IReadOnlyList<BranchedMenuItem>? Children = null)
{
    /// <summary>True when the item has children and therefore folds instead of selecting.</summary>
    public bool IsSection => Children is { Count: > 0 };

    /// <summary>The value this item reports: <see cref="Value"/>, or the label when there is none.</summary>
    public string EffectiveValue => string.IsNullOrEmpty(Value) ? Label : Value;
}

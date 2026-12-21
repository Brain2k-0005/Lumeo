namespace Lumeo;

/// <summary>
/// One entry of a <see cref="MarkingMenu"/>. Items are laid out clockwise from the top of the ring in
/// list order (index 0 = 12 o'clock).
/// </summary>
/// <param name="Id">Stable identifier passed back to the consumer (the sector itself is addressed by index).</param>
/// <param name="Label">Visible label under the icon; also the accessible name of the menu item.</param>
/// <param name="Icon">Optional icon rendered above the label (any first-party <see cref="IconSource"/>).</param>
/// <param name="Disabled">A disabled sector is drawn dimmed and can neither be highlighted nor selected.</param>
/// <param name="Children">
/// Optional submenu. When set (non-empty) the sector opens an outer second ring holding these items,
/// clockwise from the top like the root ring (at most 8). Such a sector is not itself selectable; the
/// chosen child is reported through <see cref="MarkingMenu.OnSelect"/>. Children cannot have children
/// of their own (two levels).
/// </param>
public sealed record MarkingMenuItem(string Id, string Label, IconSource? Icon = null, bool Disabled = false,
    IReadOnlyList<MarkingMenuItem>? Children = null);

namespace Lumeo;

/// <summary>
/// One entry of a <see cref="MarkingMenu"/>. Items are laid out clockwise from the top of the ring in
/// list order (index 0 = 12 o'clock).
/// </summary>
/// <param name="Id">Stable identifier passed back to the consumer (the sector itself is addressed by index).</param>
/// <param name="Label">Visible label under the icon; also the accessible name of the menu item.</param>
/// <param name="Icon">Optional icon rendered above the label (any first-party <see cref="IconSource"/>).</param>
/// <param name="Disabled">A disabled sector is drawn dimmed and can neither be highlighted nor selected.</param>
public sealed record MarkingMenuItem(string Id, string Label, IconSource? Icon = null, bool Disabled = false);

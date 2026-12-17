namespace Lumeo;

/// <summary>The few icons the spreadsheet's toolbar needs that the built-in app-chrome set does not have (Lucide shapes, drawn on the 24-pixel grid).</summary>
internal static class SpreadsheetIcons
{
    public static IconSource AlignLeft { get; } = IconSource.Stroke("<path d=\"M21 6H3\" /><path d=\"M15 12H3\" /><path d=\"M17 18H3\" />");
    public static IconSource AlignCenter { get; } = IconSource.Stroke("<path d=\"M21 6H3\" /><path d=\"M17 12H7\" /><path d=\"M19 18H5\" />");
    public static IconSource AlignRight { get; } = IconSource.Stroke("<path d=\"M21 6H3\" /><path d=\"M21 12H9\" /><path d=\"M21 18H7\" />");
    public static IconSource TextColor { get; } = IconSource.Stroke("<path d=\"M4 20h16\" /><path d=\"m6 16 6-12 6 12\" /><path d=\"M8 12h8\" />");
    public static IconSource Fill { get; } = IconSource.Stroke("<path d=\"m19 11-8-8-8.6 8.6a2 2 0 0 0 0 2.8l5.2 5.2c.8.8 2 .8 2.8 0L19 11Z\" /><path d=\"m5 2 5 5\" /><path d=\"M2 13h15\" /><path d=\"M22 20a2 2 0 1 1-4 0c0-1.6 1.7-2.4 2-4 .3 1.6 2 2.4 2 4Z\" />");
}

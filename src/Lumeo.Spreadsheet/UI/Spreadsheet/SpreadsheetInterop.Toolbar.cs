using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace Lumeo;

// The JS calls of the toolbar feature: measuring the toolbar's overflow and reading the value of a palette colour.
internal sealed partial class SpreadsheetInterop
{
    public ValueTask AttachToolbarAsync(ElementReference bar, object dotNetRef) => Void("attachToolbar", bar, dotNetRef);
    public ValueTask DetachToolbarAsync(ElementReference bar) => Void("detachToolbar", bar);

    /// <summary>Puts the spreadsheet in the browser's top layer while full screen is on, so no ancestor can paint over it.</summary>
    public ValueTask SetFullScreenAsync(ElementReference root, bool on) => Void("setFullScreen", root, on);

    /// <summary>The hex value (<c>#rrggbb</c>) a CSS custom property has on the spreadsheet, or <c>null</c> when it cannot be read.</summary>
    public async ValueTask<string?> ResolveColorAsync(ElementReference root, string cssVariable)
    {
        var m = await ModuleAsync();
        if (m is null) return null;
        try { return await m.InvokeAsync<string?>("resolveColor", root, cssVariable); }
        catch (Exception e) when (IsIgnorable(e)) { return null; }
    }
}

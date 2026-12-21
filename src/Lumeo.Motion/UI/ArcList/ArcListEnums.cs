namespace Lumeo;

/// <summary>Where the preview sits next to an <see cref="ArcList{TItem}"/>.</summary>
public enum ArcListPreviewSide
{
    /// <summary>Preview on the left, the list bends on its right. The default.</summary>
    Left,
    /// <summary>Preview on the right, the list bends on its left.</summary>
    Right,
    /// <summary>No preview: the list stands on its own.</summary>
    None,
}

/// <summary>How the preview changes when the active item changes.</summary>
public enum ArcListTransition
{
    /// <summary>Crossfade.</summary>
    Fade,
    /// <summary>Crossfade through a blur. The default.</summary>
    Blur,
    /// <summary>The old preview slides away while the new one slides in.</summary>
    Slide,
}

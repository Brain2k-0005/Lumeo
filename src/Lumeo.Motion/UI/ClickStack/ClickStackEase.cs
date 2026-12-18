namespace Lumeo;

/// <summary>Easing curves for one step of a <see cref="ClickStack{TItem}"/>. All are ease-out except <see cref="Smooth"/> and <see cref="Linear"/>.</summary>
public enum ClickStackEase
{
    /// <summary>Constant speed.</summary>
    Linear,
    /// <summary>Slow start and end.</summary>
    Smooth,
    /// <summary>Gentle ease-out (cubic).</summary>
    Cubic,
    /// <summary>Ease-out (quartic). The default.</summary>
    Quart,
    /// <summary>Strong ease-out (quintic).</summary>
    Quint,
    /// <summary>Very strong ease-out (exponential).</summary>
    Expo,
    /// <summary>Circular ease-out.</summary>
    Circ,
    /// <summary>Ease-out that overshoots slightly before it settles.</summary>
    Back,
}

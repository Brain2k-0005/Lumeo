namespace Lumeo;

/// <summary>Look of the <see cref="CreditCard"/> picture. It is a top-level type because a nested enum cannot share its name with the <c>CardStyle</c> parameter.</summary>
public enum CardStyle
{
    /// <summary>Follows the detected card type: visa blue, mastercard orange, amex green, discover amber, anything else indigo.</summary>
    Auto,
    Dark,
    Light,
    Neon,
    Gold,
    Platinum,
    Rose,
    Ocean,
    Sunset,
    /// <summary>Uses the theme's card colors instead of a fixed palette.</summary>
    Minimal,
    /// <summary>Uses <see cref="CreditCard.CustomCardBackground"/> and <see cref="CreditCard.CustomCardTextColor"/>.</summary>
    Custom,
}

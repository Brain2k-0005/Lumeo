namespace Lumeo;

/// <summary>
/// One customer testimonial, shown by <see cref="TestimonialCard"/>, <see cref="TestimonialGrid"/> and <see cref="TestimonialMarquee"/>.
/// </summary>
/// <param name="Quote">What the customer said. Required.</param>
/// <param name="Author">The customer's name. Required.</param>
/// <param name="Role">The customer's job title, for example "Head of Platform".</param>
/// <param name="Company">The customer's company.</param>
/// <param name="AvatarUrl">Image address of the customer's portrait. When missing (or it fails to load) the initials of <paramref name="Author"/> are shown.</param>
/// <param name="Rating">Star rating from 0 to 5 (halves are drawn). Null hides the stars; values outside the range are clamped.</param>
/// <param name="Url">Optional address of the full story or the customer's profile; the author name becomes a link to it. Only http, https and relative addresses are linked.</param>
public sealed record Testimonial(
    string Quote,
    string Author,
    string? Role = null,
    string? Company = null,
    string? AvatarUrl = null,
    double? Rating = null,
    string? Url = null)
{
    /// <summary>The rating clamped to 0..5 (NaN counts as 0), or null when no rating was given.</summary>
    public double? ClampedRating => Rating is { } r ? (double.IsNaN(r) ? 0 : Math.Clamp(r, 0, 5)) : null;

    /// <summary>Up to two initials of <see cref="Author"/>, upper-cased, used when there is no avatar image.</summary>
    public string Initials
    {
        get
        {
            var parts = (Author ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return string.Empty;
            var first = char.ToUpperInvariant(parts[0][0]).ToString();
            return parts.Length == 1 ? first : first + char.ToUpperInvariant(parts[^1][0]);
        }
    }

    /// <summary>The "Role, Company" line, or null when both are empty.</summary>
    public string? Byline
    {
        get
        {
            var hasRole = !string.IsNullOrWhiteSpace(Role);
            var hasCompany = !string.IsNullOrWhiteSpace(Company);
            if (hasRole && hasCompany) return Role + ", " + Company;
            if (hasRole) return Role;
            return hasCompany ? Company : null;
        }
    }

    internal string? SafeUrl
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Url)) return null;
            var u = Url.Trim();
            if (u[0] == '\\') return null;                                            // browsers read a backslash as a slash
            // Decided before Uri.TryCreate: on Linux and macOS a rooted path parses as an absolute file: URI.
            if (u[0] == '/') return u.Length > 1 && u[1] is '/' or '\\' ? null : u;
            if (Uri.TryCreate(u, UriKind.Absolute, out var abs))
                return abs.Scheme is "http" or "https" ? u : null;
            return u.Contains(':') ? null : u;
        }
    }
}

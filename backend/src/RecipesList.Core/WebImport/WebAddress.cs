using System.Diagnostics.CodeAnalysis;

namespace RecipesList.Core.WebImport;

/// <summary>
/// The form of an address the server may fetch or store as a recipe's source (PROJECT §4.8): absolute http(s), port 80
/// or 443, no credentials, at most <see cref="MaxLength"/> characters. Whether its host is public is decided at connect
/// time by the fetcher (<see cref="IpClassifier"/>).
/// </summary>
public static class WebAddress
{
    public const int MaxLength = 2048;

    /// <summary>The only ports the fetcher connects to.</summary>
    public static readonly IReadOnlySet<int> DefaultPorts = new HashSet<int> { 80, 443 };

    /// <summary>Parses text into an allowed address with the default ports.</summary>
    public static bool TryParse(string? text, [NotNullWhen(true)] out Uri? uri)
    {
        uri = null;
        var trimmed = text?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > MaxLength)
        {
            return false;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var parsed) || !IsAllowed(parsed, DefaultPorts))
        {
            return false;
        }

        uri = parsed;
        return true;
    }

    /// <summary>True when the address has an allowed scheme, port and length, a host, and no credentials.</summary>
    public static bool IsAllowed(Uri uri, IReadOnlySet<int> ports)
    {
        ArgumentNullException.ThrowIfNull(uri);
        ArgumentNullException.ThrowIfNull(ports);
        return uri.IsAbsoluteUri
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            && uri.Host.Length > 0
            && uri.UserInfo.Length == 0
            && ports.Contains(uri.Port)
            && uri.AbsoluteUri.Length <= MaxLength;
    }
}

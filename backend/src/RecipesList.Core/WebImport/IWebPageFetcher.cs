using RecipesList.Core.Common;

namespace RecipesList.Core.WebImport;

/// <summary>A fetched page: the final address after redirects and its text.</summary>
public sealed record FetchedPage(Uri Url, string Html);

/// <summary>
/// Fetches user-supplied addresses from the server. The implementation carries every SSRF guard (PROJECT §4.8);
/// tests replace it, so they never touch the network. Failures are <see cref="WebImportException"/>s carrying only an
/// error code: never an internal address, a response body or an exception text.
/// </summary>
public interface IWebPageFetcher
{
    /// <summary>Fetches an HTML page (5 MB at most).</summary>
    Task<FetchedPage> FetchPageAsync(Uri url, CancellationToken ct);

    /// <summary>Fetches a cover image (10 MB at most) through the same checks.</summary>
    Task<byte[]> FetchImageAsync(Uri url, CancellationToken ct);
}

/// <summary>
/// An import from a web page failed: <c>import_url.invalid</c> (400), <c>import_url.fetch_failed</c> or
/// <c>import_url.no_recipe</c> (422), <c>import_url.too_large</c> (413).
/// </summary>
public sealed class WebImportException(string code) : DomainException(code, code);

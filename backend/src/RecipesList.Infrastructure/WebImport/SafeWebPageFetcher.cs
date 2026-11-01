using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using RecipesList.Core.Common;
using RecipesList.Core.Images;
using RecipesList.Core.WebImport;

namespace RecipesList.Infrastructure.WebImport;

/// <summary>The limits of <see cref="SafeWebPageFetcher"/>. Set in code only, never from configuration; tests widen them to reach a local server.</summary>
public sealed class WebFetchOptions
{
    public const long DefaultMaxPageBytes = 5L * 1024 * 1024;

    /// <summary>Ports the fetcher connects to.</summary>
    public IReadOnlySet<int> AllowedPorts { get; init; } = WebAddress.DefaultPorts;

    /// <summary>The check applied to literal addresses and to every address a host name resolves to.</summary>
    public Func<IPAddress, bool> IsAllowedAddress { get; init; } = IpClassifier.IsPublic;

    /// <summary>The budget of one fetch, redirects and body included.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(10);

    public int MaxRedirects { get; init; } = 3;

    public long MaxPageBytes { get; init; } = DefaultMaxPageBytes;

    public long MaxImageBytes { get; init; } = ImageLimits.MaxUploadBytes;
}

/// <summary>
/// The real fetcher of user-supplied addresses, written against SSRF (PROJECT §4.8). The address is checked at connect
/// time: <see cref="ConnectAsync"/> resolves the name itself, refuses the host if any address isn't public, and connects to the
/// address it checked, so a name can't resolve differently between check and use (DNS rebinding). Redirects are
/// followed by hand and validated again. No cookies, no proxy, a capped body, an overall timeout.
/// </summary>
public sealed partial class SafeWebPageFetcher : IWebPageFetcher, IDisposable
{
    private const string UserAgent = "Przepisnik-RecipeImport/1.0";
    private const int CharsetSniffBytes = 4096;

    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan PooledConnectionLifetime = TimeSpan.FromMinutes(1);

    private readonly WebFetchOptions _options;
    private readonly HttpClient _client;

    static SafeWebPageFetcher() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public SafeWebPageFetcher(WebFetchOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            UseProxy = false,
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = ConnectTimeout,
            PooledConnectionLifetime = PooledConnectionLifetime,
            ConnectCallback = ConnectAsync,
        };
        _client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
    }

    /// <inheritdoc />
    public async Task<FetchedPage> FetchPageAsync(Uri url, CancellationToken ct)
    {
        var response = await GetAsync(url, "text/html,application/xhtml+xml", _options.MaxPageBytes, ct);
        return new FetchedPage(response.Url, Decode(response.Body, response.Charset));
    }

    /// <inheritdoc />
    public async Task<byte[]> FetchImageAsync(Uri url, CancellationToken ct) =>
        (await GetAsync(url, "image/*", _options.MaxImageBytes, ct)).Body;

    /// <inheritdoc />
    public void Dispose() => _client.Dispose();

    private static WebImportException Blocked() => new(ErrorCodes.ImportUrlInvalid);

    private static WebImportException Failed() => new(ErrorCodes.ImportUrlFetchFailed);

    private static bool CameFromBlockedAddress(Exception e)
    {
        for (Exception? inner = e; inner is not null; inner = inner.InnerException)
        {
            if (inner is WebImportException)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsRedirect(HttpStatusCode status) => status is
        HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther
        or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;

    private static async Task<byte[]> ReadCappedAsync(HttpResponseMessage response, long max, CancellationToken ct)
    {
        if (response.Content.Headers.ContentLength > max)
        {
            throw new WebImportException(ErrorCodes.ImportUrlTooLarge);
        }

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct)) > 0)
        {
            // Counted after decompression, so a compressed bomb stops here too.
            if (buffer.Length + read > max)
            {
                throw new WebImportException(ErrorCodes.ImportUrlTooLarge);
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    // The header's charset, then a <meta> one near the start of the page, then UTF-8.
    private static string Decode(byte[] body, string? headerCharset)
    {
        var sniffed = Encoding.Latin1.GetString(body, 0, Math.Min(body.Length, CharsetSniffBytes));
        var meta = MetaCharsetPattern().Match(sniffed);
        var encoding = EncodingOf(headerCharset) ?? (meta.Success ? EncodingOf(meta.Groups[1].Value) : null) ?? Encoding.UTF8;
        return encoding.GetString(body);
    }

    private static Encoding? EncodingOf(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        try
        {
            return Encoding.GetEncoding(name.Trim().Trim('"', '\''));
        }
        catch (ArgumentException)
        {
            return null;
        }
        catch (NotSupportedException)
        {
            // UTF-7 is named but disabled.
            return null;
        }
    }

    [GeneratedRegex(@"<meta[^>]{0,200}charset=[""']?([\w-]{1,40})", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex MetaCharsetPattern();

    private void EnsureAllowed(Uri url)
    {
        if (!WebAddress.IsAllowed(url, _options.AllowedPorts))
        {
            throw Blocked();
        }

        if (url.HostNameType is UriHostNameType.IPv4 or UriHostNameType.IPv6
            && IPAddress.TryParse(url.Host, out var literal)
            && !_options.IsAllowedAddress(literal))
        {
            throw Blocked();
        }
    }

    private async Task<FetchedBody> GetAsync(Uri url, string accept, long maxBytes, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(_options.Timeout);
        try
        {
            return await FollowAsync(url, accept, maxBytes, timeout.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw Failed();
        }
        catch (HttpRequestException e)
        {
            throw CameFromBlockedAddress(e) ? Blocked() : Failed();
        }
        catch (IOException)
        {
            throw Failed();
        }
        catch (InvalidDataException)
        {
            // A compressed body that doesn't decompress.
            throw Failed();
        }
        catch (InvalidOperationException)
        {
            // A response HttpClient can't make sense of.
            throw Failed();
        }
    }

    private async Task<FetchedBody> FollowAsync(Uri url, string accept, long maxBytes, CancellationToken ct)
    {
        var current = url;
        for (var hop = 0; ; hop++)
        {
            EnsureAllowed(current);

            using var request = new HttpRequestMessage(HttpMethod.Get, current);
            request.Headers.UserAgent.ParseAdd(UserAgent);
            request.Headers.Accept.ParseAdd(accept);

            using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (IsRedirect(response.StatusCode))
            {
                if (hop >= _options.MaxRedirects || response.Headers.Location is not { } location)
                {
                    throw Failed();
                }

                if (!Uri.TryCreate(current, location, out var next))
                {
                    throw Blocked();
                }

                current = next;
                continue;
            }

            if (!response.IsSuccessStatusCode)
            {
                throw Failed();
            }

            var body = await ReadCappedAsync(response, maxBytes, ct);
            return new FetchedBody(current, body, CharsetOf(response.Content.Headers.ContentType));
        }
    }

    private static string? CharsetOf(MediaTypeHeaderValue? contentType) => contentType?.CharSet;

    private async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken ct)
    {
        var host = context.DnsEndPoint.Host;
        var addresses = IPAddress.TryParse(host, out var literal)
            ? [literal]
            : await Dns.GetHostAddressesAsync(host, ct);

        // All of them: one private answer next to a public one is how a rebinding host hides.
        if (addresses.Length == 0 || !addresses.All(_options.IsAllowedAddress))
        {
            throw Blocked();
        }

        SocketException? last = null;
        foreach (var address in addresses)
        {
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(new IPEndPoint(address, context.DnsEndPoint.Port), ct);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (SocketException e)
            {
                socket.Dispose();
                last = e;
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }

        throw last ?? new SocketException((int)SocketError.HostNotFound);
    }

    private sealed record FetchedBody(Uri Url, byte[] Body, string? Charset);
}

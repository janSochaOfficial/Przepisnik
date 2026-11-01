using System.Net;
using System.Net.Sockets;
using System.Text;
using RecipesList.Core.Common;
using RecipesList.Core.WebImport;
using RecipesList.Infrastructure.WebImport;

namespace RecipesList.IntegrationTests.WebImport;

/// <summary>
/// The real fetcher against servers on the loopback interface; nothing here leaves the machine. The fetcher refuses
/// loopback by default, so to get a first hop that answers, a test allows only 127.0.0.2 (and the server's port).
/// </summary>
public sealed class SafeWebPageFetcherTests
{
    private static readonly IPAddress AllowedLoopback = IPAddress.Parse("127.0.0.2");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static SafeWebPageFetcher Fetcher(params LocalServer[] servers) => new(new WebFetchOptions
    {
        AllowedPorts = servers.Select(s => s.Port).ToHashSet(),
        IsAllowedAddress = a => a.Equals(AllowedLoopback) || IpClassifier.IsPublic(a),
    });

    private static async Task ShouldFailWith(Func<Task> fetch, string code)
    {
        var e = await Should.ThrowAsync<WebImportException>(fetch);
        e.Code.ShouldBe(code);
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("127.0.0.2")]
    [InlineData("localhost")]
    [InlineData("[::1]")]
    public async Task Default_options_refuse_a_local_server_and_never_reach_it(string host)
    {
        using var server = new LocalServer(IPAddress.Loopback);
        server.Respond = _ => LocalServer.Html("x");
        using var fetcher = new SafeWebPageFetcher(new WebFetchOptions());

        // The port alone is refused here, whatever the address.
        await ShouldFailWith(() => fetcher.FetchPageAsync(new Uri($"http://{host}:{server.Port}/"), Ct), ErrorCodes.ImportUrlInvalid);
        server.Hits.ShouldBe(0);
    }

    [Theory]
    [InlineData("http://127.0.0.1/")]
    [InlineData("http://localhost/")]
    [InlineData("http://[::1]/")]
    [InlineData("http://[::ffff:127.0.0.1]/")]
    [InlineData("http://169.254.169.254/latest/meta-data/")]
    [InlineData("http://10.0.0.1/")]
    [InlineData("http://0.0.0.0/")]
    [InlineData("http://2130706433/")] // 127.0.0.1 as one number
    [InlineData("http://0177.0.0.1/")] // and in octal
    public async Task Default_options_refuse_blocked_targets_on_an_allowed_port(string url)
    {
        using var fetcher = new SafeWebPageFetcher(new WebFetchOptions());
        await ShouldFailWith(() => fetcher.FetchPageAsync(new Uri(url), Ct), ErrorCodes.ImportUrlInvalid);
    }

    [Fact]
    public async Task The_address_check_is_what_refuses_a_literal_and_a_name_when_the_port_is_allowed()
    {
        using var server = new LocalServer(IPAddress.Loopback);
        server.Respond = _ => LocalServer.Html("x");
        using var fetcher = Fetcher(server);

        await ShouldFailWith(() => fetcher.FetchPageAsync(new Uri($"http://127.0.0.1:{server.Port}/"), Ct), ErrorCodes.ImportUrlInvalid);
        await ShouldFailWith(() => fetcher.FetchPageAsync(new Uri($"http://localhost:{server.Port}/"), Ct), ErrorCodes.ImportUrlInvalid);
        server.Hits.ShouldBe(0);
    }

    [Fact]
    public async Task Refuses_a_redirect_to_a_private_address_and_never_reaches_it()
    {
        using var target = new LocalServer(IPAddress.Loopback);
        target.Respond = _ => LocalServer.Html("secret");
        using var entry = new LocalServer(AllowedLoopback);
        entry.Respond = _ => LocalServer.Redirect($"http://127.0.0.1:{target.Port}/admin");
        using var fetcher = Fetcher(entry, target);

        await ShouldFailWith(() => fetcher.FetchPageAsync(entry.Url, Ct), ErrorCodes.ImportUrlInvalid);
        entry.Hits.ShouldBe(1);
        target.Hits.ShouldBe(0);
    }

    [Fact]
    public async Task Refuses_a_redirect_to_a_name_that_resolves_to_loopback()
    {
        using var target = new LocalServer(IPAddress.Loopback);
        target.Respond = _ => LocalServer.Html("secret");
        using var entry = new LocalServer(AllowedLoopback);
        entry.Respond = _ => LocalServer.Redirect($"http://localhost:{target.Port}/admin");
        using var fetcher = Fetcher(entry, target);

        await ShouldFailWith(() => fetcher.FetchPageAsync(entry.Url, Ct), ErrorCodes.ImportUrlInvalid);
        target.Hits.ShouldBe(0);
    }

    [Theory]
    [InlineData("ftp://127.0.0.2/x")]
    [InlineData("file:///etc/passwd")]
    public async Task Refuses_a_redirect_to_another_scheme(string location)
    {
        using var entry = new LocalServer(AllowedLoopback);
        entry.Respond = _ => LocalServer.Redirect(location);
        using var fetcher = Fetcher(entry);

        await ShouldFailWith(() => fetcher.FetchPageAsync(entry.Url, Ct), ErrorCodes.ImportUrlInvalid);
    }

    [Fact]
    public async Task Refuses_a_redirect_to_a_port_that_is_not_allowed()
    {
        using var other = new LocalServer(AllowedLoopback);
        other.Respond = _ => LocalServer.Html("x");
        using var entry = new LocalServer(AllowedLoopback);
        entry.Respond = _ => LocalServer.Redirect($"http://127.0.0.2:{other.Port}/");
        using var fetcher = Fetcher(entry);

        await ShouldFailWith(() => fetcher.FetchPageAsync(entry.Url, Ct), ErrorCodes.ImportUrlInvalid);
        other.Hits.ShouldBe(0);
    }

    [Fact]
    public async Task Follows_at_most_three_redirects_and_reports_the_final_address()
    {
        using var server = new LocalServer(AllowedLoopback);
        server.Respond = request => request switch
        {
            "/" => LocalServer.Redirect("/1"),
            "/1" => LocalServer.Redirect("/2"),
            "/2" => LocalServer.Redirect("/3"),
            "/3" => LocalServer.Html("end"),
            _ => LocalServer.Redirect("/" + request),
        };
        using var fetcher = Fetcher(server);

        var page = await fetcher.FetchPageAsync(server.Url, Ct);
        page.Url.AbsolutePath.ShouldBe("/3");
        page.Html.ShouldBe("end");
    }

    [Fact]
    public async Task A_fourth_redirect_fails()
    {
        using var server = new LocalServer(AllowedLoopback);
        var n = 0;
        server.Respond = _ => LocalServer.Redirect($"/{Interlocked.Increment(ref n)}");
        using var fetcher = Fetcher(server);

        await ShouldFailWith(() => fetcher.FetchPageAsync(server.Url, Ct), ErrorCodes.ImportUrlFetchFailed);
        server.Hits.ShouldBe(4);
    }

    [Fact]
    public async Task A_page_over_the_limit_is_too_large_with_and_without_a_content_length()
    {
        using var server = new LocalServer(AllowedLoopback);
        server.Respond = request => request == "/declared"
            ? Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 99999\r\nConnection: close\r\n\r\n")
            : Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nConnection: close\r\n\r\n" + new string('x', 2000));
        using var fetcher = new SafeWebPageFetcher(new WebFetchOptions
        {
            AllowedPorts = new HashSet<int> { server.Port },
            IsAllowedAddress = a => a.Equals(AllowedLoopback),
            MaxPageBytes = 1000,
        });

        await ShouldFailWith(() => fetcher.FetchPageAsync(new Uri(server.Url, "/declared"), Ct), ErrorCodes.ImportUrlTooLarge);
        await ShouldFailWith(() => fetcher.FetchPageAsync(new Uri(server.Url, "/streamed"), Ct), ErrorCodes.ImportUrlTooLarge);
    }

    [Fact]
    public async Task An_error_status_fails_without_echoing_the_body()
    {
        using var server = new LocalServer(AllowedLoopback);
        server.Respond = _ => Encoding.ASCII.GetBytes("HTTP/1.1 500 Oops\r\nContent-Length: 6\r\nConnection: close\r\n\r\nsecret");
        using var fetcher = Fetcher(server);

        var e = await Should.ThrowAsync<WebImportException>(() => fetcher.FetchPageAsync(server.Url, Ct));
        e.Code.ShouldBe(ErrorCodes.ImportUrlFetchFailed);
        e.Message.ShouldNotContain("secret");
        e.Message.ShouldNotContain("127.0.0.2");
    }

    [Fact]
    public async Task A_server_that_never_answers_runs_into_the_timeout()
    {
        using var server = new LocalServer(AllowedLoopback);
        server.Hang = true;
        using var fetcher = new SafeWebPageFetcher(new WebFetchOptions
        {
            AllowedPorts = new HashSet<int> { server.Port },
            IsAllowedAddress = a => a.Equals(AllowedLoopback),
            Timeout = TimeSpan.FromMilliseconds(300),
        });

        await ShouldFailWith(() => fetcher.FetchPageAsync(server.Url, Ct), ErrorCodes.ImportUrlFetchFailed);
    }

    [Fact]
    public async Task Sends_an_identifying_user_agent_and_no_cookie()
    {
        using var server = new LocalServer(AllowedLoopback);
        server.Respond = _ => LocalServer.Html("x");
        using var fetcher = Fetcher(server);

        await fetcher.FetchPageAsync(server.Url, Ct);

        server.LastRequestHeaders.ShouldContain("User-Agent: Przepisnik-RecipeImport/1.0");
        server.LastRequestHeaders.ShouldNotContain("Cookie", Case.Insensitive);
    }

    [Fact]
    public async Task Decodes_the_page_with_the_declared_charset()
    {
        using var server = new LocalServer(AllowedLoopback);
        var body = Encoding.Latin1.GetBytes("<meta charset=\"iso-8859-2\">") // ł in ISO-8859-2 is 0xB3
            .Concat(new byte[] { 0xB3 })
            .ToArray();
        server.Respond = _ => LocalServer.Raw(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nConnection: close\r\n\r\n"), body);
        using var fetcher = Fetcher(server);

        (await fetcher.FetchPageAsync(server.Url, Ct)).Html.ShouldEndWith("ł");
    }

    [Theory]
    [InlineData("utf-7")] // known to .NET, refused with NotSupportedException
    [InlineData("no-such-charset")]
    public async Task A_charset_that_cannot_be_used_falls_back_to_utf8(string charset)
    {
        using var server = new LocalServer(AllowedLoopback);
        server.Respond = _ => LocalServer.Raw(
            Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: text/html; charset={charset}\r\nConnection: close\r\n\r\n"),
            Encoding.UTF8.GetBytes("łyżka"));
        using var fetcher = Fetcher(server);

        (await fetcher.FetchPageAsync(server.Url, Ct)).Html.ShouldBe("łyżka");
    }

    [Fact]
    public async Task A_broken_compressed_body_fails_with_the_code_only()
    {
        using var server = new LocalServer(AllowedLoopback);
        server.Respond = _ => LocalServer.Raw(
            Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nContent-Encoding: gzip\r\nConnection: close\r\n\r\n"),
            Encoding.ASCII.GetBytes("this is not gzip at all, not even close"));
        using var fetcher = Fetcher(server);

        await ShouldFailWith(() => fetcher.FetchPageAsync(server.Url, Ct), ErrorCodes.ImportUrlFetchFailed);
    }

    [Fact]
    public async Task Fetches_an_image_through_the_same_checks()
    {
        using var target = new LocalServer(IPAddress.Loopback);
        target.Respond = _ => LocalServer.Html("x");
        using var entry = new LocalServer(AllowedLoopback);
        entry.Respond = request => request == "/ok"
            ? LocalServer.Html("img")
            : LocalServer.Redirect($"http://127.0.0.1:{target.Port}/");
        using var fetcher = Fetcher(entry, target);

        (await fetcher.FetchImageAsync(new Uri(entry.Url, "/ok"), Ct)).Length.ShouldBe(3);
        await ShouldFailWith(() => fetcher.FetchImageAsync(entry.Url, Ct), ErrorCodes.ImportUrlInvalid);
        target.Hits.ShouldBe(0);
    }
}

/// <summary>A minimal HTTP server on a loopback address. It closes the connection after each response.</summary>
internal sealed class LocalServer : IDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _stop = new();
    private int _hits;

    public LocalServer(IPAddress address)
    {
        _listener = new TcpListener(address, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        Url = new Uri($"http://{address}:{Port}/");
        _ = Task.Run(AcceptAsync);
    }

    public int Port { get; }

    public Uri Url { get; }

    public int Hits => Volatile.Read(ref _hits);

    public bool Hang { get; set; }

    public string LastRequestHeaders { get; private set; } = "";

    /// <summary>The raw response to a request path.</summary>
    public Func<string, byte[]> Respond { get; set; } = _ => Html("");

    public static byte[] Html(string body)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        return Raw(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n"), bytes);
    }

    public static byte[] Redirect(string location) =>
        Encoding.ASCII.GetBytes($"HTTP/1.1 302 Found\r\nLocation: {location}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");

    public static byte[] Raw(byte[] head, byte[] body) => [.. head, .. body];

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Stop();
        _stop.Dispose();
    }

    private async Task AcceptAsync()
    {
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                _ = Task.Run(() => ServeAsync(client));
            }
        }
        catch (OperationCanceledException)
        {
            // Stopped.
        }
        catch (ObjectDisposedException)
        {
            // Stopped.
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                var stream = client.GetStream();
                var buffer = new byte[8192];
                var text = new StringBuilder();
                while (!text.ToString().Contains("\r\n\r\n", StringComparison.Ordinal))
                {
                    var read = await stream.ReadAsync(buffer, _stop.Token);
                    if (read == 0)
                    {
                        return;
                    }

                    text.Append(Encoding.ASCII.GetString(buffer, 0, read));
                }

                Interlocked.Increment(ref _hits);
                var request = text.ToString();
                LastRequestHeaders = request;
                if (Hang)
                {
                    await Task.Delay(Timeout.Infinite, _stop.Token);
                    return;
                }

                var path = request.Split(' ')[1];
                await stream.WriteAsync(Respond(path), _stop.Token);
            }
            catch (OperationCanceledException)
            {
                // Stopped.
            }
            catch (IOException)
            {
                // The client went away, which is what a refusing fetcher does.
            }
            catch (ObjectDisposedException)
            {
                // Stopped.
            }
        }
    }
}

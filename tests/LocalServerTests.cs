using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace Performance4Signer.Tests;

public sealed class LocalServerTests : IAsyncLifetime
{
    private const string Site = "https://firma.sharepoint.com";

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Now.UtcTicks;
    }

    private readonly X509Certificate2 _certificate = TestData.Ec();
    private readonly Clock _clock = new();
    private readonly HttpClient _http = new();
    private readonly List<ApprovalRequest> _asked = [];
    private Approve _user;
    private Func<X509Certificate2, byte[], byte[]> _sign = Certificates.Sign;
    private LocalServer _server = null!;

    public LocalServerTests() => _user = (_, _) => Task.FromResult<Approval?>(new(_certificate));

    public async ValueTask InitializeAsync()
    {
        _server = new LocalServer((r, c) => { _asked.Add(r); return _user(r, c); }, site => site == "https://blocked.cz", _clock, (c, d) => _sign(c, d));
        await _server.StartAsync(0);
    }

    public async ValueTask DisposeAsync()
    {
        _http.Dispose();
        await _server.DisposeAsync();
    }

    private async Task<(HttpStatusCode Status, JsonElement Body, HttpResponseMessage Response)> Send(
        HttpMethod method, string path, object? body = null, string? origin = Site, string? host = null)
    {
        var request = new HttpRequestMessage(method, $"http://127.0.0.1:{_server.Port}/v1{path}");
        if (origin is not null) request.Headers.Add("Origin", origin);
        if (host is not null) request.Headers.Host = host;
        if (body is not null) request.Content = JsonContent.Create(body);
        var response = await _http.SendAsync(request, TestContext.Current.CancellationToken);
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        return (response.StatusCode, text.Length > 0 && text[0] == '{' ? JsonSerializer.Deserialize<JsonElement>(text) : default, response);
    }

    private async Task<string> Open(int documents = 1) =>
        (await Send(HttpMethod.Post, "/sessions", new { documents = Enumerable.Range(1, documents).Select(i => $"{i}.pdf") }))
        .Body.GetProperty("sessionId").GetString()!;

    private Task<(HttpStatusCode Status, JsonElement Body, HttpResponseMessage Response)> Sign(string id, byte[]? data = null, string origin = Site) =>
        Send(HttpMethod.Post, $"/sessions/{id}/sign", new { data = Convert.ToHexString(data ?? TestData.Attributes(_certificate)) }, origin);

    private static string? Code(JsonElement body) => body.GetProperty("code").GetString();

    [Theory]
    [InlineData(null, null)]
    [InlineData("null", null)]
    [InlineData("http://firma.cz", null)]
    [InlineData("https://firma.cz/", null)]
    [InlineData(Site, "evil.example")]
    public async Task Request_without_a_proper_site_or_host_is_refused(string? origin, string? host)
    {
        var (status, _, response) = await Send(HttpMethod.Get, "/status", origin: origin, host: host);
        Assert.Equal(HttpStatusCode.Forbidden, status);
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task Preflight_allows_the_asking_site_only()
    {
        var (status, _, response) = await Send(HttpMethod.Options, "/sessions");
        Assert.Equal(HttpStatusCode.NoContent, status);
        Assert.Equal(Site, response.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Equal("true", response.Headers.GetValues("Access-Control-Allow-Private-Network").Single());
    }

    [Fact]
    public async Task Body_without_json_content_type_is_refused_so_a_preflight_cannot_be_skipped()
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{_server.Port}/v1/sessions")
        {
            Content = new StringContent("""{"documents":["a.pdf"]}""", null, "text/plain"),
        };
        request.Headers.Add("Origin", Site);
        var response = await _http.SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        Assert.Empty(_asked);
    }

    [Fact]
    public async Task Update_waits_for_the_window_and_the_whole_batch()
    {
        Assert.False(_server.IsBusy);
        var busyDuringWindow = false;
        _user = (_, _) => { busyDuringWindow = _server.IsBusy; return Task.FromResult<Approval?>(new(_certificate)); };
        var id = await Open(documents: 2);
        Assert.True(busyDuringWindow);
        await Sign(id);
        Assert.True(_server.IsBusy);
        await Sign(id);
        Assert.False(_server.IsBusy);

        await Open();
        _clock.Now += LocalServer.SessionLifetime;
        Assert.False(_server.IsBusy);
    }

    [Fact]
    public async Task Confirmed_batch_gives_one_signature_per_document()
    {
        var id = await Open(documents: 2);
        for (var i = 0; i < 2; i++)
        {
            var (status, body, _) = await Sign(id);
            Assert.Equal(HttpStatusCode.OK, status);
            Assert.True(_certificate.GetECDsaPublicKey()!.VerifyData(TestData.Attributes(_certificate),
                Convert.FromHexString(body.GetProperty("signature").GetString()!), HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence));
        }
        Assert.Equal("SESSION_EXPIRED", Code((await Sign(id)).Body));
        Assert.Single(_asked);
    }

    [Fact]
    public async Task Parallel_requests_do_not_get_more_signatures_than_confirmed()
    {
        var id = await Open(documents: 2);
        var results = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => Sign(id)));
        Assert.Equal(2, results.Count(r => r.Status == HttpStatusCode.OK));
    }

    [Fact]
    public async Task Session_is_useless_to_another_site_after_time_and_after_close()
    {
        var id = await Open();
        Assert.Equal("SESSION_EXPIRED", Code((await Sign(id, origin: "https://jiny.cz")).Body));
        await Send(HttpMethod.Delete, $"/sessions/{id}", origin: "https://jiny.cz");
        Assert.Equal(HttpStatusCode.OK, (await Sign(id)).Status);

        id = await Open();
        _clock.Now += TimeSpan.FromMinutes(11);
        Assert.Equal("SESSION_EXPIRED", Code((await Sign(id)).Body));

        id = await Open();
        await Send(HttpMethod.Delete, $"/sessions/{id}");
        Assert.Equal("SESSION_EXPIRED", Code((await Sign(id)).Body));
    }

    [Fact]
    public async Task Every_signature_gives_a_long_batch_more_time()
    {
        var id = await Open(documents: 4);
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await Sign(id)).Status);
            _clock.Now += TimeSpan.FromMinutes(9);
        }
        _clock.Now += TimeSpan.FromMinutes(2);
        Assert.Equal("SESSION_EXPIRED", Code((await Sign(id)).Body));
    }

    [Fact]
    public async Task Anything_but_a_document_signature_is_rejected()
    {
        var id = await Open();
        Assert.Equal("DATA_REJECTED", Code((await Sign(id, new byte[32])).Body));
        Assert.Equal("CANCELLED", Code((await Sign(id)).Body));
    }

    [Theory]
    [InlineData(unchecked((int)0x8010006E), "CANCELLED")]
    [InlineData(-128, "CANCELLED")]
    [InlineData(unchecked((int)0x8010006C), "PIN_FAILED")]
    [InlineData(unchecked((int)0x80100069), "CERT_UNAVAILABLE")]
    [InlineData(unchecked((int)0x80090008), "ALGORITHM_UNSUPPORTED")]
    [InlineData(1, "SIGN_FAILED")]
    public async Task System_errors_become_codes_and_end_the_session(int error, string code)
    {
        var approval = new Approval(_certificate);
        _user = (_, _) => Task.FromResult<Approval?>(approval);
        _sign = (_, _) => throw new CryptographicException(error);
        Assert.Equal(code, Code((await Sign(await Open())).Body));
        Assert.True(approval.Ended);
    }

    [Fact]
    public async Task Cancel_during_a_signature_does_not_give_it_out()
    {
        var approval = new Approval(_certificate);
        _user = (_, _) => Task.FromResult<Approval?>(approval);
        _sign = (c, d) => { approval.End(); return Certificates.Sign(c, d); };
        Assert.Equal("CANCELLED", Code((await Sign(await Open())).Body));
    }

    [Fact]
    public async Task Refused_site_has_to_wait_and_is_marked_as_repeated()
    {
        object body = new { documents = new[] { "a.pdf" } };
        _user = (_, _) => Task.FromResult<Approval?>(null);
        await Send(HttpMethod.Post, "/sessions", body);
        Assert.Equal("BUSY", Code((await Send(HttpMethod.Post, "/sessions", body)).Body));
        Assert.Equal("BUSY", Code((await Send(HttpMethod.Post, "/sessions", body, "https://jiny.cz")).Body));
        _clock.Now += TimeSpan.FromSeconds(3);
        await Send(HttpMethod.Post, "/sessions", body, "https://jiny.cz");
        _clock.Now += TimeSpan.FromSeconds(3);
        await Send(HttpMethod.Post, "/sessions", body);
        Assert.Equal([false, false, true], _asked.Select(r => r.Repeated));
    }

    [Fact]
    public async Task Leaving_the_page_is_not_a_refusal()
    {
        var closed = new TaskCompletionSource();
        _user = async (_, gone) =>
        {
            var left = new TaskCompletionSource();
            gone.Register(left.SetResult);
            await left.Task;
            closed.SetResult();
            return null;
        };
        using var browser = new CancellationTokenSource();
        var request = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{_server.Port}/v1/sessions") { Content = JsonContent.Create(new { documents = new[] { "a.pdf" } }) };
        request.Headers.Add("Origin", Site);
        var sent = _http.SendAsync(request, browser.Token);
        while (_asked.Count == 0) await Task.Delay(5, TestContext.Current.CancellationToken);
        browser.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sent);
        await closed.Task;
        _user = (_, _) => Task.FromResult<Approval?>(new(_certificate));
        for (var i = 0; i < 200 && _asked.Count < 2; i++)
        {
            _clock.Now += TimeSpan.FromSeconds(3);
            await Send(HttpMethod.Post, "/sessions", new { documents = new[] { "a.pdf" } });
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
        Assert.False(_asked[1].Repeated);
    }

    [Fact]
    public async Task Expired_session_ends_its_approval()
    {
        var first = new Approval(_certificate);
        _user = (_, _) => Task.FromResult<Approval?>(first);
        await Open();
        _clock.Now += TimeSpan.FromMinutes(11);
        _user = (_, _) => Task.FromResult<Approval?>(new(_certificate));
        await Open();
        Assert.True(first.Ended);
    }

    [Fact]
    public async Task Unexpected_error_of_a_driver_is_reported_to_the_site()
    {
        _sign = (_, _) => throw new InvalidOperationException();
        var approval = new Approval(_certificate);
        _user = (_, _) => Task.FromResult<Approval?>(approval);
        var (_, body, response) = await Sign(await Open());
        Assert.True(approval.Ended);
        Assert.Equal("SIGN_FAILED", Code(body));
        Assert.True(response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task Approval_ends_when_the_site_leaves_just_as_the_user_confirms()
    {
        var approval = new Approval(_certificate);
        var left = new TaskCompletionSource();
        _user = async (_, gone) =>
        {
            gone.Register(left.SetResult);
            await left.Task;
            return approval;
        };
        using var browser = new CancellationTokenSource();
        var request = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{_server.Port}/v1/sessions") { Content = JsonContent.Create(new { documents = new[] { "a.pdf" } }) };
        request.Headers.Add("Origin", Site);
        var sent = _http.SendAsync(request, browser.Token);
        while (_asked.Count == 0) await Task.Delay(5, TestContext.Current.CancellationToken);
        browser.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sent);
        for (var i = 0; i < 200 && !approval.Ended; i++) await Task.Delay(10, TestContext.Current.CancellationToken);
        Assert.True(approval.Ended);
    }

    [Fact]
    public async Task Environment_cannot_open_another_listener()
    {
        Environment.SetEnvironmentVariable("Kestrel__Endpoints__X__Url", "http://127.0.0.1:0");
        Environment.SetEnvironmentVariable("ASPNETCORE_URLS", "http://127.0.0.1:0");
        try
        {
            await using var server = new LocalServer(_user, _ => false);
            await server.StartAsync(0);
            Assert.Single(server.Addresses);
        }
        finally
        {
            Environment.SetEnvironmentVariable("Kestrel__Endpoints__X__Url", null);
            Environment.SetEnvironmentVariable("ASPNETCORE_URLS", null);
        }
    }

    [Fact]
    public async Task Refusal_reveals_nothing()
    {
        _user = (_, _) => Task.FromResult<Approval?>(null);
        var (status, body, _) = await Send(HttpMethod.Post, "/sessions", new { documents = new[] { "a.pdf" } });
        Assert.Equal(HttpStatusCode.Forbidden, status);
        Assert.Equal("CANCELLED", Code(body));
        Assert.Single(body.EnumerateObject());
    }

    [Fact]
    public async Task Blocked_site_does_not_bother_the_user()
    {
        var (_, body, _) = await Send(HttpMethod.Post, "/sessions", new { documents = new[] { "a.pdf" } }, "https://blocked.cz");
        Assert.Equal("ORIGIN_DENIED", Code(body));
        Assert.Empty(_asked);
    }

    [Fact]
    public async Task Second_request_waits_for_nobody_while_a_window_is_open()
    {
        var answer = new TaskCompletionSource<Approval?>();
        _user = (_, _) => answer.Task;
        var first = Send(HttpMethod.Post, "/sessions", new { documents = new[] { "a.pdf" } });
        while (_asked.Count == 0) await Task.Delay(5, TestContext.Current.CancellationToken);
        Assert.Equal("BUSY", Code((await Send(HttpMethod.Post, "/sessions", new { documents = new[] { "b.pdf" } })).Body));
        answer.SetResult(new(_certificate));
        Assert.Equal(HttpStatusCode.OK, (await first).Status);
    }

    [Fact]
    public async Task Window_follows_progress_and_its_cancel_stops_further_signatures()
    {
        var approval = new Approval(_certificate);
        _user = (_, _) => Task.FromResult<Approval?>(approval);
        var id = await Open(documents: 3);
        await Sign(id);
        Assert.Equal(1, approval.Signed);
        Assert.False(approval.Ended);
        approval.End();
        Assert.Equal("CANCELLED", Code((await Sign(id)).Body));
        Assert.Equal(1, approval.Signed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Approval_ends_after_the_last_signature_or_when_the_site_closes(bool sign)
    {
        var approval = new Approval(_certificate);
        _user = (_, _) => Task.FromResult<Approval?>(approval);
        var id = await Open();
        if (sign) await Sign(id);
        else await Send(HttpMethod.Delete, $"/sessions/{id}");
        Assert.True(approval.Ended);
    }

    [Fact]
    public async Task Document_names_are_required_and_cleaned()
    {
        Assert.Equal("BAD_REQUEST", Code((await Send(HttpMethod.Post, "/sessions", new { documents = Array.Empty<string>() })).Body));
        Assert.Equal("BAD_REQUEST", Code((await Send(HttpMethod.Post, "/sessions", new { documents = new[] { "\n" } })).Body));
        await Send(HttpMethod.Post, "/sessions", new { documents = new[] { "fak\u2028tura\u202Efdp.exe\n" } });
        Assert.Equal("fakturafdp.exe", _asked.Single().Documents.Single());
    }
}

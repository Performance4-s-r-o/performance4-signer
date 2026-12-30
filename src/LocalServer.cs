using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Performance4Signer;

/// <param name="Repeated">The user has just refused this site and it asks again.</param>
public sealed record ApprovalRequest(string Origin, IReadOnlyList<string> Documents, bool Repeated = false);

/// <summary>Asks the user in the app's own window; null means they refused.</summary>
public delegate Task<Approval?> Approve(ApprovalRequest request, CancellationToken cancelled);

/// <summary>
/// HTTP on 127.0.0.1 for websites. A site learns no certificate and gets no signature until the
/// user confirms in the app's window; the confirmation covers one site, one certificate and as
/// many signatures as there are documents.
/// </summary>
public sealed class LocalServer(Approve approve, Func<string, bool> isBlocked, TimeProvider? clock = null,
    Func<X509Certificate2, byte[], byte[]>? sign = null) : IAsyncDisposable
{
    public const int DefaultPort = 31447;
    public const int Protocol = 1;
    private const int MaxDocuments = 500;
    /// <summary>Counted from the confirmation and again from every signature, so that a long batch can finish.</summary>
    public static readonly TimeSpan SessionLifetime = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan PauseAfterRefusal = TimeSpan.FromSeconds(2);

    private sealed class Session(string origin, Approval approval, int remaining, DateTimeOffset expires)
    {
        public string Origin => origin;
        public Approval Approval => approval;
        public X509Certificate2 Certificate => approval.Certificate;
        // Ticks: requests on other threads read it while a signature moves it.
        private long _expires = expires.UtcTicks;
        public bool IsExpired(DateTimeOffset now) => Volatile.Read(ref _expires) <= now.UtcTicks;
        public void Extend(DateTimeOffset now) => Volatile.Write(ref _expires, (now + SessionLifetime).UtcTicks);
        public int Remaining = remaining;
        public readonly SemaphoreSlim Turn = new(1, 1);
    }

    // The default one handles SIGTERM itself, and the app would then survive sign-out.
    private sealed class AppOwnsLifetime : IHostLifetime
    {
        public Task WaitForStartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed record OpenRequest(string[]? Documents);
    private sealed record SignRequest(string? Data);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, Session> _sessions = new();
    private readonly Func<X509Certificate2, byte[], byte[]> _sign = sign ?? Certificates.Sign;
    private readonly SemaphoreSlim _window = new(1, 1);
    // Guarded by _window.
    private readonly HashSet<string> _refused = [];
    // Not the time of day: setting the clock back would make every site wait.
    private long? _lastRefusal;
    private WebApplication? _app;

    public int Port { get; private set; }
    /// <summary>A confirmation window is open or a batch is being signed.</summary>
    public bool IsBusy => _window.CurrentCount == 0
        || _sessions.Values.Any(s => !s.Approval.Ended && !s.IsExpired(_clock.GetUtcNow()));
    internal ICollection<string> Addresses => _app!.Urls;

    public async Task StartAsync(int port = DefaultPort)
    {
        // The other builders read appsettings.json and variables such as Kestrel__Endpoints, which could
        // open the server to the network, and watch the current directory, which may be the whole disk.
        var builder = WebApplication.CreateEmptyBuilder(new());
        builder.Services.AddRoutingCore();
        builder.WebHost.UseKestrelCore().ConfigureKestrel(o =>
        {
            o.Listen(IPAddress.Loopback, port);
            o.AddServerHeader = false;
            o.Limits.MaxRequestBodySize = 256 * 1024;
        });
        builder.Services.AddSingleton<IHostLifetime, AppOwnsLifetime>();
        var app = builder.Build();
        app.Use(GuardAsync);
        app.MapGet("/v1/status", () => Results.Json(new { app = "performance4-signer", version = AppInfo.Version, protocol = Protocol }));
        app.MapPost("/v1/sessions", OpenAsync);
        app.MapPost("/v1/sessions/{id}/sign", SignAsync);
        app.MapDelete("/v1/sessions/{id}", (string id, HttpContext http) =>
        {
            if (Find(id, http) is { } session)
            {
                _sessions.TryRemove(id, out _);
                session.Approval.End();
            }
            return Results.NoContent();
        });
        await app.StartAsync();
        _app = app;
        Port = new Uri(app.Urls.First()).Port;
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is not null) await _app.DisposeAsync();
    }

    /// <summary>Host stops DNS rebinding, Origin says which site asks, JSON only forces a CORS preflight.</summary>
    private async Task GuardAsync(HttpContext http, RequestDelegate next)
    {
        var port = http.Connection.LocalPort;
        var host = http.Request.Host.Value;
        var origin = http.Request.Headers.Origin.ToString();
        if ((host != $"127.0.0.1:{port}" && host != $"localhost:{port}") || !IsWebsite(origin))
        {
            http.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        var response = http.Response;
        response.Headers.AccessControlAllowOrigin = origin;
        response.Headers.Vary = "Origin";
        response.Headers.CacheControl = "no-store";
        if (HttpMethods.IsOptions(http.Request.Method))
        {
            response.Headers.AccessControlAllowMethods = "GET, POST, DELETE";
            response.Headers.AccessControlAllowHeaders = "Content-Type";
            response.Headers["Access-Control-Allow-Private-Network"] = "true";
            response.StatusCode = StatusCodes.Status204NoContent;
            return;
        }
        if (isBlocked(origin))
        {
            await Error(403, "ORIGIN_DENIED").ExecuteAsync(http);
            return;
        }
        await next(http);
    }

    public static bool IsWebsite(string origin) =>
        Uri.TryCreate(origin, UriKind.Absolute, out var uri)
        && uri.GetLeftPart(UriPartial.Authority) == origin
        && (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback));

    private async Task<IResult> OpenAsync(OpenRequest body, HttpContext http)
    {
        var documents = body.Documents?.Select(CleanName).ToList();
        if (documents is not { Count: > 0 and <= MaxDocuments } || documents.Any(d => d.Length == 0))
            return Error(400, "BAD_REQUEST");
        if (!await _window.WaitAsync(0)) return Error(409, "BUSY");
        try
        {
            var origin = http.Request.Headers.Origin.ToString();
            // Nobody may put the window back the moment the user closes it. All sites wait:
            // one owner can have any number of them.
            if (_lastRefusal is { } last && _clock.GetElapsedTime(last) < PauseAfterRefusal) return Error(409, "BUSY");
            var repeated = _refused.Contains(origin);
            var approval = await approve(new(origin, documents, repeated), http.RequestAborted);
            if (approval is null)
            {
                _lastRefusal = _clock.GetTimestamp();
                // A page that went away closed the window itself, the user refused nothing.
                if (!http.RequestAborted.IsCancellationRequested) _refused.Add(origin);
                return Error(403, "CANCELLED");
            }
            _refused.Remove(origin);
            if (http.RequestAborted.IsCancellationRequested)
            {
                approval.End();
                return Error(403, "CANCELLED");
            }
            var certificate = approval.Certificate;

            foreach (var (key, old) in _sessions)
                if (old.IsExpired(_clock.GetUtcNow()) && _sessions.TryRemove(key, out _)) old.Approval.End();
            var id = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
            _sessions[id] = new(origin, approval, documents.Count, _clock.GetUtcNow() + SessionLifetime);
            return Results.Json(new
            {
                sessionId = id,
                certificatePem = certificate.ExportCertificatePem(),
                label = certificate.GetNameInfo(X509NameType.SimpleName, false),
            });
        }
        catch (OperationCanceledException)
        {
            return Error(403, "CANCELLED");
        }
        finally
        {
            _window.Release();
        }
    }

    private async Task<IResult> SignAsync(string id, SignRequest body, HttpContext http)
    {
        if (Find(id, http) is not { } session) return Error(410, "SESSION_EXPIRED");
        byte[] data;
        try { data = Convert.FromHexString(body.Data ?? ""); }
        catch (FormatException) { return Error(400, "BAD_REQUEST"); }
        if (!SignedAttributes.AreForDocumentSignedWith(data, session.Certificate))
        {
            session.Approval.End();
            return Error(422, "DATA_REJECTED");
        }

        await session.Turn.WaitAsync(http.RequestAborted);
        try
        {
            if (session.Approval.Ended && session.Remaining > 0) return Error(403, "CANCELLED");
            if (session.Remaining == 0) return Error(410, "SESSION_EXPIRED");
            // May block on a PIN or keychain prompt.
            var signature = await Task.Run(() => _sign(session.Certificate, data));
            // Cancelled in the window while the system was asking for a PIN.
            if (session.Approval.Ended) return Error(403, "CANCELLED");
            session.Remaining--;
            session.Extend(_clock.GetUtcNow());
            session.Approval.AddSigned();
            if (session.Remaining == 0) session.Approval.End();
            return Results.Json(new { signature = Convert.ToHexStringLower(signature) });
        }
        // Drivers throw all kinds of exceptions, and an unhandled one would look like a missing app.
        catch (Exception e)
        {
            var code = e is CryptographicException known ? Certificates.ErrorCode(known) : "SIGN_FAILED";
            // The other documents would fail too, or ask for the PIN again, and wrong PINs lock the card.
            session.Approval.End();
            return Error(code == "CANCELLED" ? 403 : 500, code);
        }
        finally
        {
            session.Turn.Release();
        }
    }

    private Session? Find(string id, HttpContext http) =>
        _sessions.TryGetValue(id, out var session)
        && session.Origin == http.Request.Headers.Origin.ToString()
        && !session.IsExpired(_clock.GetUtcNow()) ? session : null;

    // Control and direction-changing characters could disguise a name in the confirmation window.
    private static string CleanName(string? name)
    {
        var clean = string.Concat((name ?? "").Where(c => char.GetUnicodeCategory(c) is not (UnicodeCategory.Control
            or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator))).Trim();
        return clean.Length > 200 ? clean[..200] + "…" : clean;
    }

    private static IResult Error(int status, string code) => Results.Json(new { code }, statusCode: status);
}

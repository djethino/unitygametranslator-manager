using System.Net;
using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Net;

/// <summary>
/// How to reach the network. Same four modes and the same names as the mod's `proxy_mode`, so
/// someone who configured one does not have to learn a second vocabulary for the same problem.
/// </summary>
public sealed record ProxySettings(
    string Mode = "default",
    string? Url = null,
    string? Username = null,
    string? Password = null,
    bool BypassLocal = true)
{
    public static readonly ProxySettings Default = new();
}

/// <summary>
/// The one place an HttpClient is made.
///
/// It exists for two reasons that both come from the same place — a user behind a corporate proxy
/// or a firewall:
///
/// 1. **Proxy settings have to apply everywhere.** Nine classes each built their own client, so a
///    proxy configured once would have taken effect in some of them and not others, and the
///    resulting "it works when I search but not when I install" is close to undiagnosable.
///
/// 2. **A blocked call must say so in those words.** Sockets fail with messages like
///    "No connection could be made because the target machine actively refused it", which sends
///    people looking at our servers. <see cref="Describe"/> turns those into a sentence naming the
///    firewall and the proxy, because that is what it usually is.
///
/// ⚠ Nothing here retries on its own. Retrying is the caller's business — it is the caller that
/// knows what state to keep — but every caller MUST offer it. Losing ten minutes of choices to a
/// firewall prompt is the thing this tool must never do.
/// </summary>
public static class Http
{
    /// <summary>
    /// Applied to every client made from here on. Set once at startup from the settings; a
    /// change takes effect for clients created afterwards, which is why long-lived clients are
    /// rebuilt rather than kept.
    /// </summary>
    public static ProxySettings Proxy { get; set; } = ProxySettings.Default;

    /// <summary>
    /// The number this machine drew once, sent so the site can group this account's accesses by
    /// machine. Null until startup sets it, and null for good when it could not be written.
    ///
    /// ⚠ Set here rather than passed to every caller, for the same reason as the proxy: nine
    /// classes build calls, and a value that has to be remembered at each of them is a value that
    /// will be missing from some. See <see cref="Settings.MachineIdentity"/> for what it is — and
    /// above all for what it is NOT: nothing about this machine is measured.
    /// </summary>
    public static string? DeviceId { get; set; }

    public static HttpClient Create(TimeSpan timeout)
    {
        var handler = BuildHandler();

        // 🔴 **Asking for compression and decompressing it are ONE decision, taken here.** This
        // tool asked for neither, which is why it never broke — but the mod set the header by hand
        // and left the handler alone, so a server that took the offer answered gzip it could not
        // read, and every call died in the JSON parser (2026-08-20, see the mod's ApiClient).
        //
        // AutomaticDecompression sends `Accept-Encoding` ITSELF and decompresses what comes back,
        // which is exactly why it is the only correct way to do this: the two halves cannot drift
        // apart. Nothing must ever add that header by hand on top of it.
        //
        // ⚠ Nothing changes today — the site does not compress JSON — and that is the point: the
        // day it does, this tool follows instead of failing.
        // (No try: on the desktop runtimes this tool ships for, HttpClientHandler takes both
        // methods — only a browser runtime refuses them.)
        if (handler is not null)
            handler.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;

        // 🔴 **The machine header is added when the request LEAVES, never when the client is made.**
        //
        // It was a default header at first, and that was a real defect, found in production on
        // 2026-08-27: `MainWindow` holds `AccountLineages` as a FIELD INITIALISER, so its client is
        // built while the window is being constructed — before the line further down that creates
        // the SettingsStore and therefore before DeviceId exists. That one client carries every
        // authenticated call, so the Manager's own access was the one thing that never declared its
        // machine, and it sat in the "not named" heap looking exactly like a failure of the whole
        // idea.
        //
        // ⚠ Reordering the fields would have worked and would have been wrong: the next long-lived
        // client somebody adds brings the bug straight back, silently. Reading the value at send
        // time makes the order stop mattering.
        //
        // ⚠ Same shape as the note on Proxy above ("clients created afterwards"), which is exactly
        // the trap this avoids: a value snapshotted at construction is a value that can be missing
        // from precisely the client that matters.
        // GitHubRateLimit outermost: it reads the answer, and names GitHub's "asked too often"
        // for what it is rather than as a network failure.
        var client = new HttpClient(new GitHubRateLimit(new DeviceHeader(new FormatHeader(handler ?? DefaultHandler()))));

        client.Timeout = timeout;
        client.DefaultRequestHeaders.UserAgent.ParseAdd(
            $"UnityGameTranslatorManager/{BuildInfo.Version}");

        // What a buffered answer may weigh. Some thirty calls read an answer into a string — the
        // catalogue, GitHub's API, the site, the AI server at whatever address the person typed —
        // and the largest thing any of them legitimately reads back is a translation file, which
        // the site caps at the socle's figure. Files are streamed to disk elsewhere (Download) and
        // are not subject to this. ⚠ The socle's constant and not a number of this file's, so the
        // day the ecosystem's cap moves, this moves with it.
        client.MaxResponseContentBufferSize = Limits.TranslationFileBytes;

        return client;
    }

    /// <summary>
    /// Says to the site which format of translation file this Manager reads (common/TranslationFormat),
    /// on each request to it: the site lists nothing past it. A request that names a format itself —
    /// a download for one game, made in the format that game's mod reads — keeps its own.
    /// </summary>
    /// <remarks>
    /// ⚠ The site only: a format is no identifier, but nobody else has a use for it.
    /// </remarks>
    private sealed class FormatHeader(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        private static readonly string? SiteHost =
            Uri.TryCreate(BuildInfo.ApiBaseUrl, UriKind.Absolute, out var site) ? site.Host : null;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (SiteHost is not null && request.RequestUri is { } uri
                && string.Equals(uri.Host, SiteHost, StringComparison.OrdinalIgnoreCase)
                && !request.Headers.Contains(TranslationFormat.Header))
            {
                request.Headers.TryAddWithoutValidation(TranslationFormat.Header,
                    TranslationFormat.Current.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            return base.SendAsync(request, cancellationToken);
        }
    }

    /// <summary>
    /// Puts the machine identifier on each request as it goes out.
    /// </summary>
    /// <remarks>
    /// ⚠ Per request, never per client — see the note where this is wired in. And it never replaces
    /// a header a caller set itself: a caller that says something specific about a request knows
    /// more than this does.
    /// </remarks>
    private sealed class DeviceHeader(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        internal const string Name = "X-UGT-Device";

        /// <summary>
        /// The one host the identifier is for. Compiled in, so a build pointed at a local site
        /// sends it there and nowhere else.
        /// </summary>
        private static readonly string? SiteHost =
            Uri.TryCreate(BuildInfo.ApiBaseUrl, UriKind.Absolute, out var site) ? site.Host : null;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (ReadsTheHeader(request)
                && Settings.MachineIdentity.IsWellFormed(DeviceId)
                && !request.Headers.Contains(Name))
            {
                request.Headers.TryAddWithoutValidation(Name, DeviceId);
            }

            return base.SendAsync(request, cancellationToken);
        }

        /// <summary>
        /// Whether whoever answers this request will read the identifier at all.
        ///
        /// 🔴 **Our site, and only the calls where it looks.** This handler sits in the one
        /// factory every client comes from — the catalogue on GitHub, the loader builds, the key
        /// tests at Google and DeepL, the Ollama installer, whatever AI server somebody typed in —
        /// and for a day it put the identifier on all of them. A random number that says nothing
        /// about the machine still says "the same machine as last time", and handing that to four
        /// third parties is the tracking the README promises does not happen. Found by the audit
        /// of 2026-08-27.
        ///
        /// The site reads the header in exactly two places: beside a bearer token, where it groups
        /// this account's accesses, and on `POST /auth/device`, the one anonymous call that has to
        /// name the machine so the per-game cap can act. An anonymous search does not need it, so
        /// it does not get it: somebody who never signed in stays a stranger from one launch to
        /// the next, which is the whole point of not signing in.
        ///
        /// ⚠ Default headers are merged into the request before it reaches a handler, so a token
        /// set on the client is visible here.
        /// </summary>
        private static bool ReadsTheHeader(HttpRequestMessage request)
        {
            if (SiteHost is null || request.RequestUri is not { } uri) return false;
            if (!string.Equals(uri.Host, SiteHost, StringComparison.OrdinalIgnoreCase)) return false;

            return request.Headers.Authorization is not null
                || uri.AbsolutePath.EndsWith("/auth/device", StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The plain handler, carrying decompression and nothing else.
    /// </summary>
    /// <remarks>
    /// ⚠ Proxy settings are deliberately untouched: a <see cref="HttpClientHandler"/> left alone
    /// uses the system proxy, which is what `new HttpClient()` did here before. The only reason
    /// this exists is that decompression has to be set on a handler, and "default" mode had none.
    /// </remarks>
    private static HttpMessageHandler DefaultHandler()
    {
        var handler = Watched();
        handler.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
        return handler;
    }

    /// <summary>How long a connection may say nothing before the system asks the other end whether it is still there, how often it asks again, and how many unanswered asks end the connection.</summary>
    public const int KeepAliveAfterSeconds = 30, KeepAliveEverySeconds = 5, KeepAliveAsks = 3;

    /// <summary>
    /// A handler whose connections the SYSTEM watches (TCP keep-alive): an end that went away without closing — a machine switched off, a path that stopped carrying anything — is found
    /// by the system, and the read that was waiting on it fails instead of waiting for ever. It costs nothing of the server and says nothing about how long an answer may take: an end
    /// that is there and merely slow answers the system's ask. Without it a read waits two hours before the system looks (its default), on an answer read with no time limit.
    /// </summary>
    /// <remarks>
    /// ⚠ The name is resolved HERE and each address gets a socket of its own, connected to an <see cref="IPEndPoint"/>. Connecting one socket to the
    /// <see cref="DnsEndPoint"/> after the keep-alive options are set fails on macOS for every address, even 127.0.0.1 with a server listening
    /// (« Sockets on this platform are invalid for use after a failed connection attempt », measured on the macOS VM 2026-12-08: no local AI server
    /// was ever found there). And macOS never lets a socket try again after a failed connect, so the next address needs a new one.
    /// </remarks>
    private static SocketsHttpHandler Watched() => new()
    {
        ConnectCallback = async (context, ct) =>
        {
            var target = context.DnsEndPoint;
            var addresses = IPAddress.TryParse(target.Host, out var literal)
                ? new[] { literal }
                : await Dns.GetHostAddressesAsync(target.Host, ct).ConfigureAwait(false);

            System.Net.Sockets.SocketException? refused = null;
            foreach (var address in addresses)
            {
                var socket = new System.Net.Sockets.Socket(address.AddressFamily, System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp) { NoDelay = true };
                try
                {
                    socket.SetSocketOption(System.Net.Sockets.SocketOptionLevel.Socket, System.Net.Sockets.SocketOptionName.KeepAlive, true);
                    socket.SetSocketOption(System.Net.Sockets.SocketOptionLevel.Tcp, System.Net.Sockets.SocketOptionName.TcpKeepAliveTime, KeepAliveAfterSeconds);
                    socket.SetSocketOption(System.Net.Sockets.SocketOptionLevel.Tcp, System.Net.Sockets.SocketOptionName.TcpKeepAliveInterval, KeepAliveEverySeconds);
                    socket.SetSocketOption(System.Net.Sockets.SocketOptionLevel.Tcp, System.Net.Sockets.SocketOptionName.TcpKeepAliveRetryCount, KeepAliveAsks);
                    await socket.ConnectAsync(new IPEndPoint(address, target.Port), ct).ConfigureAwait(false);
                    return new System.Net.Sockets.NetworkStream(socket, ownsSocket: true);
                }
                catch (System.Net.Sockets.SocketException ex)
                {
                    // this address did not answer: the next one is tried, and the last refusal goes on to the caller, who says it (Describe)
                    socket.Dispose();
                    refused = ex;
                }
                catch
                {
                    // anything else (a cancellation) ends the connection here: the socket is given back and the failure goes on to the caller
                    socket.Dispose();
                    throw;
                }
            }
            throw refused ?? new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.HostNotFound);
        },
    };

    /// <summary>
    /// Null for "default", which leaves HttpClient to its own defaults — the behaviour of every
    /// build before this existed, and the one that works for almost everybody.
    /// </summary>
    private static SocketsHttpHandler? BuildHandler()
    {
        var mode = (Proxy.Mode ?? "default").Trim().ToLowerInvariant();
        if (mode == "default") return null;

        var handler = Watched();

        try
        {
            switch (mode)
            {
                case "none":
                    handler.UseProxy = false;
                    return handler;

                case "system":
                    // Read from the system every time rather than trusting a cached default:
                    // that is the point of choosing "system" explicitly.
                    var system = WebRequest.GetSystemWebProxy();
                    if (system is null) return null;
                    handler.UseProxy = true;
                    handler.Proxy = system;
                    return handler;

                case "custom":
                    if (string.IsNullOrWhiteSpace(Proxy.Url)) return null;

                    var proxy = new WebProxy(Proxy.Url.Trim(), Proxy.BypassLocal);
                    if (!string.IsNullOrEmpty(Proxy.Username))
                    {
                        proxy.Credentials = new NetworkCredential(
                            Proxy.Username, Proxy.Password ?? string.Empty);
                    }

                    handler.UseProxy = true;
                    handler.Proxy = proxy;
                    return handler;

                default:
                    return null;
            }
        }
        // UriFormatException (a FormatException): the proxy address typed does not parse.
        catch (Exception ex) when (ex is FormatException or ArgumentException)
        {
            // A malformed proxy URL must not stop the tool from running; it falls back to the
            // default route and the failure surfaces as a normal connection error, with the
            // proxy named in the explanation — and the address that did not parse is said here.
            handler.Dispose();
            Faults.Say("Http proxy address", ex, Sanitize.Url(Proxy.Url));
            return null;
        }
    }

    /// <summary>
    /// What went wrong, said the way it is usually true.
    ///
    /// The raw exception text points at the machine we tried to reach, which is almost never the
    /// problem. On a home machine it is a firewall prompt that was dismissed or never appeared;
    /// on a work machine it is a proxy. Both are things the person can act on, and neither is
    /// suggested by "the target machine actively refused it".
    /// </summary>
    public static string Describe(Exception exception, string what)
    {
        // The request DID arrive — the server answered, it simply answered badly. Not a
        // connection problem, so none of the advice below applies to it.
        if (exception is HttpRequestException { StatusCode: not null } http)
            return $"Could not reach {what}: the server answered {(int)http.StatusCode}. "
                 + "Nothing was lost. Try again.";

        // 🔴 The cause comes from the shared library, not from a guess made here. This used to
        // say "a firewall or antivirus blocking this program is the usual cause" whatever had
        // happened — which is right for a blocked socket and WRONG for a name that does not
        // resolve or a server that is down, the two cases where it sends someone hunting through
        // their antivirus for a problem that is not there. The socket error code says which it is.
        // Same wording as the mod, on purpose: one failure must not read as two different things.
        var problem = Connectivity.Classify(exception);
        var cause = Connectivity.Explain(problem) ?? exception.Message;

        // Only where a proxy could plausibly be in the way. With no network at all it is noise.
        var route = problem == ConnectionProblem.NoNetwork ? null : RouteNote();

        // The guess is still worth making when nothing could be named — that is what a guess is for.
        var hint = problem == ConnectionProblem.Unknown
            ? "A firewall or antivirus blocking UGT Manager is the usual cause."
            : null;

        return string.Join(" ", new[]
        {
            $"Could not reach {what}.", cause, hint, route, "Nothing was lost. Try again.",
        }.Where(part => !string.IsNullOrEmpty(part)));
    }

    /// <summary>
    /// Where requests actually go, so the person knows what to check. Names the screen and card
    /// where it is set ("UGT Manager settings", "Network") rather than "the settings".
    /// </summary>
    private static string RouteNote() => (Proxy.Mode ?? "default").Trim().ToLowerInvariant() switch
    {
        "custom" => $"Requests go through the manual proxy ({Proxy.Url}) set in UGT Manager settings.",
        "none" => "Requests use no proxy (UGT Manager settings, Network).",
        "system" => "Requests use the system proxy settings.",
        _ => "Behind a company proxy? Set it in UGT Manager settings, under Network.",
    };
}

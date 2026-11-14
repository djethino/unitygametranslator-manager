using System.Net;
using System.Text;
using UnityGameTranslator.Manager.Core.Api;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>
/// Every request the bench makes carries the API key it was given — as a game's does.
///
/// 🔴 **Why this exists.** The bench passed no key at all to its requests (found 2026-11-13): the
/// model LIST used the key and the measurement did not, so a provider that wants one answered 401 to
/// every case and the bench stopped being "what a game does". A key lost on the way is silent — the
/// run just fails — so it is held here.
///
/// ⚠ No AI server is asked, and no socket is opened — not even on the loopback: a check that
/// listens makes Windows ask the person at the keyboard about its firewall (it did, 2026-11-13). The
/// probe is handed a client over an in-memory handler that answers every chat request with a fixed
/// sentence and keeps the Authorization header of each. Whether the answers pass is not the
/// question; whether the key was on the request is.
/// </summary>
internal static class BenchKeyChecks
{
    private sealed class Recording : HttpMessageHandler
    {
        private readonly List<string?> _chat = new();

        /// <summary>The Authorization header of each chat request, null where there was none.</summary>
        public IReadOnlyList<string?> Chat
        {
            get { lock (_chat) return _chat.ToList(); }
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var isChat = request.RequestUri!.AbsolutePath.EndsWith("chat/completions", StringComparison.Ordinal);

            if (isChat)
            {
                lock (_chat) _chat.Add(request.Headers.Authorization?.ToString());
            }

            var payload = isChat
                ? """{"choices":[{"message":{"content":"Appuyez sur [!v*0] pour sauvegarder[!nl]Votre clé d'API est requise"}}]}"""
                : "{}";

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json"),
            });
        }
    }

    private static AiServerProbe ProbeOver(Recording handler) =>
        new(new HttpClient(handler, disposeHandler: false),
            () => new HttpClient(handler, disposeHandler: false));

    public static void EveryBenchRequestCarriesTheKey()
    {
        Program.Section("The model bench sends the API key, as a game does");

        const string key = "sk-check-0123456789";
        const string url = "http://bench.invalid";

        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));

        // One line, timed (what the window's first measurement runs).
        var measured = new Recording();
        ProbeOver(measured).MeasureAsync(url, "model", timeout.Token, apiKey: key).GetAwaiter().GetResult();

        var sent = measured.Chat;
        Program.Check(sent.Count > 0, "the measurement sent requests", $"{sent.Count} chat requests");
        Program.Check(sent.All(h => h == $"Bearer {key}"),
            "every measurement request carries the key", "a provider that wants one refuses the rest");

        // The whole suite, judge pass included (rate: true asks a second model-turn per case).
        var suite = new Recording();
        ProbeOver(suite).RunSuiteAsync(url, "model", "fr", ct: timeout.Token, sourceCode: "en", rate: true, apiKey: key)
                        .GetAwaiter().GetResult();

        sent = suite.Chat;
        Program.Check(sent.Count > 0, "the suite sent requests", $"{sent.Count} chat requests");
        Program.Check(sent.All(h => h == $"Bearer {key}"),
            "every suite request carries the key, the judge's included",
            $"{sent.Count(h => h != $"Bearer {key}")} went without it");

        // No key given: no header, as a local server expects — and not an empty "Bearer".
        var keyless = new Recording();
        ProbeOver(keyless).MeasureAsync(url, "model", timeout.Token).GetAwaiter().GetResult();

        sent = keyless.Chat;
        Program.Check(sent.Count > 0 && sent.All(h => h is null),
            "without a key, no Authorization header is sent", "a local server takes none");
    }
}

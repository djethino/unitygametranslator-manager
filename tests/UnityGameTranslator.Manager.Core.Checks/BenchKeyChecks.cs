using System.Net;
using System.Net.Sockets;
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
/// ⚠ No AI server is asked. A server on this machine's loopback, written for the check, answers
/// every chat request with a fixed sentence and keeps the Authorization header of each. Whether
/// the answers pass is not the question; whether the key was on the request is.
/// </summary>
internal static class BenchKeyChecks
{
    private sealed class Recording : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();
        private readonly List<string?> _chat = new();

        public Recording()
        {
            _listener.Start();
            _ = Task.Run(Serve);
        }

        public string Url => $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}";

        /// <summary>The Authorization header of each chat request, null where there was none.</summary>
        public IReadOnlyList<string?> Chat
        {
            get { lock (_chat) return _chat.ToList(); }
        }

        private async Task Serve()
        {
            while (!_stop.IsCancellationRequested)
            {
                TcpClient client;
                try { client = await _listener.AcceptTcpClientAsync(_stop.Token); }
                catch (OperationCanceledException) { return; }
                catch (ObjectDisposedException) { return; }

                _ = Task.Run(() => Answer(client));
            }
        }

        private async Task Answer(TcpClient client)
        {
            using var _ = client;
            var stream = client.GetStream();

            // The head, up to the blank line; then as much body as it announces.
            var head = new StringBuilder();
            var one = new byte[1];
            while (!head.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
            {
                if (await stream.ReadAsync(one, 0, 1, _stop.Token) == 0) return;
                head.Append((char)one[0]);
            }

            var lines = head.ToString().Split("\r\n");
            var length = 0;
            string? authorization = null;
            foreach (var line in lines.Skip(1))
            {
                if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                    length = int.Parse(line["Content-Length:".Length..].Trim());
                if (line.StartsWith("Authorization:", StringComparison.OrdinalIgnoreCase))
                    authorization = line["Authorization:".Length..].Trim();
            }

            var body = new byte[length];
            for (var read = 0; read < length;)
            {
                var n = await stream.ReadAsync(body, read, length - read, _stop.Token);
                if (n == 0) return;
                read += n;
            }

            var isChat = lines[0].Contains("chat/completions", StringComparison.Ordinal);
            if (isChat) lock (_chat) _chat.Add(authorization);

            var payload = isChat
                ? """{"choices":[{"message":{"content":"Appuyez sur [!v*0] pour sauvegarder[!nl]Votre clé d'API est requise"}}]}"""
                : "{}";
            var bytes = Encoding.UTF8.GetBytes(payload);
            var reply = Encoding.ASCII.GetBytes(
                $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n");
            await stream.WriteAsync(reply, 0, reply.Length, _stop.Token);
            await stream.WriteAsync(bytes, 0, bytes.Length, _stop.Token);
        }

        public void Dispose()
        {
            _stop.Cancel();
            _listener.Stop();
        }
    }

    public static void EveryBenchRequestCarriesTheKey()
    {
        Program.Section("The model bench sends the API key, as a game does");

        const string key = "sk-check-0123456789";

        var probe = new AiServerProbe();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));

        // One line, timed (what the window's first measurement runs).
        using (var server = new Recording())
        {
            probe.MeasureAsync(server.Url, "model", timeout.Token, apiKey: key).GetAwaiter().GetResult();

            var sent = server.Chat;
            Program.Check(sent.Count > 0, "the measurement sent requests", $"{sent.Count} chat requests reached the check's server");
            Program.Check(sent.All(h => h == $"Bearer {key}"),
                "every measurement request carries the key", "a provider that wants one refuses the rest");
        }

        // The whole suite, judge pass included (rate: true asks a second model-turn per case).
        using (var server = new Recording())
        {
            probe.RunSuiteAsync(server.Url, "model", "fr", ct: timeout.Token, sourceCode: "en", rate: true, apiKey: key)
                 .GetAwaiter().GetResult();

            var sent = server.Chat;
            Program.Check(sent.Count > 0, "the suite sent requests", $"{sent.Count} chat requests reached the check's server");
            Program.Check(sent.All(h => h == $"Bearer {key}"),
                "every suite request carries the key, the judge's included",
                $"{sent.Count(h => h != $"Bearer {key}")} went without it");
        }

        // No key given: no header, as a local server expects — and not an empty "Bearer".
        using (var server = new Recording())
        {
            probe.MeasureAsync(server.Url, "model", timeout.Token).GetAwaiter().GetResult();

            var sent = server.Chat;
            Program.Check(sent.Count > 0 && sent.All(h => h is null),
                "without a key, no Authorization header is sent", "a local server takes none");
        }
    }
}

using System.Net;
using System.Net.Sockets;
using System.Text;
using UnityGameTranslator.Manager.Core.Api;
using UnityGameTranslator.Manager.Core.Extraction;
using UnityGameTranslator.Manager.Core.Model;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>
/// A question in flight that gets no more characters, over a real connection (user, 2026-11-15, real trial: a game started while a question was being answered; the server waited for that answer to free memory,
/// the pass waited for the server, and nothing moved for four minutes). The cut that a game's start asks for must CLOSE the connection, and the model the pass loaded must be let go.
/// </summary>
internal static class StuckQuestionChecks
{
    private sealed class Silent : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly List<Task> _clients = new();
        public readonly TaskCompletionSource FirstFragmentSent = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource ClosedByClient = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public string Url => $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}";

        public Silent()
        {
            _listener.Start();
            _clients.Add(Task.Run(async () =>
            {
                try { while (true) { var client = await _listener.AcceptTcpClientAsync(); _clients.Add(Task.Run(() => Serve(client))); } }
                catch (Exception ex) when (ex is ObjectDisposedException or SocketException or InvalidOperationException) { /* the listener was closed by Dispose */ }
            }));
        }

        private async Task Serve(TcpClient client)
        {
            using var _ = client;
            var stream = client.GetStream();
            var buffer = new byte[65536];
            var text = new StringBuilder();
            // the request: its headers, then its body (read until the declared length is here)
            while (true)
            {
                int n = await stream.ReadAsync(buffer);
                if (n == 0) return;
                text.Append(Encoding.UTF8.GetString(buffer, 0, n));
                string all = text.ToString();
                int end = all.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                if (end < 0) continue;
                int length = 0;
                foreach (var header in all[..end].Split("\r\n"))
                    if (header.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) length = int.Parse(header[15..].Trim());
                if (all.Length - (end + 4) >= length) break;
            }

            string first = text.ToString();
            bool loading = first.Contains("\"max_tokens\":1", StringComparison.Ordinal);
            // what the pass asks besides the question: the models resident (GET), the unloading of one (POST /api/generate)
            if (first.StartsWith("GET ", StringComparison.Ordinal) || first.Contains("/api/generate", StringComparison.Ordinal))
            {
                string small = first.StartsWith("GET ", StringComparison.Ordinal) ? "{\"models\":[]}" : "{}";
                await stream.WriteAsync(Encoding.UTF8.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {small.Length}\r\nConnection: close\r\n\r\n{small}"));
                return;
            }
            if (loading)
            {
                string body = "{\"choices\":[{\"message\":{\"content\":\"x\"}}]}";
                await stream.WriteAsync(Encoding.UTF8.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}"));
                return;
            }

            // the question: its first fragment, then nothing, for as long as the client stays
            string chunk = "data: {\"choices\":[{\"delta\":{\"content\":\"a\"}}]}\n\n";
            await stream.WriteAsync(Encoding.UTF8.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nTransfer-Encoding: chunked\r\n\r\n{Encoding.UTF8.GetByteCount(chunk):x}\r\n{chunk}\r\n"));
            FirstFragmentSent.TrySetResult();
            try { while (await stream.ReadAsync(buffer) > 0) { } }
            catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException) { /* a reset is the client leaving too */ }
            ClosedByClient.TrySetResult();
        }

        public void Dispose() { _listener.Stop(); }
    }

    public static void Cutting()
    {
        Program.Section("Stuck question: a game's start cuts the question in flight and gives the model back");

        using var server = new Silent();
        var smart = new SmartSettings { All = new SmartKindChoice { Model = "pass-model", Effort = "low" } };
        var probe = new AiServerProbe(new HttpClient(), () => new HttpClient());
        using var gameStart = new CancellationTokenSource();
        var model = new PassModel(probe, new SmartServer(server.Url, null, SmartServerSource.Own), kind => SmartResolver.For(kind, smart, null, null), new PassContext("A Game", "English", "French"), gameStart.Token);

        var asking = Task.Run(() => model.Ask("routing", "How many?"));
        bool began = server.FirstFragmentSent.Task.Wait(TimeSpan.FromSeconds(20));
        Program.Check(began && !asking.IsCompleted, "the question is in flight: a fragment came, and nothing more", asking.IsFaulted ? asking.Exception!.GetBaseException().Message : "");

        gameStart.Cancel();
        bool ended = ((IAsyncResult)asking).AsyncWaitHandle.WaitOne(TimeSpan.FromSeconds(20));
        Program.Check(ended && asking.IsFaulted && asking.Exception!.GetBaseException() is OperationCanceledException, "the cut ends the question at once, as a cancellation (a pause), not as a failure", asking.Exception?.GetBaseException().GetType().Name + ": " + asking.Exception?.GetBaseException().Message ?? "no end");
        Program.Check(server.ClosedByClient.Task.Wait(TimeSpan.FromSeconds(20)), "and the CONNECTION is closed on the client's side: the server is not left waiting for an answer that will not be read", "");

        // the wiring the pure rule cannot see: the event reaches every running pass from the three places the window learns of a game, the runner cuts with the same token as the person's stop and lets the model go
        string root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", "src"));
        string runner = File.ReadAllText(Path.Combine(root, "UnityGameTranslator.Manager.Core", "Extraction", "SmartPass.cs"));
        string window = File.ReadAllText(Path.Combine(root, "UnityGameTranslator.Manager.Gui", "MainWindow.axaml.cs"));
        string smartScreen = File.ReadAllText(Path.Combine(root, "UnityGameTranslator.Manager.Gui", "MainWindow.Smart.cs"));
        Program.Check(runner.Contains("CreateLinkedTokenSource(stop, request.GameStop)", StringComparison.Ordinal) && runner.Contains("request.ChoiceOf, context, halt,", StringComparison.Ordinal) && runner.Contains("new PassGuard(stop: halt,", StringComparison.Ordinal)
                      && System.Text.RegularExpressions.Regex.Matches(window, @"GiveTheServerBack\(\);").Count == 3 && smartScreen.Contains("GameStop: run.GameStop.Token", StringComparison.Ordinal)
                      && smartScreen.Contains("if (run.Running && !run.GameStop.IsCancellationRequested) run.GameStop.Cancel();", StringComparison.Ordinal),
            "a game seen starting cuts every running pass with the token the pass asks with; the three places the window learns of a game say so", "");
    }

    private static string Here([System.Runtime.CompilerServices.CallerFilePath] string path = "") => path;
}

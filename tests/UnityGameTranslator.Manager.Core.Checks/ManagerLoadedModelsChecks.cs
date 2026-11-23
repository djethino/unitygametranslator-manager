using System.Net;
using System.Text;
using System.Text.Json;
using UnityGameTranslator.Manager.Core.Api;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>
/// The models the Manager lets go of: every other one when the model changes, by its WHOLE name (« m:latest » is not « m:8b »), and, when a game starts, the ones THIS
/// Manager loaded that the server still holds — never one it does not hold (asking would load it first), never one someone else loaded (2026-11-23).
/// </summary>
internal static class ManagerLoadedModelsChecks
{
    private sealed class Ollama : HttpMessageHandler
    {
        public List<string> Resident { get; } = new();
        public List<string> Unloaded { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/api/ps", StringComparison.Ordinal))
                return Json(JsonSerializer.Serialize(new { models = Resident.Select(name => new { name }) }));
            if (path.EndsWith("/api/generate", StringComparison.Ordinal))
            {
                using var asked = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
                string model = asked.RootElement.GetProperty("model").GetString()!;
                Unloaded.Add(model);
                Resident.Remove(model);
                return Json("{}");
            }
            return Json(JsonSerializer.Serialize(new { choices = new[] { new { message = new { content = "ok" } } } }));
        }

        private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }

    public static void LettingGo()
    {
        Program.Section("Models let go: the whole name, and what this Manager loaded when a game starts");
        const string server = "http://127.0.0.1:1";
        foreach (var (s, m) in ManagerLoadedModels.Now()) ManagerLoadedModels.Forget(s, m);

        var ollama = new Ollama();
        ollama.Resident.AddRange(new[] { "m:8b", "m:latest", "other:4b" });
        var probe = new AiServerProbe(new HttpClient(ollama, false), () => new HttpClient(ollama, false));
        probe.FreeOtherModelsAsync(server, "m:8b").GetAwaiter().GetResult();
        Program.Check(ollama.Unloaded.OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(new[] { "m:latest", "other:4b" }) && ollama.Resident.SequenceEqual(new[] { "m:8b" }),
            "keeping m:8b lets go of m:latest too: another model of the family is another model", string.Join(", ", ollama.Unloaded));

        // what this Manager loads is recorded; a game starting lets go of what the server still holds, forgets the rest, and leaves what someone else loaded
        ollama.Unloaded.Clear();
        probe.LoadModelAsync(server, "m:8b", null, default).GetAwaiter().GetResult();
        ManagerLoadedModels.Record(server, "gone:2b");
        ollama.Resident.Add("someone-else:7b");
        var gone = ManagerLoadedModels.LetGoAsync(probe).GetAwaiter().GetResult();
        Program.Check(gone.SequenceEqual(new[] { "m:8b" }) && ollama.Unloaded.SequenceEqual(new[] { "m:8b" }) && ollama.Resident.SequenceEqual(new[] { "someone-else:7b" }) && ManagerLoadedModels.Now().Count == 0,
            "a game starting lets go of the model this Manager loaded and the server holds; a model the server no longer holds is not asked for; another's model stays",
            $"let go: {string.Join(", ", gone)} | asked: {string.Join(", ", ollama.Unloaded)} | resident: {string.Join(", ", ollama.Resident)}");
    }
}

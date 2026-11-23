using System.Net;
using System.Text;
using System.Text.Json;
using UnityGameTranslator.Manager.Core.Api;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>A question of the smart's chain put to a server: its schema and its reasoning level are sent, a refusal of the schema is said once and never covered. A local stand-in server, no model.</summary>
internal static class StructuredAskChecks
{
    private sealed class Stub : HttpMessageHandler
    {
        public List<string> Bodies { get; } = new();
        public Func<HttpStatusCode> Status { get; set; } = () => HttpStatusCode.OK;
        public string Reply { get; set; } = "{\"answer\":\"all\"}";
        public string Error { get; set; } = "";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Bodies.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
            var status = Status();
            string body = status == HttpStatusCode.OK
                ? JsonSerializer.Serialize(new { choices = new[] { new { message = new { content = Reply } } } })
                : Error;
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    public static void Asking()
    {
        Program.Section("Structured ask: the schema and the level go to the server, a refusal is said");

        var stub = new Stub();
        var probe = new AiServerProbe(new HttpClient(stub, false), () => new HttpClient(stub, false));
        string schema = SmartActionCases.Build("English", "French")[0].Schema;

        var ok = probe.AskStructuredAsync("http://127.0.0.1:1", "m", "the instruction", "the question", schema, "low").GetAwaiter().GetResult();
        using var sent = JsonDocument.Parse(stub.Bodies[0]);
        var root = sent.RootElement;
        var format = root.GetProperty("response_format");
        Program.Check(ok.Reply == "{\"answer\":\"all\"}" && ok.Refusal is null, "the reply comes back as the server gave it", ok.Reply ?? ok.Refusal ?? "");
        Program.Check(format.GetProperty("type").GetString() == "json_schema" && format.GetProperty("json_schema").GetProperty("strict").GetBoolean()
                      && format.GetProperty("json_schema").GetProperty("schema").GetProperty("properties").GetProperty("answer").GetProperty("enum").GetArrayLength() == 3,
            "the answer's shape is sent as a schema, an object and not a string", format.ToString());
        Program.Check(root.GetProperty("messages")[0].GetProperty("role").GetString() == "system" && root.GetProperty("messages")[0].GetProperty("content").GetString() == "the instruction"
                      && root.GetProperty("messages")[1].GetProperty("content").GetString() == "the question" && root.GetProperty("reasoning_effort").GetString() == "low",
            "the instruction is the system turn, the question the user turn, and the level the caller chose is sent", "");

        // a server that does not take the schema: said once, with its words, and nothing walked down
        var refusing = new Stub { Status = () => HttpStatusCode.BadRequest, Error = "{\"error\":{\"message\":\"Unsupported parameter: response_format\"}}" };
        var probe2 = new AiServerProbe(new HttpClient(refusing, false), () => new HttpClient(refusing, false));
        var said = probe2.AskStructuredAsync("http://127.0.0.1:1", "m", "i", "q", schema, "low").GetAwaiter().GetResult();
        Program.Check(said.Reply is null && said.Refusal!.Contains("refused the request") && said.Refusal.Contains("response_format"), "a server that does not take the schema is said to, with its own words", said.Refusal ?? "");
        Program.Check(refusing.Bodies.Count == 1, "…after ONE request: the refusal of a schema is not walked down the reasoning ladder", refusing.Bodies.Count.ToString());

        var silent = new Stub { Status = () => HttpStatusCode.InternalServerError };
        var none = new AiServerProbe(new HttpClient(silent, false), () => new HttpClient(silent, false)).AskStructuredAsync("http://127.0.0.1:1", "m", "i", "q", schema, null).GetAwaiter().GetResult();
        Program.Check(none.Reply is null && none.Refusal == "The AI server answered 500.", "a server that fails with an error says so, as a fact, not as a refusal of our request", none.Refusal ?? "");

        // an ordinary ask sends no schema
        var plain = new Stub();
        new AiServerProbe(new HttpClient(plain, false), () => new HttpClient(plain, false)).AskAsync("http://127.0.0.1:1", "m", "rules", "text").GetAwaiter().GetResult();
        Program.Check(!plain.Bodies[0].Contains("response_format"), "an ordinary question sends no response format", "");
    }
}

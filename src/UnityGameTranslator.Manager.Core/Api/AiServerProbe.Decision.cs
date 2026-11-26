using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Diagnostics;
using UnityGameTranslator.Manager.Core.Net;

namespace UnityGameTranslator.Manager.Core.Api;

/// <summary>A decision model's answer to one typed question (its probabilities, as the server wrote them), or why there is none.</summary>
public sealed record DecisionReply(JsonElement? Answer, AiFailure? Failure);

/// <summary>Which models of a server are decision models, and, when there are none, why — said where the choice would be (« This server offers no decision models »).</summary>
public sealed record DecisionModels(IReadOnlyList<string> Models, string? WhyNone);

/// <summary>
/// DECISION MODELS — models that write no text: given a state and a typed question (a choice among a few answers, a yes/no), they return the probability of each answer
/// (<c>POST /v1/systemone</c>, TypeSafe's « Jev » format, served by Ollama, llama.cpp's server and vLLM Semantic Router). The Manager asks them the CLOSED questions of a pass
/// when a person chose one (analyse/smart-poc-pistes.md §8 bis).
/// </summary>
public sealed partial class AiServerProbe
{
    /// <summary>
    /// Which of <paramref name="models"/> are decision models. Ollama says it for each model (<c>/api/show</c> → <c>capabilities</c> holds « decision »). Any other server is asked a
    /// tiny decision question for each model: an answer with probabilities proves it; a route the server does not have, or a refusal, proves the contrary (user, 2026-11-26). A
    /// server that has no such route is asked once, not once per model.
    /// </summary>
    public async Task<DecisionModels> DecisionModelsAsync(string baseUrl, IReadOnlyList<string> models, string? apiKey, CancellationToken ct = default)
    {
        const string none = "This server offers no decision models.";
        if (models.Count == 0) return new DecisionModels(Array.Empty<string>(), none);

        var byOllama = await OllamaDecisionModelsAsync(baseUrl, models, ct).ConfigureAwait(false);
        if (byOllama is not null) return new DecisionModels(byOllama, byOllama.Count == 0 ? none : null);

        var found = new List<string>();
        foreach (var model in models)
        {
            var reply = await AskDecisionAsync(baseUrl, model, "Hello", new JsonObject { ["type"] = "noul", ["instructions"] = "Is this a greeting?" }, ct, apiKey).ConfigureAwait(false);
            if (reply.Answer is not null) { found.Add(model); continue; }
            // no such route on this server: no model of it answers one
            if (reply.Failure is { Kind: AiFailureKind.Answered, Status: 404 or 405 } or { Kind: AiFailureKind.Unreachable }) break;
        }
        return new DecisionModels(found, found.Count == 0 ? none : null);
    }

    /// <summary>The decision models among <paramref name="models"/> as Ollama says; null when the server is not an Ollama (its <c>/api/show</c> does not answer).</summary>
    private async Task<IReadOnlyList<string>?> OllamaDecisionModelsAsync(string baseUrl, IReadOnlyList<string> models, CancellationToken ct)
    {
        var found = new List<string>();
        foreach (var model in models)
        {
            try
            {
                using var content = new StringContent(JsonSerializer.Serialize(new { model }), Encoding.UTF8, "application/json");
                using var response = await _http.PostAsync(OllamaRoot(baseUrl) + "/api/show", content, ct).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    // the first model unknown to /api/show says the server is no Ollama (any other server has no such route); a later one is a model listed and gone since
                    if (found.Count == 0 && model == models[0]) return null;
                    continue;
                }
                using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
                if (document.RootElement.TryGetProperty("capabilities", out var caps) && caps.ValueKind == JsonValueKind.Array
                    && caps.EnumerateArray().Any(c => c.ValueKind == JsonValueKind.String && c.GetString() == "decision"))
                    found.Add(model);
            }
            catch (Exception ex) when (Reading.RequestFailed(ex, ct) || ex is JsonException)
            {
                NoteOllamaOnly("/api/show", baseUrl, ex);
                return null;
            }
        }
        return found;
    }

    /// <summary>
    /// One typed question to a decision model: <paramref name="state"/> is what it decides on, <paramref name="question"/> the question (<c>type</c>, <c>instructions</c>, <c>criteria</c>).
    /// Returns the answer as the server wrote it (<c>answers.q</c>: <c>choice</c> and <c>probabilities</c>, or <c>noul</c>), or the failure, in the same kinds as a writing model's.
    /// </summary>
    /// <param name="loading">Whether this question is the first one asked of the model since another was used: it loads it, which is said as such.</param>
    public async Task<DecisionReply> AskDecisionAsync(string baseUrl, string model, string state, JsonObject question, CancellationToken ct = default, string? apiKey = null,
                                                      Action<string>? heard = null, bool loading = false)
    {
        string address = Sanitize.Url(baseUrl);
        var body = new JsonObject { ["model"] = model, ["state"] = state, ["questions"] = new JsonObject { ["q"] = question.DeepClone() } };
        try
        {
            heard?.Invoke(loading ? $"Loading the decision model {model}…" : $"Waiting for the decision model {model}…");
            using var content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            using var client = _chatClients();
            using var request = new HttpRequestMessage(HttpMethod.Post, Endpoints.Resolve(baseUrl, "systemone")) { Content = content };
            if (!string.IsNullOrEmpty(apiKey)) request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);
            using var response = await client.SendAsync(request, ct).ConfigureAwait(false);
            string text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                int status = (int)response.StatusCode;
                string said = SaidIn(text);
                var kind = status is 401 or 403 ? AiFailureKind.NotAccepted : Negotiation.IsAboutOurRequest(status) ? AiFailureKind.Refused : AiFailureKind.Answered;
                return new DecisionReply(null, new AiFailure(kind, address, model, said, status, Body: Without(text, apiKey)));
            }
            using var document = JsonDocument.Parse(text);
            if (document.RootElement.TryGetProperty("answers", out var answers) && answers.TryGetProperty("q", out var q)) return new DecisionReply(q.Clone(), null);
            return new DecisionReply(null, new AiFailure(AiFailureKind.Unreadable, address, model, Body: Without(text, apiKey)));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (HttpRequestException ex)
        {
            Faults.Say("AiServerProbe.AskDecision", ex, address);
            return new DecisionReply(null, new AiFailure(AiFailureKind.Unreachable, address, model));
        }
        catch (Exception ex) when (Reading.RequestFailed(ex, ct) || ex is JsonException)
        {
            Faults.Say("AiServerProbe.AskDecision", ex, address);
            return new DecisionReply(null, new AiFailure(AiFailureKind.Unreadable, address, model));
        }
    }
}

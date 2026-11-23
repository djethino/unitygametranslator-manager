namespace UnityGameTranslator.Manager.Core.Api;

/// <summary>
/// THE MODELS THIS MANAGER LOADED and has not let go of, on which server — whichever probe loaded them (a Smart pass, a Smart test, the translation test). A pass that ends,
/// a test that ends, leave their model loaded (the next test or step needs no reload), and the server keeps it for minutes; a game started then would share the video memory
/// with it (user, 2026-11-23: « trou 1, il faudrait corriger selon ta reco »). The event that ends this is a game starting (<see cref="LetGoAsync"/>), never a delay.
/// ⚠ Only what this Manager loaded: a model someone else loaded is never let go here.
/// </summary>
public static class ManagerLoadedModels
{
    private static readonly object Lock = new();
    private static readonly HashSet<(string Server, string Model)> Loaded = new();

    public static void Record(string server, string model)
    {
        lock (Lock) Loaded.Add((server, model));
    }

    public static void Forget(string server, string model)
    {
        lock (Lock) Loaded.Remove((server, model));
    }

    /// <summary>What is recorded now.</summary>
    public static IReadOnlyList<(string Server, string Model)> Now()
    {
        lock (Lock) return Loaded.ToList();
    }

    /// <summary>
    /// Lets go of every model this Manager loaded that its server still holds: a game has started. A model the server no longer holds is only forgotten — asking a server
    /// to let go of a model it does not hold would make it load that model first. Returns the models let go.
    /// </summary>
    public static async Task<IReadOnlyList<string>> LetGoAsync(AiServerProbe probe, CancellationToken ct = default)
    {
        var gone = new List<string>();
        foreach (var server in Now().GroupBy(l => l.Server))
        {
            var resident = await probe.ResidentAsync(server.Key, ct).ConfigureAwait(false);
            foreach (var (_, model) in server)
            {
                if (resident.Contains(model, StringComparer.Ordinal))
                {
                    await probe.UnloadAsync(server.Key, model, ct).ConfigureAwait(false);
                    gone.Add(model);
                }
                Forget(server.Key, model);
            }
        }
        return gone;
    }
}

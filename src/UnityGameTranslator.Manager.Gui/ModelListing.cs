using UnityGameTranslator.Manager.Core.Api;
using Avalonia.Controls;

namespace UnityGameTranslator.Manager.Gui;

/// <summary>
/// ASKING A SERVER WHICH MODELS IT HOLDS, and saying so on a status line with the gear beside it — the one way every window that lists
/// models does it (Model test, Smart defaults), so the same refusal reads the same in both.
///
/// ⚠ It lists and says; it chooses nothing and writes nothing. What to select among the answer, and what to do with an empty one, is
/// the window's (Model test picks the model Mod defaults holds, Smart defaults keeps the choices already made).
/// </summary>
internal sealed class ModelListing
{
    private readonly AiServerProbe _probe;
    private readonly TextBlock _status;
    private readonly SpinningGear _gear;

    public ModelListing(AiServerProbe probe, TextBlock status, SpinningGear gear)
    {
        _probe = probe;
        _status = status;
        _gear = gear;
    }

    /// <param name="asked">
    /// True when somebody pressed Refresh: a server that does not answer is then an error. At opening it is an ordinary situation — a
    /// laptop away from its server — and only amber.
    /// </param>
    /// <returns>The models, or null when the server did not answer (the line already says so).</returns>
    public async Task<IReadOnlyList<string>?> ReadAsync(string url, string? key, bool asked)
    {
        Ui.Say(_status, $"Asking {url}...");
        _gear.IsVisible = true;

        IReadOnlyList<string>? models;
        try
        {
            models = await _probe.ListModelsAsync(url, key);
        }
        finally
        {
            _gear.IsVisible = false;
        }

        if (models is null)
        {
            Ui.Say(_status,
                asked
                    ? $"No answer from {url}. Check the address, and the key if this is an online "
                      + "provider: a rejected key looks exactly like a wrong address."
                    : $"{url} did not answer. It may not be running.",
                asked ? Tone.Error : Tone.Warning);
        }

        return models;
    }
}

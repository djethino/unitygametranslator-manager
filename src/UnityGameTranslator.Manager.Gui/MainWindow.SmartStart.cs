using Avalonia.Controls;
using Avalonia.Media;
using UnityGameTranslator.Manager.Core.Extraction;
using UnityGameTranslator.Manager.Core.Install;
using UnityGameTranslator.Manager.Core.Model;
using static UnityGameTranslator.Manager.Gui.Ui;

namespace UnityGameTranslator.Manager.Gui;

/// <summary>
/// HOW A SMART PASS STARTS ON A GAME THAT ALREADY HAS A TRANSLATION (decided by the user, 2026-11-15): from that translation (the default, and the safe one: nothing is erased),
/// or from zero — the lines only, or everything. Chosen BEFORE the pass is started, said where the eye is before « Start all », each choice naming what it replaces and what it keeps
/// from the file itself (<see cref="SmartStarts"/>).
///
/// 🔴 A choice not yet acted on is held for the session and dies with it (manager-ui.md §1): the act that makes it real is the START of the pass, which records it beside the pass
/// (<see cref="SmartStarts.Remember"/>); what `Apply` does follows what the pass was started as. A game with no translation has no such choice.
/// </summary>
public partial class MainWindow
{
    private readonly Dictionary<string, SmartStart> _smartStart = new(StringComparer.OrdinalIgnoreCase);

    private SmartStart SmartStartOf(string path) => _smartStart.TryGetValue(path, out var start) ? start : SmartStart.FromTranslation;

    /// <summary>What this game's translation holds, counted from its file; null when it has none (no choice to make) or the file cannot be read.</summary>
    private static TranslationHeld? HeldTranslation(GameReport report)
    {
        if (report.LocalTranslation is not { Path: { } file } || !File.Exists(file)) return null;
        var held = TranslationHeld.Of(File.ReadAllText(file));
        return held is { GameLines: > 0 } ? held : null;
    }

    /// <summary>The three starts, as radio buttons: a name, then what it replaces and keeps. Null when the game has no translation.</summary>
    private Control? StartChoiceBlock(GameReport report, bool running)
    {
        if (HeldTranslation(report) is not { } held) return null;
        string path = report.Game.Path;
        var chosen = SmartStartOf(path);
        var panel = new StackPanel { Spacing = 6 };
        string folder = SmartGameState.Folder(_platform, path, SmartOperations.Extraction);
        bool reached = SmartStarts.Reached(folder);
        panel.Children.Add(Intro("This game already has a translation. Choose how the pass starts."));
        // a pass already past the translation step: changing the start asks for that step again, and nothing answered is lost
        if (reached && chosen != SmartStarts.Recorded(folder))
            panel.Children.Add(Note($"This pass was started as \"{SmartStarts.Label(SmartStarts.Recorded(folder))}\". Changing it runs the translation step again. The answers kept stay.", Tone.Warning));
        foreach (var start in new[] { SmartStart.FromTranslation, SmartStart.ZeroLinesOnly, SmartStart.ZeroEverything })
        {
            var text = new StackPanel { Spacing = 1 };
            text.Children.Add(new TextBlock { Text = SmartStarts.Label(start), FontSize = 12, Foreground = Brush(running ? "TextMuted" : "TextPrimary") });
            foreach (var said in new[] { SmartStarts.Replaces(start, held), SmartStarts.Keeps(start, held) }.Where(s => s is not null))
                text.Children.Add(new TextBlock { Text = said, FontSize = 11, TextWrapping = TextWrapping.Wrap, Foreground = Brush("TextMuted") });

            var radio = new RadioButton { Content = text, GroupName = "smart-start-" + path, IsChecked = chosen == start, IsEnabled = !running, FontSize = 12 };
            // a control that cannot act says why: it is not a dead end to find a radio grey
            if (running) ToolTip.SetTip(radio, "A pass is running. Pause it first.");
            radio.IsCheckedChanged += (_, _) =>
            {
                if (radio.IsChecked != true || SmartStartOf(path) == start) return;
                _smartStart[path] = start;
                RedrawSmart(report);
            };
            panel.Children.Add(radio);
        }

        return panel;
    }
}

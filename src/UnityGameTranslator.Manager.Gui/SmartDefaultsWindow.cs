using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Api;
using UnityGameTranslator.Manager.Core.Model;
using UnityGameTranslator.Manager.Core.Platform;
using UnityGameTranslator.Manager.Core.Settings;
using static UnityGameTranslator.Manager.Gui.Ui;

namespace UnityGameTranslator.Manager.Gui;

/// <summary>
/// WHAT THE MANAGER ASKS AN AI when it prepares a translation outside the game: the server, and a model and a reasoning level for
/// All actions and for each action that differs. Global, beside Mod defaults — which sets what the MOD does inside a game, a different
/// question with a different model (<see cref="SmartSettings"/>).
///
/// 🔴 Nothing is written before <c>Apply (N)</c> (manager-ui.md, rule 1): the window works on a draft, closes without keeping it, and
/// the count is the number of things that differ from what is decided (<see cref="SmartSettings.ChangesFrom"/>).
///
/// ⚠ **The server follows Mod defaults until a person gives Smart one of its own**; the model never does. A server is a machine that
/// is there for both, a model answers one kind of question. Mod defaults is opened ON TOP of this window (a dialog over a dialog), so
/// what waits here is still waiting when it is closed.
/// </summary>
public sealed class SmartDefaultsWindow : Window
{
    private readonly IPlatform _platform;
    private readonly SettingsStore _store;
    private readonly AiServerMemory _aiServers;
    private readonly AiServerProbe _probe = new();
    private readonly Func<string?>? _notNow;

    /// <summary>Each action's test, on its row of the block; kept by the window (<see cref="SmartActionTest.ForEachKind"/>).</summary>
    private SmartActionTests? _tests;

    private void RefreshTests()
    {
        _tests?.RefreshAll();
    }

    private TextBlock _serverLine = null!;
    private Button _openModDefaults = null!;
    private CheckBox _ownServer = null!;
    private StackPanel _ownBlock = null!;
    private TextBox _url = null!;
    private TextBox _apiKey = null!;
    private TextBlock _status = null!;
    private SpinningGear _gear = null!;
    private SmartChoicesBlock _choices = null!;
    private Button _applyButton = null!;
    private TextBlock _saved = null!;

    /// <summary>True while the window writes into its own fields, as opposed to somebody typing.</summary>
    private bool _filling;

    /// <param name="notNow">Why no test may start now (a game or a Smart pass running would share the server), or null: the window that opens this one knows it.</param>
    public SmartDefaultsWindow(IPlatform platform, SettingsStore store, AiServerMemory aiServers, Func<string?>? notNow = null)
    {
        _notNow = notNow;
        _platform = platform;
        _store = store;
        _aiServers = aiServers;

        Title = "Smart defaults";
        Width = 760;
        Height = 760;
        MinWidth = 700;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = this.FindResource("SurfaceBase") as IBrush;

        Content = Build();
        Load();

        Opened += async (_, _) => await ReadModelsAsync(asked: false);
    }

    private Control Build()
    {
        var layout = new StackPanel { Spacing = 16, Margin = new Thickness(24) };

        layout.Children.Add(Intro(
            "Mod defaults sets what UGT Mod does inside a game. "
            + "Smart defaults sets what UGT Manager asks an AI when it prepares a translation outside the game."));

        layout.Children.Add(ServerCard());

        var refresh = new Button { Content = "Refresh", FontSize = 12 };
        Busy.OnClick(refresh, () => ReadModelsAsync(asked: true));
        _choices = new SmartChoicesBlock("All actions", refresh, perActionOpen: true);
        _choices.Changed += (_, _) => { RefreshApply(); RefreshTests(); };
        layout.Children.Add(_choices);

        // each action's test on its row: what is on screen, applied or not (user, 2026-11-23: Model test is gone, each screen tests what it decides)
        _tests = SmartActionTest.ForEachKind(Server, kind => _choices.Resolve(kind), _probe,
            UnityGameTranslator.Common.Languages.NameOf(_store.ResolveTargetLanguage()) ?? _store.ResolveTargetLanguage(), _notNow);
        _choices.ShowTests(_tests);
        Closing += (_, _) => _tests.StopAll();

        var cancel = new Button { Content = "Cancel", IsCancel = true };
        cancel.Click += (_, _) => Close();

        // Same shape as the bar of Mod defaults: the button is the receipt, and applying does not close the window.
        _saved = new TextBlock
        {
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = Brush("StatusSuccess"),
            IsVisible = false,
        };
        _applyButton = new Button { Content = "Close", IsDefault = true, Classes = { "primary" } };
        _applyButton.Click += (_, _) =>
        {
            if (Pending() == 0) { Close(); return; }
            Apply();
        };

        var bar = new Border
        {
            Background = Brush("SurfaceBar"),
            BorderBrush = Brush("BorderSubtle"),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(24, 12),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 12,
                HorizontalAlignment = HorizontalAlignment.Right,
                Children = { _saved, cancel, _applyButton },
            },
        };

        var root = new DockPanel();
        DockPanel.SetDock(bar, Dock.Bottom);
        root.Children.Add(bar);
        root.Children.Add(new ScrollViewer { Content = layout });
        return root;
    }

    // ---------------------------------------------------------------- server

    private Control ServerCard()
    {
        _serverLine = new TextBlock
        {
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = Brush("TextPrimary"),
        };

        _openModDefaults = new Button { Content = "Open Mod defaults", FontSize = 12 };
        _openModDefaults.Click += async (_, _) => await OpenModDefaultsAsync();

        _ownServer = new CheckBox { Content = "Use another server for Smart", FontSize = 12 };

        _url = new TextBox { Width = 300, Watermark = Endpoints.OllamaDefault };
        _apiKey = new TextBox { Width = 300, Watermark = "Not needed for a local server", PasswordChar = '*' };
        _ownBlock = new StackPanel { Spacing = 10 };
        _ownBlock.Children.Add(Row("Server", _url));
        _ownBlock.Children.Add(Row("API key", _apiKey));

        _status = new TextBlock
        {
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brush("TextMuted"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        _gear = new SpinningGear(string.Empty, size: 18)
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0),
            IsVisible = false,
        };

        _ownServer.IsCheckedChanged += (_, _) => OnServerChanged();
        _url.TextChanged += (_, _) => OnServerChanged();
        _apiKey.TextChanged += (_, _) => OnServerChanged();

        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(Row("Server", _serverLine, _openModDefaults));
        panel.Children.Add(_ownServer);
        panel.Children.Add(_ownBlock);
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _gear, _status } });
        return Card("AI server", null, panel);
    }

    /// <summary>Puts what is decided on screen. Nothing here is somebody choosing.</summary>
    private void Load()
    {
        var decided = _store.Current.Smart;
        _filling = true;
        try
        {
            _ownServer.IsChecked = decided.HasOwnServer;
            _url.Text = decided.AiUrl ?? "";
            _apiKey.Text = decided.AiApiKey ?? "";
        }
        finally
        {
            _filling = false;
        }

        _choices.Load(decided.All, id => decided.Kinds.GetValueOrDefault(id), decided.Tuning);
        ShowServer();
        RefreshApply();
        RefreshTests();
    }

    /// <summary>The server as the window currently has it: its own when ticked and filled, else the one of Mod defaults.</summary>
    private SmartServer Server() => SmartServers.For(Draft(), _store.Current.AiUrl, _store.Current.AiApiKey);

    /// <summary>What is on screen, as the settings would hold it.</summary>
    private SmartSettings Draft()
    {
        var draft = new SmartSettings();
        if (_ownServer.IsChecked == true && !string.IsNullOrWhiteSpace(_url.Text))
        {
            draft.AiUrl = Endpoints.Canonical(_url.Text.Trim());
            draft.AiApiKey = string.IsNullOrWhiteSpace(_apiKey.Text) ? null : _apiKey.Text.Trim();
        }

        _choices.WriteTo(draft);
        return draft;
    }

    private int Pending() => Draft().ChangesFrom(_store.Current.Smart);

    private void ShowServer()
    {
        var own = _ownServer.IsChecked == true;
        _ownBlock.IsVisible = own;
        _openModDefaults.IsVisible = !own;
        _serverLine.IsVisible = !own;

        if (own) return;

        var url = _store.Current.AiUrl;
        if (string.IsNullOrWhiteSpace(url))
        {
            _serverLine.Text = "Mod defaults has no AI server yet.";
            _serverLine.Foreground = Brush("StatusWarning");
        }
        else
        {
            _serverLine.Text = $"Same as Mod defaults ({url})";
            _serverLine.Foreground = Brush("TextPrimary");
        }
    }

    /// <summary>
    /// The address, the key or the choice of server changed: what was listed for the old one no longer applies. The models already
    /// chosen stay chosen; the list is read again on Refresh (one request, on a click).
    /// </summary>
    private void OnServerChanged()
    {
        if (_filling) return;

        ShowServer();
        _choices.SetModels(Array.Empty<string>());
        Ui.Say(_status, Server().Source == SmartServerSource.NotSet ? "" : "Press Refresh to read the models of this server.");
        RefreshApply();
        RefreshTests();
    }

    private async Task OpenModDefaultsAsync()
    {
        // ⚠ On top of this window, not instead of it: what waits here is still waiting when it is closed.
        if (Ui.DialogAlreadyOpen(this)) return;
        var window = new SettingsWindow(_platform, _store, _aiServers);
        if (!await Ui.ShowOneDialogAsync(this, window)) return;

        ShowServer();
        RefreshApply();
        if (window.Saved) await ReadModelsAsync(asked: false);
    }

    /// <summary>
    /// Lists the models of the server in use. At opening an absent server is an ordinary situation (a laptop away from its server),
    /// said in amber; after a click it is an error.
    /// </summary>
    private async Task ReadModelsAsync(bool asked)
    {
        var server = Server();
        if (server.Source == SmartServerSource.NotSet || string.IsNullOrWhiteSpace(server.Url))
        {
            Ui.Say(_status, "");
            return;
        }

        var models = await new ModelListing(_probe, _status, _gear).ReadAsync(server.Url!, server.Key, asked);
        if (models is null) return;

        var listing = new ModelListing(_probe, _status, _gear);
        var decision = await listing.ReadDecisionAsync(server.Url!, server.Key, models);
        _choices.SetModels(models, decision);
        RefreshTests();
        Ui.Say(_status, ModelListing.Said(models, decision), models.Count == 0 ? Tone.Warning : Tone.Success);
    }

    // ---------------------------------------------------------------- apply

    private void RefreshApply()
    {
        if (_applyButton is null) return;

        var count = Pending();
        _applyButton.Content = count > 0 ? $"Apply ({count})" : "Close";
        if (count > 0) _saved.IsVisible = false;
    }

    /// <summary>
    /// Writes what differs, ONTO the settings the store holds and saves that (never a copy of its own making: the whole object is
    /// persisted — see <see cref="SettingsStore.Save"/>).
    /// </summary>
    private void Apply()
    {
        var count = Pending();
        var draft = Draft();

        var stored = _store.Current;
        stored.Smart.AiUrl = draft.AiUrl;
        stored.Smart.AiApiKey = draft.AiApiKey;
        stored.Smart.All = draft.All;
        stored.Smart.Kinds = draft.Kinds;
        stored.Smart.Tuning = draft.Tuning;
        _store.Save(stored);

        _saved.Text = count == 1 ? "1 change applied" : $"{count} changes applied";
        _saved.IsVisible = true;

        // Reads the store again, which now matches what is on screen, so the button says "Close".
        _applyButton.Content = "Close";
    }
}

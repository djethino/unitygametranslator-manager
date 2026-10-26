using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using UnityGameTranslator.Manager.Core.Install;
using UnityGameTranslator.Manager.Core.Platform;

namespace UnityGameTranslator.Manager.Gui;

public partial class App : Application
{
    /// <summary>
    /// Set when the tool was started by the system's uninstall button, so the removal window opens
    /// over the main one rather than the person having to go and find it.
    ///
    /// The main window still opens underneath: cancelling the removal must leave them somewhere,
    /// and "somewhere" is the tool they were about to remove.
    /// </summary>
    public static bool OpenRemovalOnStart { get; set; }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);

        // The palette comes from the shared library rather than from the XAML — see ThemeResources
        // for what was wrong with the literals it replaces. It has to happen HERE: a
        // {DynamicResource} resolves when its style is applied, so anything posted after the first
        // window exists would reach only what is built next.
        ThemeResources.Apply(this);

        // Every box of one line, before any window exists to hold one.
        SingleLinePaste.Install();

        // 🍎 A pack double-clicked in Finder: macOS hands it to the running app as an event, never
        // as an argument (Windows and Linux pass the path on the command line, Program.Main). Asked
        // here, before the first window: a pack that opened the app arrives right after start-up.
        if (TryGetFeature(typeof(IActivatableLifetime)) is IActivatableLifetime activatable)
            activatable.Activated += OnActivated;
    }

    /// <summary>Packs among the files the system opened with this app, handed to the same inbox as every other way in.</summary>
    private static void OnActivated(object? sender, ActivatedEventArgs e)
    {
        if (e is not FileActivatedEventArgs opened) return;

        foreach (var item in opened.Files)
        {
            if (item.TryGetLocalPath() is { } path && PackFileType.PackIn([path]) is { } pack)
                PackInbox.Deliver(pack);
        }
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // ⚠ Removing brings up the removal window ALONE — not the whole program with a question
            // laid over it. Building the main window means scanning every drive for Unity games and
            // asking the community site about them, which is a great deal of work, and network, to
            // put someone through when they have said they want the thing gone. It also meant the
            // program had every one of its parts running while trying to delete itself.
            desktop.MainWindow = OpenRemovalOnStart
                ? RemovalWindow()
                : new MainWindow();
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static Window RemovalWindow()
    {
        var platform = PlatformFactory.Create();
        return new SelfRemoveWindow(platform, new SelfInstaller(platform), standalone: true);
    }
}

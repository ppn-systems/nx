// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using System.ComponentModel;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using Nx.Releases.Branding;
using Nx.Shell.Theme;
using Nx.UI.ViewModels.Shell;

namespace Nx.Shell.Platform.Desktop;

/// <summary>
/// The desktop around the main window: the tray icon where there is one, hiding instead of closing, and the one way the
/// app comes to the front.
/// </summary>
internal sealed class DesktopShell : IDisposable
{
    private static string AppName => ClientBrand.DisplayName;
    private const int IconSize = 64;
    private static readonly TimeSpan s_storeLimit = TimeSpan.FromSeconds(2);
    private Func<Task>? _checkpointStores;

    private readonly Application _application;
    private readonly Window _window;
    private readonly AppShellViewModel _shell;
    private readonly NativeMenuItem _open = new();
    private readonly NativeMenuItem _quit = new();
    private WindowState _shownState = WindowState.Normal;

    private DesktopShell(Application application, Window window, AppShellViewModel shell)
    {
        _application = application;
        _window = window;
        _shell = shell;
    }

    /// <summary>The tray icon; <see langword="null"/> where there is no tray.</summary>
    internal TrayIcon? Tray { get; private set; }

    /// <summary>The icon while nothing is unread.</summary>
    internal WindowIcon? IdleIcon { get; private set; }

    /// <summary>The icon while something is unread.</summary>
    internal WindowIcon? UnreadIcon { get; private set; }

    /// <summary>Wires the window, the tray, the end of the app and the signals that ask the app to show itself.</summary>
    /// <param name="application">Owns the tray icon.</param>
    /// <param name="window">The main window.</param>
    /// <param name="shell">The shell of the app.</param>
    /// <param name="lifetime">Says when the app ends; the drafts are stored then and the tray icon goes.</param>
    /// <param name="hasTray">True on Windows and macOS.</param>
    /// <param name="activatable">Reports a click on the Dock icon, or <see langword="null"/>.</param>
    /// <param name="instance">Reports a second start, or <see langword="null"/>.</param>
    /// <param name="checkpointStores">Folds the local stores' logs in after the drafts at the end, or <see langword="null"/>.</param>
    public static DesktopShell Attach(
        Application application,
        Window window,
        AppShellViewModel shell,
        IControlledApplicationLifetime lifetime,
        bool hasTray,
        IActivatableLifetime? activatable,
        SingleInstance? instance,
        Func<Task>? checkpointStores = null)
    {
        DesktopShell desktop = new(application, window, shell) { _checkpointStores = checkpointStores };
        window.Closing += desktop.OnClosing;
        window.PropertyChanged += desktop.OnWindowPropertyChanged;
        lifetime.Exit += desktop.OnExit;
        shell.BringToFrontRequested = desktop.BringToFront;
        activatable?.Activated += desktop.OnActivated;

        instance?.OnShowRequested(() => Dispatcher.UIThread.Post(desktop.BringToFront));
        if (hasTray)
        {
            desktop.ShowTray();
        }

        return desktop;
    }

    /// <summary>
    /// Hands the main window to the lifetime, which shows it as the app starts. In the tray the lifetime gets it only
    /// after that moment, so that it stays hidden until the member asks for it.
    /// </summary>
    internal static void Place(IClassicDesktopStyleApplicationLifetime lifetime, Window window, AppShellViewModel shell, bool startsInTray)
    {
        if (!startsInTray)
        {
            lifetime.MainWindow = window;
            return;
        }

        // No window opens to say so, and messages must reach the system's notifications from the first one.
        shell.SetAppInFront(false);
        Dispatcher.UIThread.Post(() => lifetime.MainWindow = window);
    }

    /// <summary>
    /// Whether a closing main window is hidden instead: only when the member asked it to close. A shutdown the system or
    /// the app asks for always goes through.
    /// </summary>
    internal static bool HidesOnClose(WindowCloseReason reason, bool isProgrammatic, bool closeToTray, bool hasTray)
        => hasTray && closeToTray && !isProgrammatic && reason == WindowCloseReason.WindowClosing;

    /// <summary>The logo with a dot, in the colour of the unread badge, in its upper right corner.</summary>
    internal static RenderTargetBitmap DrawUnread(Bitmap logo)
    {
        RenderTargetBitmap bitmap = new(new PixelSize(IconSize, IconSize));
        using DrawingContext context = bitmap.CreateDrawingContext();
        context.DrawImage(logo, new Rect(0, 0, IconSize, IconSize));
        ClientStyles theme = new();
        context.DrawEllipse(BrushOf(theme, "Nx.UnreadBadge"), new Pen(BrushOf(theme, "Nx.TextOnDanger"), 3), new Point(46, 18), 15, 15);
        return bitmap;
    }

    /// <summary>Shows the window, restores it when minimised and activates it, behind the lock when its time has come.</summary>
    public void BringToFront()
    {
        // Before the window shows anything.
        _ = _shell.EvaluateIdleLock();
        _window.Show();
        if (_window.WindowState == WindowState.Minimized)
        {
            _window.WindowState = _shownState;
        }

        _window.Activate();
    }

    /// <summary>Removes the tray icon and ends the subscriptions to the shell.</summary>
    public void Dispose()
    {
        _window.Closing -= this.OnClosing;
        _window.PropertyChanged -= this.OnWindowPropertyChanged;
        if (this.Tray is { } tray)
        {
            _shell.PropertyChanged -= this.OnShellPropertyChanged;
            _shell.L.LocaleChanged -= this.ShowTrayState;
            TrayIcon.SetIcons(_application, []);
            tray.Dispose();
        }
    }

    // The tray is outside every window, so its colours are read from the palette itself; the badge is one in both themes.
    private static IBrush BrushOf(ClientStyles theme, string key)
        => theme.TryGetResource(key, ThemeVariant.Light, out object? value) && value is IBrush brush
            ? brush
            : throw new InvalidOperationException("The theme resources hold no " + key + ".");

    private void ShowTray()
    {
        using (Stream stream = AssetLoader.Open(new Uri("avares://Nx.UI.Components/Assets/logo.ico")))
        {
            using Bitmap logo = new(stream);
            using RenderTargetBitmap unread = DrawUnread(logo);
            this.IdleIcon = new WindowIcon(logo);
            this.UnreadIcon = new WindowIcon(unread);
        }

        _open.Click += (_, _) => this.BringToFront();
        _quit.Click += (_, _) => _shell.QuitApplicationCommand.Execute(null);
        this.Tray = new TrayIcon { Menu = new NativeMenu { _open, _quit } };

        // Raised on Windows only; on macOS the icon opens its menu.
        this.Tray.Clicked += (_, _) => this.BringToFront();
        this.ShowTrayState();
        _shell.PropertyChanged += this.OnShellPropertyChanged;
        _shell.L.LocaleChanged += this.ShowTrayState;
        TrayIcon.SetIcons(_application, [this.Tray]);
        _shell.Settings.HasTray = true;
    }

    private void ShowTrayState()
    {
        _open.Header = _shell.L.Get("TrayOpenLabel");
        _quit.Header = _shell.L.MenuQuitLabel;
        if (this.Tray is { } tray)
        {
            tray.Icon = _shell.HasUnread ? this.UnreadIcon : this.IdleIcon;
            tray.ToolTipText = _shell.HasUnread ? _shell.L.Get("TrayUnreadTooltip") : AppName;
        }
    }

    private void OnShellPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppShellViewModel.HasUnread))
        {
            this.ShowTrayState();
        }
    }

    // Every way the app ends in the ordinary way comes here, and the process is gone when this returns. So the UI
    // thread waits; the store writes on a thread of its own and needs nothing from this one.
    private void OnExit(object? sender, ControlledApplicationLifetimeExitEventArgs e)
    {
        try
        {
            long start = TimeProvider.System.GetTimestamp();
            _ = _shell.StoreDraftsAsync().Wait(s_storeLimit);

            // The drafts first. A checkpoint that does not fit in what is left of the wait is not waited for.
            TimeSpan left = s_storeLimit - TimeProvider.System.GetElapsedTime(start);
            if (_checkpointStores is not null && left > TimeSpan.Zero)
            {
                _ = _checkpointStores().Wait(left);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A store that fails does not keep the app open, and a draft is never written to a log.
        }

        this.Dispose();
    }

    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (HidesOnClose(e.CloseReason, e.IsProgrammatic, _shell.Settings.CloseToTray, this.Tray is not null))
        {
            e.Cancel = true;
            _shell.ClosePhotoViewers();
            _window.Hide();
            _shell.NoteHiddenToTray();
        }
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Window.WindowStateProperty && _window.WindowState != WindowState.Minimized)
        {
            _shownState = _window.WindowState;
        }
    }

    // macOS reports a click on the Dock icon as a reopen.
    private void OnActivated(object? sender, ActivatedEventArgs e)
    {
        if (e.Kind == ActivationKind.Reopen)
        {
            this.BringToFront();
        }
    }
}

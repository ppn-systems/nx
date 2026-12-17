// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Nx.Shell.Platform;
using Nx.Shell.Services;
using Nx.UI.Components.Views;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Preferences;
using Nx.UI.Core.Storage;
using Nx.UI.Core.Trust;
using Nx.UI.ViewModels.Shell;

namespace Nx.Shell;

/// <summary>
/// Shared Avalonia application entry point for all Nx client heads.
/// </summary>
public sealed class ShellApplication : Application
{
    private AppShellViewModel? _shellViewModel;
    private Window? _mainWindow;

    /// <inheritdoc />
    public override void Initialize() => this.Styles.Add(new FluentTheme());

    /// <inheritdoc />
    public override void OnFrameworkInitializationCompleted()
    {
        UIDispatcher dispatcher = new();
        LocalizationService localization = new();
        JsonFileKnownHostStore knownHosts = new();
        ServerConnectionGateway gateway = new(knownHosts, localization: localization);
        JsonFileUserPreferencesStore preferencesStore = new();
        LocalStorageUsageService storageService = new();
        DesktopStartupRegistrationService startupService = new();
        DesktopNotificationService notificationService = new();
        _shellViewModel = AppShellViewModel.CreateShowcaseShell(
            dispatcher,
            startInWorkspace: true,
            connectionGateway: gateway,
            localization: localization,
            preferencesStore: preferencesStore,
            storageService: storageService,
            startupService: startupService,
            notificationService: notificationService);
        _shellViewModel.PropertyChanged += this.OnShellPropertyChanged;
        _shellViewModel.L.LocaleChanged += this.OnLocaleChanged;
        this.ApplyThemePreference(_shellViewModel.ThemePreference);
        _ = this.LoadPreferencesAsync(_shellViewModel);

        AppShellView rootView = new()
        {
            DataContext = _shellViewModel,
        };

        FontFamily defaultFont = new("avares://Avalonia.Fonts.Inter/Assets#Inter, Inter, Segoe UI, sans-serif");

        if (this.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _shellViewModel.QuitRequested = () => desktop.Shutdown();
            _shellViewModel.CanQuit = true;
            _mainWindow = new Window
            {
                Title = _shellViewModel.L.WindowTitle,
                Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://Nx.UI.Components/Assets/logo.ico"))),
                Width = 1320,
                Height = 840,
                MinWidth = 420,
                MinHeight = 560,
                FontFamily = defaultFont,
                Content = rootView,
            };
            desktop.MainWindow = _mainWindow;
        }
        else if (this.ApplicationLifetime is ISingleViewApplicationLifetime singleView)
        {
            rootView.FontFamily = defaultFont;
            singleView.MainView = rootView;
        }

        base.OnFrameworkInitializationCompleted();
    }

    private async System.Threading.Tasks.Task LoadPreferencesAsync(AppShellViewModel shell)
    {
        await shell.Settings.LoadAsync().ConfigureAwait(true);
        this.ApplyThemePreference(shell.ThemePreference);
        this.OnLocaleChanged();
    }

    private void OnLocaleChanged()
    {
        if (_mainWindow is not null && _shellViewModel is not null)
        {
            _mainWindow.Title = _shellViewModel.L.WindowTitle;
        }
    }

    private void OnShellPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_shellViewModel is not null
            && string.Equals(e.PropertyName, nameof(AppShellViewModel.ThemePreference), StringComparison.Ordinal))
        {
            this.ApplyThemePreference(_shellViewModel.ThemePreference);
        }
    }

    private void ApplyThemePreference(ThemePreference preference)
        => this.RequestedThemeVariant = preference switch
        {
            ThemePreference.Light => ThemeVariant.Light,
            ThemePreference.Dark => ThemeVariant.Dark,
            ThemePreference.System => ThemeVariant.Default,
            _ => ThemeVariant.Default,
        };
}

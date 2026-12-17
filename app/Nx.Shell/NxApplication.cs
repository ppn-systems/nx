// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Nx.Shell.Platform;
using Nx.UI.Components.Views;
using Nx.UI.Core.Platform;
using Nx.UI.ViewModels.Shell;

namespace Nx.Shell;

/// <summary>
/// Shared Avalonia application entry point for all Nx client heads.
/// </summary>
public sealed class NxApplication : Application
{
    private AppShellViewModel? _shellViewModel;

    /// <inheritdoc />
    public override void Initialize() => this.Styles.Add(new FluentTheme());

    /// <inheritdoc />
    public override void OnFrameworkInitializationCompleted()
    {
        AvaloniaUiDispatcher dispatcher = new();
        _shellViewModel = AppShellViewModel.CreateShowcaseShell(dispatcher, startInWorkspace: true);
        _shellViewModel.PropertyChanged += this.OnShellPropertyChanged;
        this.ApplyThemePreference(_shellViewModel.ThemePreference);

        AppShellView rootView = new()
        {
            DataContext = _shellViewModel,
        };

        FontFamily defaultFont = new("avares://Avalonia.Fonts.Inter/Assets#Inter, Inter, Segoe UI, sans-serif");

        if (this.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new Window
            {
                Title = "Nx — Tin nhắn nội bộ & Đa kênh",
                Width = 1320,
                Height = 840,
                MinWidth = 420,
                MinHeight = 560,
                FontFamily = defaultFont,
                Content = rootView,
            };
        }
        else if (this.ApplicationLifetime is ISingleViewApplicationLifetime singleView)
        {
            rootView.FontFamily = defaultFont;
            singleView.MainView = rootView;
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void OnShellPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_shellViewModel is not null
            && string.Equals(e.PropertyName, nameof(AppShellViewModel.ThemePreference), StringComparison.Ordinal))
        {
            this.ApplyThemePreference(_shellViewModel.ThemePreference);
        }
    }

    private void ApplyThemePreference(NxThemePreference preference)
        => this.RequestedThemeVariant = preference switch
        {
            NxThemePreference.Light => ThemeVariant.Light,
            NxThemePreference.Dark => ThemeVariant.Dark,
            NxThemePreference.System => ThemeVariant.Default,
            _ => ThemeVariant.Default,
        };
}

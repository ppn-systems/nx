// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Themes.Fluent;

namespace Nx.Shell;

/// <summary>
/// Shared Avalonia application entry point for all Nx client heads.
/// </summary>
public sealed class NxApplication : Application
{
    /// <inheritdoc />
    public override void Initialize() => this.Styles.Add(new FluentTheme());

    /// <inheritdoc />
    public override void OnFrameworkInitializationCompleted()
    {
        TextBlock placeholder = new()
        {
            Text = "Nx",
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };

        if (this.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new Window
            {
                Title = "Nx",
                Width = 1080,
                Height = 720,
                Content = placeholder,
            };
        }
        else if (this.ApplicationLifetime is ISingleViewApplicationLifetime singleView)
        {
            singleView.MainView = placeholder;
        }

        base.OnFrameworkInitializationCompleted();
    }
}

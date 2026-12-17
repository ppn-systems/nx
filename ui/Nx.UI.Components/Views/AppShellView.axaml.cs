// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Avalonia.Controls;

namespace Nx.UI.Components.Views;

/// <summary>
/// Root shell view switching between the Choose-Server onboarding flow and the active 3-pane workspace.
/// </summary>
public sealed partial class AppShellView : UserControl
{
    /// <summary>Initializes a new <see cref="AppShellView"/>.</summary>
    public AppShellView() => this.InitializeComponent();
}

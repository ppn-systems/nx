// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Avalonia.Controls;

namespace Nx.UI.Components.Views.Shell;

/// <summary>The screen of a start, until it is known what to show: no sign-in form in between.</summary>
public sealed partial class StartScreenView : UserControl
{
    /// <summary>Initializes a new <see cref="StartScreenView"/>.</summary>
    public StartScreenView() => this.InitializeComponent();
}

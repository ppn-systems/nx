// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Avalonia.Controls;

namespace Nx.UI.Components.Views;

/// <summary>
/// Choose-server view: server address entry, TOFU public-key confirmation, then sign-in.
/// </summary>
public sealed partial class ChooseServerView : UserControl
{
    /// <summary>Initializes a new <see cref="ChooseServerView"/>.</summary>
    public ChooseServerView() => this.InitializeComponent();
}

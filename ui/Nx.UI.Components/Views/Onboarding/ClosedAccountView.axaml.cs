// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Avalonia.Controls;

namespace Nx.UI.Components.Views.Onboarding;

/// <summary>Full-window screen of an account whose stored data is closed until the server answers.</summary>
public sealed partial class ClosedAccountView : UserControl
{
    /// <summary>Initializes a new <see cref="ClosedAccountView"/>.</summary>
    public ClosedAccountView() => this.InitializeComponent();
}

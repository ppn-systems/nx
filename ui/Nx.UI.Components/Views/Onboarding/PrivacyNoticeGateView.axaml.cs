// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Avalonia.Controls;

namespace Nx.UI.Components.Views.Onboarding;

/// <summary>Full-window blocking privacy notice gate; it has no close button.</summary>
public sealed partial class PrivacyNoticeGateView : UserControl
{
    /// <summary>Initializes a new <see cref="PrivacyNoticeGateView"/>.</summary>
    public PrivacyNoticeGateView() => this.InitializeComponent();
}

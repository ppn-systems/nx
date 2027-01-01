// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Avalonia.Controls;

namespace Nx.UI.Components.Views.Profile;

/// <summary>
/// Zalo-style User and Colleague Profile dialog with S3-backed avatar/cover upload and personal info editing.
/// </summary>
public sealed partial class ProfileDialogView : UserControl
{
    /// <summary>Initializes a new <see cref="ProfileDialogView"/>.</summary>
    public ProfileDialogView() => this.InitializeComponent();
}

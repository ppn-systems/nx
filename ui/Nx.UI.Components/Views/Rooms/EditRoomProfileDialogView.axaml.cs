// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Avalonia.Controls;

namespace Nx.UI.Components.Views.Rooms;

/// <summary>
/// Dialog for renaming a group/channel, editing its topic, and uploading its S3 avatar.
/// </summary>
public sealed partial class EditRoomProfileDialogView : UserControl
{
    /// <summary>Initializes a new <see cref="EditRoomProfileDialogView"/>.</summary>
    public EditRoomProfileDialogView() => this.InitializeComponent();
}

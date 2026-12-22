// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Avalonia.Controls;
using Avalonia.Input;
using Nx.UI.ViewModels.Workspace.Rooms;

namespace Nx.UI.Components.Views;

/// <summary>
/// Modal dialog for renaming a group/channel, editing its topic, and uploading its S3 avatar.
/// </summary>
public sealed partial class EditRoomProfileModalView : UserControl
{
    /// <summary>Initializes a new <see cref="EditRoomProfileModalView"/>.</summary>
    public EditRoomProfileModalView() => this.InitializeComponent();

    private void OnBackdropPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (ReferenceEquals(e.Source, sender) && this.DataContext is EditRoomProfileModalViewModel vm)
        {
            vm.CloseCommand.Execute(null);
        }
    }
}

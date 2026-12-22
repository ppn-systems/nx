// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Avalonia.Controls;
using Avalonia.Input;
using Nx.UI.ViewModels.Workspace.Rooms;

namespace Nx.UI.Components.Views;

/// <summary>
/// Modal dialog for selecting conversation notification mute duration.
/// </summary>
public sealed partial class MuteConversationModalView : UserControl
{
    /// <summary>Initializes a new <see cref="MuteConversationModalView"/>.</summary>
    public MuteConversationModalView() => this.InitializeComponent();

    private void OnBackdropPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (ReferenceEquals(e.Source, sender) && this.DataContext is MuteConversationModalViewModel vm)
        {
            vm.CloseCommand.Execute(null);
        }
    }
}

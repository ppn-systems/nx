// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Nx.UI.Core.Workspace;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Rooms;

namespace Nx.UI.Components.Views.Workspace;

/// <summary>
/// The small fade and shift of a view's content when the other section of conversations comes on screen, and, for the
/// view of the conversation, again when the conversation that follows it arrives. Nothing waits for it, and input works
/// from the first moment.
/// </summary>
internal sealed class SectionEntrance(Control content, bool showsConversation)
{
    private WorkspaceViewModel? _workspace;
    private bool _awaitingRoom;

    public void Follow(WorkspaceViewModel? workspace)
    {
        if (_workspace is not null)
        {
            _workspace.Navigation.PropertyChanged -= this.OnNavigationChanged;
            _workspace.Room.PropertyChanged -= this.OnRoomChanged;
        }

        _workspace = workspace;
        if (_workspace is not null)
        {
            _workspace.Navigation.PropertyChanged += this.OnNavigationChanged;
            _workspace.Room.PropertyChanged += this.OnRoomChanged;
        }
    }

    private void OnNavigationChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.Equals(e.PropertyName, nameof(WorkspaceNavigationViewModel.ActiveSection), StringComparison.Ordinal)
            && _workspace?.Navigation.ActiveSection is WorkspaceSection.InternalChat or WorkspaceSection.Omnichannel)
        {
            _awaitingRoom = showsConversation && _workspace.Room.ActiveRoomId == Guid.Empty;
            this.Play();
        }
    }

    private void OnRoomChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_awaitingRoom
            && string.Equals(e.PropertyName, nameof(ActiveRoomViewModel.ActiveRoomId), StringComparison.Ordinal)
            && _workspace?.Room.ActiveRoomId != Guid.Empty)
        {
            _awaitingRoom = false;
            this.Play();
        }
    }

    // Without the theme there is nothing to move with.
    private void Play()
    {
        if (!content.TryFindResource("Nx.Motion.Content", out object? duration) || duration is not TimeSpan length
            || !content.TryFindResource("Nx.Motion.Shift", out object? shift) || shift is not double offset
            || !content.TryFindResource("Nx.Motion.StartOpacity", out object? start) || start is not double opacity
            || !content.TryFindResource("Nx.Motion.Easing", out object? curve) || curve is not Easing easing)
        {
            return;
        }

        content.Transitions = null;
        content.Opacity = opacity;
        content.RenderTransform = TransformOperations.Parse(string.Create(CultureInfo.InvariantCulture, $"translateX({offset}px)"));

        // After the frame that shows the start of the move.
        Dispatcher.UIThread.Post(
            () =>
            {
                content.Transitions =
                [
                    new DoubleTransition { Property = Visual.OpacityProperty, Duration = length, Easing = easing },
                    new TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = length, Easing = easing },
                ];
                content.Opacity = 1;
                content.RenderTransform = TransformOperations.Parse("translateX(0px)");
            },
            DispatcherPriority.Background);
    }
}

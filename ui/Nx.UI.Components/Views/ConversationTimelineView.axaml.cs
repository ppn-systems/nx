// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Nx.UI.Components.Services;
using Nx.UI.Components.Views.Workspace;
using Nx.UI.ViewModels.Workspace;

namespace Nx.UI.Components.Views;

/// <summary>One open conversation: header, banners, message list, composer and message dialogs. Files dropped on it are attached.</summary>
public sealed partial class ConversationTimelineView : UserControl
{
    /// <summary>Initializes a new <see cref="ConversationTimelineView"/>.</summary>
    public ConversationTimelineView()
    {
        this.InitializeComponent();
        SectionEntrance entrance = new(this, showsConversation: true);
        this.DataContextChanged += (_, _) => entrance.Follow(this.DataContext as WorkspaceViewModel);

        this.AddHandler(DragDrop.DragEnterEvent, this.OnDragOverConversation);
        this.AddHandler(DragDrop.DragOverEvent, this.OnDragOverConversation);
        this.AddHandler(DragDrop.DragLeaveEvent, this.OnDragLeaveConversation);
        this.AddHandler(DragDrop.DropEvent, this.OnDropOnConversation);
    }

    /// <summary>Shows or hides the narrow-viewport back button.</summary>
    public void SetCompactMode(bool isCompact) => Header.SetCompactMode(isCompact);

    private void OnDragOverConversation(object? sender, DragEventArgs e)
    {
        WorkspaceViewModel? target = this.AnswerDrag(e);
        DropHint.IsVisible = target is not null;
        if (target is not null)
        {
            DropHintText.Text = target.L.Format("ComposerDropFilesHintFormat", target.Room.ActiveRoomTitle);
        }
    }

    private void OnDragLeaveConversation(object? sender, DragEventArgs e) => DropHint.IsVisible = false;

    private void OnDropOnConversation(object? sender, DragEventArgs e)
    {
        DropHint.IsVisible = false;

        // Taken before anything is awaited: the platform releases the drag data.
        if (this.AnswerDrag(e) is not { } target || e.DataTransfer.TryGetFiles() is not { Length: > 0 } items)
        {
            return;
        }

        IReadOnlyList<IStorageItem> dropped = items;
        _ = target.MessageComposer.Attachments.TryAttachAsync(() => StorageItemReader.ReadForAttachingAsync(dropped, CancellationToken.None));
    }

    // Sets the effect the source is told, and returns where the files of this drag would go.
    private WorkspaceViewModel? AnswerDrag(DragEventArgs e)
    {
        if (!e.DataTransfer.Contains(DataFormat.File))
        {
            // Not ours, so not marked handled. Allowing drops would otherwise tell the source its move was taken.
            e.DragEffects = DragDropEffects.None;
            return null;
        }

        e.Handled = true;
        if (this.DataContext is not WorkspaceViewModel workspace
            || !workspace.MessageComposer.IsComposerVisible
            || workspace.MessageTimeline.MessageActions.IsEditOpen
            || workspace.MessageTimeline.MessageActions.IsRecallOpen)
        {
            e.DragEffects = DragDropEffects.None;
            return null;
        }

        // Copy, never move: a file manager may delete the source after a move.
        e.DragEffects &= DragDropEffects.Copy;
        return e.DragEffects == DragDropEffects.None ? null : workspace;
    }
}

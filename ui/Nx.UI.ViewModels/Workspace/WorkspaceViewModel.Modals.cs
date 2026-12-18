// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Workspace;

public sealed partial class WorkspaceViewModel
{
    /// <summary>Toggles the right-hand contextual details drawer.</summary>
    [RelayCommand]
    private void ToggleDetailsPane() => this.IsDetailsPaneOpen = !this.IsDetailsPaneOpen;

    /// <summary>Navigates back to the conversation list on narrow/mobile layouts.</summary>
    [RelayCommand]
    private void BackToConversationList() => this.IsMobileConversationOpen = false;

    /// <summary>Opens the Create Channel modal overlay.</summary>
    [RelayCommand]
    private void OpenCreateChannel()
    {
        this.NewChannelName = string.Empty;
        this.NewChannelTopic = string.Empty;
        this.NewChannelIsPrivate = false;
        this.IsCreateChannelOpen = true;
    }

    /// <summary>Closes the Create Channel modal overlay.</summary>
    [RelayCommand]
    private void CloseCreateChannel() => this.IsCreateChannelOpen = false;

    /// <summary>Creates a new channel and navigates straight into it.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task CreateChannelAsync(CancellationToken ct)
    {
        string trimmedName = (this.NewChannelName ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmedName))
        {
            return;
        }

        ConversationRoomItem created = await _session
            .CreateChannelAsync(trimmedName, (this.NewChannelTopic ?? string.Empty).Trim(), this.NewChannelIsPrivate, ct)
            .ConfigureAwait(true);

        _cache.InsertRoom(0, created);
        this.IsCreateChannelOpen = false;
        this.ActiveSection = WorkspaceSection.InternalChat;
        this.ActiveFilter = ConversationFilterKind.All;
        this.RebuildFilterTabs();
        this.RefreshConversationList();
        await this.SelectRoomAsync(created.RoomId, ct).ConfigureAwait(true);
    }
}

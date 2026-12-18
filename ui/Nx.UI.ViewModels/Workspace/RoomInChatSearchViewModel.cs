// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;
using Nx.UI.ViewModels.Abstractions;
using Nx.UI.ViewModels.Collections;

namespace Nx.UI.ViewModels.Workspace;

/// <summary>In-chat message search of the details drawer.</summary>
public sealed partial class RoomInChatSearchViewModel : ObservableObject
{
    private readonly IWorkspaceSession _session;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly IActiveRoomContext _room;
    private readonly Action<Guid> _jumpToMessage;

    /// <summary>Creates the search over the active-room context.</summary>
    public RoomInChatSearchViewModel(
        IWorkspaceSession session,
        LocalizationService localization,
        TimeProvider time,
        IActiveRoomContext room,
        Action<Guid> jumpToMessage)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(jumpToMessage);
        _session = session;
        _loc = localization;
        _time = time;
        _room = room;
        _jumpToMessage = jumpToMessage;
    }

    /// <summary>Search hits returned inside the <c>Search in chat</c> sub-pane.</summary>
    public ObservableRangeList<RoomSearchHitViewModel> Results { get; } = [];

    /// <summary>In-chat search keyword.</summary>
    [ObservableProperty]
    public partial string Query { get; set; } = string.Empty;

    /// <summary>Clears the results and the keyword.</summary>
    public void Reset()
    {
        this.Results.Clear();
        this.Query = string.Empty;
    }

    /// <summary>Searches the active room for <see cref="Query"/>.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task ExecuteAsync()
    {
        ConversationRoomItem? room = _room.ActiveRoom;
        if (room is null)
        {
            return;
        }

        DateTimeOffset now = _time.GetUtcNow();
        IReadOnlyList<ChatMessageItem> hits = await _session
            .SearchRoomMessagesAsync(room.RoomId, this.Query, null, null, null)
            .ConfigureAwait(true);

        List<RoomSearchHitViewModel> vms = new(hits.Count);
        for (int i = 0; i < hits.Count; i++)
        {
            ChatMessageItem hit = hits[i];
            vms.Add(new RoomSearchHitViewModel(
                hit.MessageId,
                hit.SenderName,
                hit.Body,
                RelativeTimeFormatter.FormatShort(hit.CreatedAtUtc, now, _loc),
                _jumpToMessage));
        }

        this.Results.ReplaceAll(vms);
    }
}

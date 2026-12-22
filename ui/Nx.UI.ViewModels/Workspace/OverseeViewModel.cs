// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Workspace;

/// <summary>
/// Read-only, audited oversee entry: lists non-member channels for a holder of
/// <c>compliance.oversee.read</c> and opens them through the normal room selection.
/// Nothing loaded here is persisted.
/// </summary>
public sealed partial class OverseeViewModel : ObservableObject
{
    /// <summary>Explicit-only permission that gates the oversee entry.</summary>
    public const string Permission = "compliance.oversee.read";

    private readonly IWorkspaceSession _session;
    private readonly LocalizationService _loc;
    private readonly Action<IReadOnlyList<ConversationRoomItem>> _apply;
    private readonly Func<Guid, Task> _openRoom;

    /// <summary>Creates the oversee entry over the session and the workspace hooks.</summary>
    public OverseeViewModel(
        IWorkspaceSession session,
        LocalizationService localization,
        Action<IReadOnlyList<ConversationRoomItem>> apply,
        Func<Guid, Task> openRoom)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(apply);
        ArgumentNullException.ThrowIfNull(openRoom);
        _session = session;
        _loc = localization;
        _apply = apply;
        _openRoom = openRoom;
    }

    /// <summary>True when the signed-in account holds the oversee permission.</summary>
    public bool IsAvailable => _session.Account.EffectivePermissions.Contains(Permission);

    /// <summary>Rooms returned by the last audited listing (in memory only).</summary>
    public IReadOnlyList<ConversationRoomItem> Rooms { get; private set; } = [];

    /// <summary>True when the last listing has more pages.</summary>
    [ObservableProperty]
    public partial bool HasMore { get; set; }

    /// <summary>Localized status line: empty, denied or blank.</summary>
    [ObservableProperty]
    public partial string StatusText { get; set; } = string.Empty;

    /// <summary>Loads the audited room list and merges the rooms into the conversation list.</summary>
    [RelayCommand]
    public async Task OpenAsync(CancellationToken ct = default)
    {
        if (!this.IsAvailable)
        {
            this.StatusText = _loc.OverseeAccessDenied;
            return;
        }

        (OpStatus status, bool hasMore, IReadOnlyList<ConversationRoomItem> rooms) =
            await _session.ListOverseeRoomsAsync(Guid.Empty, 50, ct).ConfigureAwait(true);
        if (status != OpStatus.Ok)
        {
            this.StatusText = _loc.OverseeAccessDenied;
            return;
        }

        this.Rooms = rooms;
        this.HasMore = hasMore;
        this.StatusText = rooms.Count == 0 ? _loc.OverseeRoomListEmpty : string.Empty;
        _apply(rooms);
    }

    /// <summary>Loads the next page of oversee rooms after the last known room.</summary>
    [RelayCommand]
    public async Task LoadMoreAsync(CancellationToken ct = default)
    {
        if (!this.IsAvailable || !this.HasMore || this.Rooms.Count == 0)
        {
            return;
        }

        (OpStatus status, bool hasMore, IReadOnlyList<ConversationRoomItem> rooms) =
            await _session.ListOverseeRoomsAsync(this.Rooms[^1].RoomId, 50, ct).ConfigureAwait(true);
        if (status != OpStatus.Ok)
        {
            return;
        }

        this.Rooms = [.. this.Rooms, .. rooms];
        this.HasMore = hasMore;
        _apply(rooms);
    }

    /// <summary>Opens one oversee room; the session performs exactly one audited read.</summary>
    [RelayCommand]
    public Task OpenOverseeRoomAsync(Guid roomId) => _openRoom(roomId);
}

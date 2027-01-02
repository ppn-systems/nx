// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.ViewModels.Workspace.Notices;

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
    private readonly Action _close;
    private readonly ActionNotice _notice;
    private int _listing;

    /// <summary>Creates the oversee entry over the session and the workspace hooks.</summary>
    public OverseeViewModel(
        IWorkspaceSession session,
        LocalizationService localization,
        Action<IReadOnlyList<ConversationRoomItem>> apply,
        Action close,
        ActionNotice notice)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(apply);
        ArgumentNullException.ThrowIfNull(close);
        ArgumentNullException.ThrowIfNull(notice);
        _notice = notice;
        _session = session;
        _loc = localization;
        _apply = apply;
        _close = close;
    }

    /// <summary>Raised after the rooms of a listing just opened are in the conversation list.</summary>
    public event Action? Listed;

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

    /// <summary>True while overseen rooms are in the conversation list: the entry closes the listing.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EntryLabel))]
    public partial bool IsOpen { get; internal set; }

    /// <summary>Name of the entry: what pressing it does.</summary>
    public string EntryLabel => this.IsOpen ? _loc.OverseeCloseLabel : _loc.OverseeEntryLabel;

    internal void NotifyLocaleChanged() => this.OnPropertyChanged(nameof(this.EntryLabel));

    /// <summary>Forgets the listing: the reloaded room list no longer holds its rooms, so there is no next page of it.</summary>
    internal void Forget()
    {
        _listing++;
        this.Rooms = [];
        this.HasMore = false;
    }

    /// <summary>Reads the right again. Without it there is no next page to ask for.</summary>
    internal void RightsChanged()
    {
        this.OnPropertyChanged(nameof(this.IsAvailable));
        if (!this.IsAvailable)
        {
            this.Forget();
        }
    }

    [RelayCommand]
    internal void DismissStatus() => this.StatusText = string.Empty;

    /// <summary>Opens the listing, or closes it while its rooms are in the conversation list.</summary>
    [RelayCommand]
    private Task ToggleAsync(CancellationToken ct)
    {
        if (!this.IsOpen)
        {
            return this.OpenAsync(ct);
        }

        // Forgotten first, so that a page still on its way is dropped.
        this.Forget();
        _close();
        return Task.CompletedTask;
    }

    // Loads the audited room list and merges the rooms into the conversation list.
    private async Task OpenAsync(CancellationToken ct)
    {
        if (!this.IsAvailable)
        {
            this.StatusText = _loc.OverseeAccessDenied;
            return;
        }

        this.StatusText = string.Empty;
        if (await this.ListAsync(Guid.Empty, ct).ConfigureAwait(true) is not (bool hasMore, IReadOnlyList<ConversationRoomItem> rooms))
        {
            return;
        }

        this.Rooms = rooms;
        this.HasMore = hasMore;
        this.StatusText = rooms.Count == 0 ? _loc.OverseeRoomListEmpty : string.Empty;
        _apply(rooms);
        this.Listed?.Invoke();
    }

    /// <summary>Loads the next page of oversee rooms after the last known room.</summary>
    [RelayCommand]
    public async Task LoadMoreAsync(CancellationToken ct = default)
    {
        if (!this.IsAvailable || !this.HasMore || this.Rooms.Count == 0)
        {
            return;
        }

        int asked = _listing;
        if (await this.ListAsync(this.Rooms[^1].RoomId, ct).ConfigureAwait(true) is not (bool hasMore, IReadOnlyList<ConversationRoomItem> rooms)
            || asked != _listing)
        {
            return;
        }

        this.Rooms = [.. this.Rooms, .. rooms];
        this.HasMore = hasMore;
        _apply(rooms);
    }

    // One page of the listing, or null after the member was told why there is none.
    private async Task<(bool HasMore, IReadOnlyList<ConversationRoomItem> Rooms)?> ListAsync(Guid afterRoomId, CancellationToken ct)
    {
        (bool done, (OpStatus Status, bool HasMore, IReadOnlyList<ConversationRoomItem> Rooms) page) = await _notice
            .RunAsync(
                () => _session.Oversee.ListRoomsAsync(afterRoomId, 50, ct),
                static answer => answer.Status,
                this.RefusalText)
            .ConfigureAwait(true);
        return done ? (page.HasMore, page.Rooms) : null;
    }

    private string RefusalText(OpStatus status)
        => status switch
        {
            OpStatus.Forbidden or OpStatus.Unauthorized => _loc.OverseeAccessDenied,
            OpStatus.RateLimited => _loc.RateLimitedNotice,
            OpStatus.Ok or OpStatus.NotFound or OpStatus.Invalid or OpStatus.Conflict or OpStatus.Unavailable or OpStatus.Fault or OpStatus.Stale or _ => _loc.ActionFailedNotice,
        };
}

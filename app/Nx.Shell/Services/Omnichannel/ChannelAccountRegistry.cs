// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Shell.Services.Abstractions;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Accounts;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Rooms;

namespace Nx.Shell.Services.Omnichannel;

/// <summary>Known channel-account states: refresh from the server, apply pushes to the rooms and expose manager notices.</summary>
internal sealed class ChannelAccountRegistry : IChannelAccountWorkspaceSession
{
    private readonly IChannelAccountSocketClient _socket;
    private readonly IWorkspaceSessionState _state;
    private readonly ChannelRoomStore _rooms;
    private readonly ConcurrentDictionary<Guid, (ChannelKind Kind, string DisplayName, ChannelAccountState State, Guid ManagerMemberId)> _accounts = new();
    private volatile bool _callerCanManage;
    private volatile bool _listed;
    private volatile ChannelPollFeatures _pollFeatures;
    private volatile bool _friendAnswersEnabled;

    public ChannelAccountRegistry(IChannelAccountSocketClient socket, IWorkspaceSessionState state, ChannelRoomStore rooms)
    {
        ArgumentNullException.ThrowIfNull(socket);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(rooms);
        _socket = socket;
        _state = state;
        _rooms = rooms;
    }

    /// <summary>Raised with the accounts that need a manager's attention after a refresh or a push.</summary>
    public event Action<IReadOnlyList<ChannelAccountNoticeItem>>? ChannelAccountNoticesChanged;

    /// <summary>Whether the server has listed the accounts and none is connected; a disabled account is not.</summary>
    public bool HasNoChannelAccount => _listed && _accounts.Values.All(static a => a.State == ChannelAccountState.Disabled);

    /// <summary>Whether this server reads the results of provider polls; without it there is nothing to ask for.</summary>
    internal bool CanReadPolls => (_pollFeatures & ChannelPollFeatures.Read) != 0;

    /// <summary>Whether this server sends votes, ends and creates of provider polls.</summary>
    internal bool CanActOnPolls => (_pollFeatures & ChannelPollFeatures.Act) != 0;

    /// <summary>Whether this server lets agents answer received friend requests; <see langword="null"/> until it said.</summary>
    internal bool? CanAnswerFriendInvites => _listed ? _friendAnswersEnabled : null;

    /// <summary>Forgets that the server has listed the accounts: what it said before the member's rights changed.</summary>
    internal void ForgetListed() => _listed = false;

    /// <summary>The accounts the server listed, by name.</summary>
    internal IReadOnlyList<CustomerChannelAccount> Known()
        => [.. _accounts.Select(static a => new CustomerChannelAccount(a.Key, a.Value.DisplayName)).OrderBy(static a => a.Name, StringComparer.OrdinalIgnoreCase)];

    /// <summary>Returns the current notices without a server call.</summary>
    public Task<IReadOnlyList<ChannelAccountNoticeItem>> LoadChannelAccountNoticesAsync(CancellationToken ct = default)
        => Task.FromResult(this.BuildNotices());

    /// <summary>Returns whether the signed-in member manages the account; both ids must be non-empty.</summary>
    public bool IsChannelAccountManager(Guid channelAccountId)
        => channelAccountId != Guid.Empty
        && _state.Account.MemberId != Guid.Empty
        && _accounts.TryGetValue(channelAccountId, out (ChannelKind Kind, string DisplayName, ChannelAccountState State, Guid ManagerMemberId) account)
        && account.ManagerMemberId == _state.Account.MemberId;

    /// <summary>The display name of a known account, or <see langword="null"/>.</summary>
    public string? FindChannelAccountName(Guid channelAccountId)
        => _accounts.TryGetValue(channelAccountId, out (ChannelKind Kind, string DisplayName, ChannelAccountState State, Guid ManagerMemberId) account)
            ? account.DisplayName
            : null;

    // A conversation cannot send when its account is known and not Active; an unknown account counts as available
    // (the server stays the guard). Only the state is kept here, never the reason.
    internal bool IsSendUnavailable(Guid channelAccountId)
        => channelAccountId != Guid.Empty
        && _accounts.TryGetValue(channelAccountId, out (ChannelKind Kind, string DisplayName, ChannelAccountState State, Guid ManagerMemberId) account)
        && account.State != ChannelAccountState.Active;

    /// <summary>Reloads every account state; a failure keeps the previous states and never reaches the caller.</summary>
    internal async Task RefreshAsync(CancellationToken ct)
    {
        try
        {
            ListChannelAccountsOutcome outcome = await _socket.ListChannelAccountsAsync(ct).ConfigureAwait(false);
            if (!outcome.IsOk)
            {
                return;
            }

            _accounts.Clear();
            for (int i = 0; i < outcome.Accounts.Count; i++)
            {
                ChannelAccountSnapshot account = outcome.Accounts[i];
                _accounts[account.ChannelAccountId] = (account.Kind, account.DisplayName, account.State, account.ManagerMemberId);
            }

            _callerCanManage = outcome.CallerCanManage;
            _pollFeatures = outcome.PollFeatures;
            _friendAnswersEnabled = outcome.FriendAnswersEnabled;
            _listed = true;
            this.ChannelAccountNoticesChanged?.Invoke(this.BuildNotices());
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A failed account list never fails the room sync; the previous states stay.
        }
    }

    /// <summary>Applies a status push: updates the account, then every affected room, then raises the notices once.</summary>
    internal void OnPush(ChannelAccountSnapshot push)
    {
        _accounts[push.ChannelAccountId] = (push.Kind, push.DisplayName, push.State, push.ManagerMemberId);
        bool unavailable = push.State != ChannelAccountState.Active;
        foreach (KeyValuePair<Guid, ConversationRoomItem> pair in _rooms.Entries)
        {
            ConversationRoomItem room = pair.Value;
            if (room.ChannelAccountId != push.ChannelAccountId || room.IsExternalSendUnavailable == unavailable)
            {
                continue;
            }

            if (_rooms.Update(pair.Key, r => r with { IsExternalSendUnavailable = unavailable }) is not { } updated)
            {
                continue;
            }

            _ = _rooms.PersistAsync(updated);
            _rooms.RaiseRoomChanged(updated);
        }

        this.ChannelAccountNoticesChanged?.Invoke(this.BuildNotices());
    }

    private IReadOnlyList<ChannelAccountNoticeItem> BuildNotices()
    {
        if (!_callerCanManage)
        {
            return [];
        }

        return
        [
            .. _accounts
                .Where(static a => a.Value.State == ChannelAccountState.NeedsRelogin)
                .Select(static a => new ChannelAccountNoticeItem(a.Value.DisplayName))
                .OrderBy(static n => n.DisplayName, StringComparer.OrdinalIgnoreCase),
        ];
    }
}

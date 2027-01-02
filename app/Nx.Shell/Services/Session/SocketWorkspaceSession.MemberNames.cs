// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Shell.Services.Contacts;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Text;
using Nx.UI.Core.Workspace;

namespace Nx.Shell.Services.Session;

/// <summary>
/// Names of internal messages and direct rooms: the id is the fact, the name is looked up in the member directory.
/// </summary>
public sealed partial class SocketWorkspaceSession
{
    /// <inheritdoc />
    public event Action? MemberNamesChanged;

    /// <inheritdoc />
    public ChatMessageItem WithMemberName(ChatMessageItem message)
    {
        ArgumentNullException.ThrowIfNull(message);
        // Of the system lines only a clear for everybody names somebody.
        if (message.IsSystem && !message.IsHistoryCleared)
        {
            return message;
        }

        // A customer conversation keeps the names it came with, except of a colleague who was erased.
        if (_channelRoomStore.Contains(message.RoomId))
        {
            return !message.IsMine && _memberDirectory.Find(message.SenderId).IsErased
                ? message with { SenderName = _loc.ErasedMemberName }
                : message;
        }

        string? name = this.Account.DisplayName;
        bool erased = false;
        if (!message.IsMine)
        {
            (name, erased) = _memberDirectory.Find(message.SenderId);
            erased |= message.IsSenderErased;
        }

        if (erased)
        {
            name = _loc.ErasedMemberName;
        }

        return name is null || (name == message.SenderName && erased == message.IsSenderErased)
            ? message
            : message with
            {
                SenderName = name,
                IsSenderErased = erased,
                Body = message.IsHistoryCleared ? _loc.Format(nameof(LocalizationService.SystemEventHistoryCleared), name) : message.Body,
            };
    }

    /// <inheritdoc />
    public ConversationRoomItem WithMemberName(ConversationRoomItem room)
    {
        ArgumentNullException.ThrowIfNull(room);
        room = this.WithPeerName(room);
        Guid sender = room.LastMessageSenderId;

        // No sender or no prefix is a withdrawn preview: a name must not bring it back.
        if (room.Section != WorkspaceSection.InternalChat
            || sender == Guid.Empty
            || sender == this.Account.MemberId
            || room.LastMessageSenderPrefix.Length == 0)
        {
            return room;
        }

        if (room.IsLastMessageSenderErased)
        {
            _memberDirectory.Erase(sender);
        }

        (string? name, bool erased) = _memberDirectory.Find(sender);
        if (erased || room.IsLastMessageSenderErased)
        {
            name = _loc.ErasedMemberName;
        }

        if (name is null)
        {
            _memberDirectory.RequestName(sender);
            return room;
        }

        string prefix = RoomPreviewText.SenderPrefix(isMine: false, name, _loc);
        return prefix == room.LastMessageSenderPrefix ? room : room with { LastMessageSenderPrefix = prefix };
    }

    // Every title this session gave a direct room: a row that still carries an earlier one follows a rename.
    private readonly ConcurrentDictionary<(Guid RoomId, string Title), bool> _peerTitles = new();

    // A direct room has no name of its own: it is titled with the other person's.
    private ConversationRoomItem WithPeerName(ConversationRoomItem room)
    {
        Guid peer = room.PeerMemberId;
        if (room.Kind != ConversationKind.Direct || peer == Guid.Empty)
        {
            return room;
        }

        (string? name, bool erased) = _memberDirectory.Find(peer);
        if (erased)
        {
            string label = _loc.ErasedMemberName;
            return room.Title == label ? room : room with { Title = label };
        }

        // The stand-in ends with the start of the peer's id in every language. Any other title that was not put
        // here is a name the server gave, and it stays.
        if (room.Section != WorkspaceSection.InternalChat
            || (!room.Title.EndsWith(" " + peer.ToString("N")[..6], StringComparison.Ordinal)
                && !_peerTitles.ContainsKey((room.RoomId, room.Title))))
        {
            return room;
        }

        if (name is null)
        {
            this.WantPeer(peer);
            return room;
        }

        _ = _peerTitles.TryAdd((room.RoomId, name), true);
        return room.Title == name ? room : room with { Title = name };
    }

    // A room list read from disk is often the first to need a name: the remembered ones are read first, so that a
    // restart without a connection has them, and a name among them costs no request.
    private void WantPeer(Guid peer)
    {
        Task remembered = _memberDirectory.HydrateAsync();
        if (remembered.IsCompleted)
        {
            _memberDirectory.RequestName(peer);
        }
        else
        {
            _ = WantAfterAsync(_memberDirectory, remembered, peer);
        }

        static async Task WantAfterAsync(MemberDirectoryService directory, Task remembered, Guid peer)
        {
            await remembered.ConfigureAwait(false);
            directory.RequestName(peer);
        }
    }

    /// <inheritdoc />
    public ConversationMemberItem WithMemberName(ConversationMemberItem member)
    {
        ArgumentNullException.ThrowIfNull(member);

        // A blank name is what an erasure leaves in the store.
        bool erased = _memberDirectory.Find(member.MemberId).IsErased || string.IsNullOrWhiteSpace(member.DisplayName);
        return erased && member.DisplayName != _loc.ErasedMemberName
            ? member with { DisplayName = _loc.ErasedMemberName }
            : member;
    }

    // A profile comes back only from an Ok answer, and names its member; the directory ignores the member's own.
    private (OpStatus Status, MemberProfileModel? Profile) WithProfileNameLearnt((OpStatus Status, MemberProfileModel? Profile) read)
    {
        if (read.Profile is { } profile)
        {
            _memberDirectory.LearnProfile(profile.MemberId, profile.DisplayName);
        }

        return read;
    }

    // The name of a colleague that something other than a message names; null while it is not known.
    private string? ColleagueName(Guid memberId)
    {
        if (memberId == this.Account.MemberId)
        {
            return this.Account.DisplayName;
        }

        (string? name, bool erased) = _memberDirectory.Find(memberId);
        if (erased)
        {
            return _loc.ErasedMemberName;
        }

        if (name is null)
        {
            _memberDirectory.RequestName(memberId);
        }

        return name;
    }

    private void RaiseMemberNamesChanged() => this.MemberNamesChanged?.Invoke();

    // How long a result that is not renamed afterwards waits for a directory still in flight.
    private static readonly TimeSpan s_nameWait = TimeSpan.FromSeconds(2);

    /// <summary>Names messages that were just read from the server or the disk; unknown senders are asked for.</summary>
    /// <param name="messages">The messages.</param>
    /// <param name="waitBriefly">The caller does not follow later renames, so a running request is given a moment.</param>
    /// <param name="ct">Cancels the wait.</param>
    private async Task<IReadOnlyList<ChatMessageItem>> WithMemberNamesAsync(
        IReadOnlyList<ChatMessageItem> messages,
        bool waitBriefly,
        CancellationToken ct)
    {
        await _memberDirectory.HydrateAsync().WaitAsync(ct).ConfigureAwait(false);
        List<Guid> senders = [];
        foreach (ChatMessageItem message in messages)
        {
            if (message.IsMine || (message.IsSystem && !message.IsHistoryCleared) || _channelRoomStore.Contains(message.RoomId))
            {
                continue;
            }

            if (message.IsSenderErased)
            {
                _memberDirectory.Erase(message.SenderId);
            }
            else
            {
                senders.Add(message.SenderId);
            }
        }

        Task running = _memberDirectory.RequestNamesAsync(senders);
        if (waitBriefly && !running.IsCompleted)
        {
            _ = await Task.WhenAny(running, Task.Delay(s_nameWait, _time, ct)).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
        }

        return [.. messages.Select(this.WithMemberName)];
    }

    private async Task<IReadOnlyList<ChatMessageItem>> NamedAsync(
        Task<IReadOnlyList<ChatMessageItem>> load,
        CancellationToken ct,
        bool waitBriefly = false)
        => await this.WithMemberNamesAsync(await load.ConfigureAwait(false), waitBriefly, ct).ConfigureAwait(false);
}

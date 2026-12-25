// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;

namespace Nx.Shell.Services.Session;

/// <summary>Sender names of internal messages: the id is the fact, the name is looked up in the member directory.</summary>
public sealed partial class SocketWorkspaceSession : IMemberNameWorkspaceSession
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
                ? message with { SenderName = _loc.Get("ErasedMemberName") }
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
            name = _loc.Get("ErasedMemberName");
        }

        return name is null || (name == message.SenderName && erased == message.IsSenderErased)
            ? message
            : message with
            {
                SenderName = name,
                IsSenderErased = erased,
                Body = message.IsHistoryCleared ? _loc.Format("SystemEventHistoryCleared", name) : message.Body,
            };
    }

    /// <inheritdoc />
    public ConversationRoomItem WithMemberName(ConversationRoomItem room)
    {
        ArgumentNullException.ThrowIfNull(room);
        if (room.Kind == ConversationKind.Direct
            && room.PeerMemberId != Guid.Empty
            && _memberDirectory.Find(room.PeerMemberId).IsErased
            && room.Title != _loc.Get("ErasedMemberName"))
        {
            room = room with { Title = _loc.Get("ErasedMemberName") };
        }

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
            name = _loc.Get("ErasedMemberName");
        }

        if (name is null)
        {
            _memberDirectory.Want(sender);
            return room;
        }

        string prefix = RoomPreviewText.SenderPrefix(isMine: false, name, _loc);
        return prefix == room.LastMessageSenderPrefix ? room : room with { LastMessageSenderPrefix = prefix };
    }

    /// <inheritdoc />
    public ConversationMemberItem WithMemberName(ConversationMemberItem member)
    {
        ArgumentNullException.ThrowIfNull(member);

        // A blank name is what an erasure leaves in the store.
        bool erased = _memberDirectory.Find(member.MemberId).IsErased || string.IsNullOrWhiteSpace(member.DisplayName);
        return erased && member.DisplayName != _loc.Get("ErasedMemberName")
            ? member with { DisplayName = _loc.Get("ErasedMemberName") }
            : member;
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

        Task running = _memberDirectory.WantAll(senders);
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

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;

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
        if (message.IsSystem || _channelRoomStore.Contains(message.RoomId))
        {
            return message;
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
            : message with { SenderName = name, IsSenderErased = erased };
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
            if (message.IsMine || message.IsSystem || _channelRoomStore.Contains(message.RoomId))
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

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Chat.Messages;
using Nx.Socket.Chat.Polls;

namespace Nx.Socket.Chat.Abstractions;

/// <summary>Polls of internal rooms.</summary>
public interface IPollSocketClient
{
    /// <summary>Creates a poll; a retry with the same <paramref name="clientMessageId"/> answers with the first message.</summary>
    Task<(OpStatus Status, ChatMessageSnapshot? Message)> CreatePollAsync(
        Guid roomId,
        Guid clientMessageId,
        string question,
        string[] options,
        bool multiple,
        bool anonymous,
        long closesAtUnixMs,
        CancellationToken ct = default);

    /// <summary>Replaces the member's choice; a mask of zero withdraws it.</summary>
    Task<(OpStatus Status, ChatPollSnapshot? Poll)> VoteAsync(Guid roomId, Guid messageId, int optionMask, CancellationToken ct = default);

    /// <summary>Closes a poll.</summary>
    Task<OpStatus> CloseAsync(Guid roomId, Guid messageId, CancellationToken ct = default);

    /// <summary>The state of those polls with the member's choice; a message the member may not see is left out.</summary>
    Task<(OpStatus Status, IReadOnlyList<(Guid MessageId, ChatPollSnapshot Poll)> Polls)> GetPollsAsync(
        Guid roomId,
        Guid[] messageIds,
        CancellationToken ct = default);

    /// <summary>A page of the members who voted for one option.</summary>
    Task<(OpStatus Status, IReadOnlyList<ChatPollVoterSnapshot> Voters, bool HasMore)> ListVotersAsync(
        Guid roomId,
        Guid messageId,
        int optionIndex,
        Guid afterMemberId,
        int limit = 50,
        CancellationToken ct = default);

    /// <summary>Subscribes to poll changes.</summary>
    IDisposable SubscribePollChanges(Action<ChatPollPush> callback);
}

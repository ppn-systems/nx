// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Common;
using Nx.Shell.Services.Session;
using Nx.Socket.Chat.Abstractions;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Storage.Abstractions;

namespace Nx.Shell.Services.Timeline;

/// <summary>Sends an internal-chat reaction and keeps the cached message's chips in step until the timeline push confirms it.</summary>
internal sealed class ChatReactionSessionService
{
    private readonly IChatMessageSocketClient _socket;
    private readonly ILocalWorkspaceStore _store;
    private readonly int _messageWindow;

    public ChatReactionSessionService(IChatMessageSocketClient socket, ILocalWorkspaceStore store, int messageWindow)
    {
        ArgumentNullException.ThrowIfNull(socket);
        ArgumentNullException.ThrowIfNull(store);
        _socket = socket;
        _store = store;
        _messageWindow = messageWindow;
    }

    /// <summary>Picks <paramref name="emoji"/> (or clears it when it is already mine) and returns the updated chips.</summary>
    public async Task<(OpStatus Status, IReadOnlyList<ReactionSummaryItem> Reactions)> ToggleAsync(Guid roomId, Guid messageId, string emoji, CancellationToken ct)
    {
        IReadOnlyList<ChatMessageItem> cached = await _store.LoadMessagesAsync(roomId, _messageWindow, ct).ConfigureAwait(false);
        ChatMessageItem? message = null;
        for (int i = 0; i < cached.Count; i++)
        {
            if (cached[i].MessageId == messageId)
            {
                message = cached[i];
                break;
            }
        }

        if (message is null)
        {
            return (OpStatus.NotFound, []);
        }

        IReadOnlyList<ReactionSummaryItem> current = message.Reactions;
        if (!ReactionEmoji.TryNormalize(emoji, out string canonical))
        {
            return (OpStatus.Invalid, current);
        }

        ReactionSummaryItem? mine = null;
        foreach (ReactionSummaryItem item in current)
        {
            if (item.ReactedByMe)
            {
                mine = item;
                break;
            }
        }

        bool remove = mine is not null && string.Equals(mine.Emoji, canonical, StringComparison.Ordinal);
        OpStatus status = await SocketCallGuard
            .RefusableAsync(
                () => remove
                    ? _socket.RemoveReactionAsync(roomId, messageId, ct)
                    : _socket.SetReactionAsync(roomId, messageId, canonical, ct),
                static refused => refused)
            .ConfigureAwait(false);
        if (status != OpStatus.Ok)
        {
            return (status, current);
        }

        List<ReactionSummaryItem> updated = Apply(current, mine, remove ? null : canonical);
        try
        {
            await _store.UpsertMessagesAsync(roomId, [new StoredMessage(message with { Reactions = updated }, message.ModSeq)], ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The cache is best-effort; a failed write never fails the reaction.
        }

        return (OpStatus.Ok, updated);
    }

    private static List<ReactionSummaryItem> Apply(IReadOnlyList<ReactionSummaryItem> current, ReactionSummaryItem? mine, string? picked)
    {
        List<ReactionSummaryItem> updated = [];
        bool added = false;
        foreach (ReactionSummaryItem item in current)
        {
            if (mine is not null && ReferenceEquals(item, mine))
            {
                if (item.Count > 1)
                {
                    updated.Add(item with { Count = item.Count - 1, ReactedByMe = false });
                }

                continue;
            }

            if (picked is not null && string.Equals(item.Emoji, picked, StringComparison.Ordinal))
            {
                updated.Add(item with { Count = item.Count + 1, ReactedByMe = true });
                added = true;
                continue;
            }

            updated.Add(item);
        }

        if (picked is not null && !added)
        {
            updated.Add(new ReactionSummaryItem(picked, 1, true));
        }

        return updated;
    }
}

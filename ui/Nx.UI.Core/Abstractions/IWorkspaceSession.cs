// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Models;

namespace Nx.UI.Core.Abstractions;

/// <summary>
/// Isolated per-scope workspace session abstraction backed either by a live socket or an offline showcase.
/// </summary>
public interface IWorkspaceSession : IAsyncDisposable
{
    /// <summary>Signed-in account and server scope descriptor.</summary>
    ServerAccountDescriptor Account { get; }

    /// <summary>Raised when a new message or timeline change arrives from the server.</summary>
    event Action<ChatMessageItem>? MessageReceived;

    /// <summary>Raised when the room list or read state changes from another device.</summary>
    event Action<Guid, long, int>? RoomReadStateUpdated;

    /// <summary>Loads authoritative room summaries for this scope.</summary>
    Task<IReadOnlyList<ConversationRoomItem>> LoadRoomsAsync(CancellationToken ct = default);

    /// <summary>Loads messages for <paramref name="roomId"/>.</summary>
    Task<IReadOnlyList<ChatMessageItem>> LoadMessagesAsync(Guid roomId, CancellationToken ct = default);

    /// <summary>Loads room members / directory entries for mentions and details drawer.</summary>
    Task<IReadOnlyList<ConversationMemberItem>> LoadMembersAsync(Guid roomId, CancellationToken ct = default);

    /// <summary>Loads omnichannel quick replies triggered by <c>/</c>.</summary>
    Task<IReadOnlyList<QuickReplyTemplate>> LoadQuickRepliesAsync(CancellationToken ct = default);

    /// <summary>Sends a message, inline quote-reply, or omnichannel internal note.</summary>
    Task<ChatMessageItem> SendMessageAsync(
        Guid roomId,
        Guid clientMessageId,
        string body,
        QuoteReplyPreview? quoteReply,
        bool isInternalNote,
        IReadOnlyList<Guid> mentionIds,
        CancellationToken ct = default);

    /// <summary>Toggles an emoji reaction on a message.</summary>
    Task<IReadOnlyList<ReactionSummaryItem>> ToggleReactionAsync(
        Guid roomId,
        Guid messageId,
        string emoji,
        CancellationToken ct = default);

    /// <summary>Advances the read cursor for <paramref name="roomId"/>.</summary>
    Task MarkReadAsync(Guid roomId, long upToRoomSeq, CancellationToken ct = default);

    /// <summary>Notifies the room whether the local user is currently typing.</summary>
    Task SendTypingAsync(Guid roomId, bool isTyping, CancellationToken ct = default);

    /// <summary>Creates a new internal chat channel.</summary>
    Task<ConversationRoomItem> CreateChannelAsync(
        string name,
        string topic,
        bool isPrivate,
        CancellationToken ct = default);
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Accounts.C2S;
using Nx.Contracts.Omnichannel.Accounts.S2C;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Conversations.C2S;
using Nx.Contracts.Omnichannel.Conversations.S2C;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Contracts.Omnichannel.Messages.C2S;
using Nx.Contracts.Omnichannel.Messages.S2C;
using Nx.Socket.Omnichannel;

namespace Nx.Socket.Session;

public sealed partial class SocketSession
{
    /// <inheritdoc />
    public Task<SyncConversationsOutcome> SyncConversationsAsync(int limit, CancellationToken ct = default)
        => this.RequestPooledAsync<SyncConversations, SyncConversationsReply, SyncConversationsOutcome>(
            req => req.Limit = limit,
            static reply => new SyncConversationsOutcome(reply.Status, CopyConversations(reply.Conversations)),
            ct);

    /// <inheritdoc />
    public Task<SyncConversationOutcome> SyncConversationAsync(
        Guid conversationId,
        long afterSeq,
        int limit,
        CancellationToken ct = default)
        => this.RequestPooledAsync<SyncConversation, SyncConversationReply, SyncConversationOutcome>(
            req =>
            {
                req.ConversationId = conversationId;
                req.AfterSeq = afterSeq;
                req.Limit = limit;
            },
            static reply => new SyncConversationOutcome(
                reply.Status,
                reply.ConversationId,
                reply.HasMore,
                CopyChannelMessages(reply.Messages)),
            ct);

    /// <inheritdoc />
    public Task<SendChannelMessageOutcome> SendChannelMessageAsync(
        Guid conversationId,
        Guid clientMessageId,
        string body,
        Guid? attachmentObjectId,
        IReadOnlyList<ChannelMentionWire> mentions,
        CancellationToken ct = default)
        => this.RequestPooledAsync<SendChannelMessage, SendChannelMessageReply, SendChannelMessageOutcome>(
            req => PopulateSendChannelMessage(req, conversationId, clientMessageId, body, attachmentObjectId, mentions),
            static reply => new SendChannelMessageOutcome(reply.Status, reply.MessageId, reply.Seq, reply.CreatedAtUnixMs),
            ct);

    /// <inheritdoc />
    public Task<SendChannelMessageOutcome> AddInternalNoteAsync(
        Guid conversationId,
        Guid clientMessageId,
        string body,
        CancellationToken ct = default)
        => this.RequestPooledAsync<AddInternalNote, SendChannelMessageReply, SendChannelMessageOutcome>(
            req =>
            {
                req.ConversationId = conversationId;
                req.ClientMessageId = clientMessageId;
                req.Body = body ?? string.Empty;
            },
            static reply => new SendChannelMessageOutcome(reply.Status, reply.MessageId, reply.Seq, reply.CreatedAtUnixMs),
            ct);

    /// <inheritdoc />
    public Task<OpStatus> SetConversationAssigneesAsync(
        Guid conversationId,
        IReadOnlyList<Guid> assigneeMemberIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(assigneeMemberIds);
        Guid[] ids = new Guid[assigneeMemberIds.Count];
        for (int i = 0; i < ids.Length; i++)
        {
            ids[i] = assigneeMemberIds[i];
        }

        return this.SendMutationAsync<SetConversationAssignees>(
            req =>
            {
                req.ConversationId = conversationId;
                req.AssigneeMemberIds = ids;
            },
            ct);
    }

    /// <inheritdoc />
    public Task<OpStatus> MarkConversationReadAsync(
        Guid conversationId,
        long upToSeq,
        CancellationToken ct = default)
        => this.SendMutationAsync<MarkConversationRead>(
            req =>
            {
                req.ConversationId = conversationId;
                req.UpToSeq = upToSeq;
            },
            ct);

    /// <inheritdoc />
    public Task<OpStatus> ReactMessageAsync(Guid conversationId, Guid messageId, Reaction reaction, CancellationToken ct = default)
        => this.SendMutationAsync<ReactMessage>(req => PopulateReactMessage(req, conversationId, messageId, reaction), ct);

    /// <inheritdoc />
    public Task<OpStatus> RecallChannelMessageAsync(Guid conversationId, Guid messageId, CancellationToken ct = default)
        => this.SendMutationAsync<RecallChannelMessage>(req => PopulateRecallChannelMessage(req, conversationId, messageId), ct);

    /// <inheritdoc />
    public Task<OpStatus> SetConversationMarkerAsync(Guid conversationId, ConversationMarkerKind kind, bool enabled, long muteUntilUnixMs, CancellationToken ct = default)
        => this.SendMutationAsync<SetConversationMarker>(req => PopulateSetConversationMarker(req, conversationId, kind, enabled, muteUntilUnixMs), ct);

    internal static void PopulateSetConversationMarker(SetConversationMarker req, Guid conversationId, ConversationMarkerKind kind, bool enabled, long muteUntilUnixMs)
    {
        req.ConversationId = conversationId;
        req.Kind = kind;
        req.Enabled = enabled;
        req.MuteUntilUnixMs = muteUntilUnixMs;
    }

    internal static void PopulateSendChannelMessage(SendChannelMessage req, Guid conversationId, Guid clientMessageId, string? body, Guid? attachmentObjectId, IReadOnlyList<ChannelMentionWire> mentions)
    {
        ArgumentNullException.ThrowIfNull(mentions);
        req.ConversationId = conversationId;
        req.ClientMessageId = clientMessageId;
        req.Body = body ?? string.Empty;
        req.AttachmentObjectId = attachmentObjectId ?? Guid.Empty;
        req.Mentions = mentions.Count == 0 ? [] : [.. mentions];
    }

    internal static void PopulateReactMessage(ReactMessage req, Guid conversationId, Guid messageId, Reaction reaction)
    {
        req.ConversationId = conversationId;
        req.MessageId = messageId;
        req.Reaction = reaction;
    }

    internal static void PopulateRecallChannelMessage(RecallChannelMessage req, Guid conversationId, Guid messageId)
    {
        req.ConversationId = conversationId;
        req.MessageId = messageId;
    }

    /// <inheritdoc />
    public IDisposable SubscribeChannelMessages(Action<ChannelMessageSnapshot> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return this.Subscribe<ChannelMessageEvent>(pkt => callback(CopyChannelMessage(pkt.Message)));
    }

    /// <inheritdoc />
    public IDisposable SubscribeConversationChanges(Action<ConversationSnapshot> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return this.Subscribe<ConversationChangedEvent>(pkt => callback(CopyConversation(pkt.Conversation)));
    }

    /// <inheritdoc />
    public IDisposable SubscribeConversationMarkerChanges(Action<ConversationMarkerSnapshot> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return this.Subscribe<ConversationMarkerChangedEvent>(pkt => callback(CopyConversationMarker(pkt)));
    }

    internal static ConversationMarkerSnapshot CopyConversationMarker(ConversationMarkerChangedEvent pkt)
        => new(pkt.ConversationId, pkt.Pinned, pkt.MutedUntilUnixMs, pkt.ManualUnread);

    /// <inheritdoc />
    public Task<ListChannelAccountsOutcome> ListChannelAccountsAsync(CancellationToken ct = default)
        => this.RequestPooledAsync<ListChannelAccounts, ListChannelAccountsReply, ListChannelAccountsOutcome>(
            static _ => { },
            static reply => new ListChannelAccountsOutcome(reply.Status, CopyChannelAccounts(reply.Accounts), reply.CallerCanManage),
            ct);

    /// <inheritdoc />
    public IDisposable SubscribeChannelAccountStatusChanges(Action<ChannelAccountSnapshot> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return this.Subscribe<ChannelAccountStatusChangedEvent>(pkt => callback(CopyChannelAccount(pkt.Account)));
    }

    internal static ChannelAccountSnapshot[] CopyChannelAccounts(ChannelAccountWire[]? wire)
    {
        if (wire is null || wire.Length == 0)
        {
            return [];
        }

        ChannelAccountSnapshot[] result = new ChannelAccountSnapshot[wire.Length];
        for (int i = 0; i < wire.Length; i++)
        {
            result[i] = CopyChannelAccount(wire[i]);
        }

        return result;
    }

    internal static ChannelAccountSnapshot CopyChannelAccount(ChannelAccountWire w)
        => new(
            w.ChannelAccountId,
            w.Kind,
            w.DisplayName ?? string.Empty,
            w.State,
            w.StateReason ?? string.Empty,
            w.LastConnectedAtUnixMs,
            w.ManagerMemberId);

    private static ConversationSnapshot[] CopyConversations(ConversationWire[]? wire)
    {
        if (wire is null || wire.Length == 0)
        {
            return [];
        }

        ConversationSnapshot[] result = new ConversationSnapshot[wire.Length];
        for (int i = 0; i < wire.Length; i++)
        {
            result[i] = CopyConversation(wire[i]);
        }

        return result;
    }

    internal static ConversationSnapshot CopyConversation(ConversationWire w)
        => new(
            w.ConversationId,
            w.ChannelAccountId,
            w.Channel,
            w.ContactId,
            w.ContactDisplayName ?? string.Empty,
            w.ContactAvatarObjectId,
            w.LastSeq,
            w.LastReadSeq,
            w.UnreadCount,
            w.LastMessageAtUnixMs,
            w.LastMessagePreview ?? string.Empty,
            [.. w.AssigneeMemberIds ?? []],
            [.. w.TagIds ?? []],
            w.Kind,
            Math.Max(0, w.GroupMemberCount),
            w.Pinned,
            w.MutedUntilUnixMs,
            w.ManualUnread);

    private static ChannelMessageSnapshot[] CopyChannelMessages(ChannelMessageWire[]? wire)
    {
        if (wire is null || wire.Length == 0)
        {
            return [];
        }

        ChannelMessageSnapshot[] result = new ChannelMessageSnapshot[wire.Length];
        for (int i = 0; i < wire.Length; i++)
        {
            result[i] = CopyChannelMessage(wire[i]);
        }

        return result;
    }

    private static ChannelMessageSnapshot CopyChannelMessage(ChannelMessageWire w)
        => new(
            w.MessageId,
            w.ConversationId,
            w.Seq,
            w.Direction,
            w.SenderMemberId,
            w.ClientMessageId,
            w.Body ?? string.Empty,
            w.AttachmentObjectId,
            w.AttachmentFileName ?? string.Empty,
            w.AttachmentContentType ?? string.Empty,
            w.AttachmentSizeBytes,
            w.DeliveryState,
            w.CreatedAtUnixMs,
            w.QuotedMessageId,
            w.IsRecalled,
            w.CustomerReaction,
            w.AgentReaction,
            w.SenderProviderUserId ?? string.Empty,
            w.SenderDisplayName ?? string.Empty);
}

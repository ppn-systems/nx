// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.C2S;
using Nx.Contracts.Omnichannel.S2C;
using Nx.Socket.Omnichannel;

namespace Nx.Socket.Session;

public sealed partial class SocketSession
{
    /// <inheritdoc />
    public Task<SyncOmniConversationsOutcome> SyncOmniConversationsAsync(int limit, CancellationToken ct = default)
        => this.RequestPooledAsync<SyncOmniConversations, SyncOmniConversationsReply, SyncOmniConversationsOutcome>(
            req => req.Limit = limit,
            static reply => new SyncOmniConversationsOutcome(reply.Status, CopyOmniConversations(reply.Conversations)),
            ct);

    /// <inheritdoc />
    public Task<SyncOmniConversationOutcome> SyncOmniConversationAsync(
        Guid conversationId,
        long afterSeq,
        int limit,
        CancellationToken ct = default)
        => this.RequestPooledAsync<SyncOmniConversation, SyncOmniConversationReply, SyncOmniConversationOutcome>(
            req =>
            {
                req.ConversationId = conversationId;
                req.AfterSeq = afterSeq;
                req.Limit = limit;
            },
            static reply => new SyncOmniConversationOutcome(
                reply.Status,
                reply.ConversationId,
                reply.HeadSeq,
                reply.Limited,
                CopyOmniMessages(reply.Messages)),
            ct);

    /// <inheritdoc />
    public Task<SendOmniMessageOutcome> SendOmniReplyAsync(
        Guid conversationId,
        Guid clientMessageId,
        string body,
        CancellationToken ct = default)
        => this.RequestPooledAsync<SendOmniReply, SendOmniReplyReply, SendOmniMessageOutcome>(
            req =>
            {
                req.ConversationId = conversationId;
                req.ClientMessageId = clientMessageId;
                req.Body = body ?? string.Empty;
            },
            static reply => new SendOmniMessageOutcome(reply.Status, reply.MessageId, reply.Seq, reply.CreatedAtUnixMs),
            ct);

    /// <inheritdoc />
    public Task<SendOmniMessageOutcome> AddOmniInternalNoteAsync(
        Guid conversationId,
        Guid clientMessageId,
        string body,
        CancellationToken ct = default)
        => this.RequestPooledAsync<AddOmniInternalNote, AddOmniInternalNoteReply, SendOmniMessageOutcome>(
            req =>
            {
                req.ConversationId = conversationId;
                req.ClientMessageId = clientMessageId;
                req.Body = body ?? string.Empty;
            },
            static reply => new SendOmniMessageOutcome(reply.Status, reply.MessageId, reply.Seq, reply.CreatedAtUnixMs),
            ct);

    /// <inheritdoc />
    public Task<OpStatus> SetOmniConversationAssigneesAsync(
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

        return this.SendMutationAsync<SetOmniConversationAssignees>(
            req =>
            {
                req.ConversationId = conversationId;
                req.AssigneeMemberIds = ids;
            },
            ct);
    }

    /// <inheritdoc />
    public Task<OpStatus> SetOmniConversationStateAsync(
        Guid conversationId,
        OmniConversationState state,
        CancellationToken ct = default)
        => this.SendMutationAsync<SetOmniConversationState>(
            req =>
            {
                req.ConversationId = conversationId;
                req.State = state;
            },
            ct);

    /// <inheritdoc />
    public Task<OpStatus> MarkOmniConversationReadAsync(
        Guid conversationId,
        long upToSeq,
        CancellationToken ct = default)
        => this.SendMutationAsync<MarkOmniConversationRead>(
            req =>
            {
                req.ConversationId = conversationId;
                req.UpToSeq = upToSeq;
            },
            ct);

    /// <inheritdoc />
    public IDisposable SubscribeOmniMessages(Action<OmniMessageSnapshot> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return this.Subscribe<OmniMessageEvent>(pkt => callback(CopyOmniMessage(pkt.Message)));
    }

    /// <inheritdoc />
    public IDisposable SubscribeOmniConversationChanges(Action<OmniConversationSnapshot> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return this.Subscribe<OmniConversationChangedEvent>(pkt => callback(CopyOmniConversation(pkt.Conversation)));
    }

    private static OmniConversationSnapshot[] CopyOmniConversations(OmniConversationWire[]? wire)
    {
        if (wire is null || wire.Length == 0)
        {
            return [];
        }

        OmniConversationSnapshot[] result = new OmniConversationSnapshot[wire.Length];
        for (int i = 0; i < wire.Length; i++)
        {
            result[i] = CopyOmniConversation(wire[i]);
        }

        return result;
    }

    private static OmniConversationSnapshot CopyOmniConversation(OmniConversationWire w)
        => new(
            w.ConversationId,
            w.ChannelAccountId,
            w.Channel,
            w.ContactId,
            w.ContactDisplayName ?? string.Empty,
            w.ContactAvatarObjectId,
            w.State,
            w.LastSeq,
            w.LastReadSeq,
            w.UnreadCount,
            w.LastMessageAtUnixMs,
            w.LastMessagePreview ?? string.Empty,
            [.. w.AssigneeMemberIds ?? []],
            w.LastInboundAtUnixMs,
            [.. w.TagIds ?? []],
            w.HasPhone,
            w.WaitingSinceUnixMs,
            w.LastOutboundAtUnixMs);

    private static OmniMessageSnapshot[] CopyOmniMessages(OmniMessageWire[]? wire)
    {
        if (wire is null || wire.Length == 0)
        {
            return [];
        }

        OmniMessageSnapshot[] result = new OmniMessageSnapshot[wire.Length];
        for (int i = 0; i < wire.Length; i++)
        {
            result[i] = CopyOmniMessage(wire[i]);
        }

        return result;
    }

    private static OmniMessageSnapshot CopyOmniMessage(OmniMessageWire w)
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
            w.AgentReaction);
}

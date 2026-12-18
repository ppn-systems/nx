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
        => this.RequestPooledAsync<SyncConversations, SyncConversationsReply, SyncOmniConversationsOutcome>(
            req => req.Limit = limit,
            static reply => new SyncOmniConversationsOutcome(reply.Status, CopyOmniConversations(reply.Conversations)),
            ct);

    /// <inheritdoc />
    public Task<SyncOmniConversationOutcome> SyncOmniConversationAsync(
        Guid conversationId,
        long afterSeq,
        int limit,
        CancellationToken ct = default)
        => this.RequestPooledAsync<SyncConversation, SyncConversationReply, SyncOmniConversationOutcome>(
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
        => this.RequestPooledAsync<SendReply, PostMessageReply, SendOmniMessageOutcome>(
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
        => this.RequestPooledAsync<AddInternalNote, PostMessageReply, SendOmniMessageOutcome>(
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

        return this.SendMutationAsync<SetConversationAssignees>(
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
        ConversationState state,
        CancellationToken ct = default)
        => this.SendMutationAsync<SetConversationState>(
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
        => this.SendMutationAsync<MarkConversationRead>(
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
        return this.Subscribe<ChannelMessageEvent>(pkt => callback(CopyOmniMessage(pkt.Message)));
    }

    /// <inheritdoc />
    public IDisposable SubscribeOmniConversationChanges(Action<OmniConversationSnapshot> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return this.Subscribe<ConversationChangedEvent>(pkt => callback(CopyOmniConversation(pkt.Conversation)));
    }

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
            w.LastConnectedAtUnixMs);

    private static OmniConversationSnapshot[] CopyOmniConversations(ConversationWire[]? wire)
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

    private static OmniConversationSnapshot CopyOmniConversation(ConversationWire w)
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

    private static OmniMessageSnapshot[] CopyOmniMessages(ChannelMessageWire[]? wire)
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

    private static OmniMessageSnapshot CopyOmniMessage(ChannelMessageWire w)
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

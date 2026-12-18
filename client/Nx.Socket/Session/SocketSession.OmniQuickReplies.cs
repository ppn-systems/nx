// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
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
    public Task<ListOmniQuickRepliesOutcome> ListOmniQuickRepliesAsync(CancellationToken ct = default)
        => this.RequestPooledAsync<ListQuickReplies, ListQuickRepliesReply, ListOmniQuickRepliesOutcome>(
            static _ => { },
            static reply => new ListOmniQuickRepliesOutcome(reply.Status, CopyOmniQuickReplies(reply.QuickReplies)),
            ct);

    /// <inheritdoc />
    public Task<UpsertOmniQuickReplyOutcome> UpsertOmniQuickReplyAsync(OmniQuickReplySnapshot draft, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        return this.RequestPooledAsync<UpsertQuickReply, UpsertQuickReplyReply, UpsertOmniQuickReplyOutcome>(
            req => PopulateUpsertQuickReply(req, draft),
            static reply => new UpsertOmniQuickReplyOutcome(reply.Status, reply.QuickReplyId),
            ct);
    }

    /// <inheritdoc />
    public Task<OpStatus> DeleteOmniQuickReplyAsync(Guid quickReplyId, CancellationToken ct = default)
        => this.SendMutationAsync<DeleteQuickReply>(req => PopulateDeleteQuickReply(req, quickReplyId), ct);

    /// <inheritdoc />
    public IDisposable SubscribeOmniQuickRepliesChanged(Action<QuickReplyScope> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return this.Subscribe<QuickRepliesChangedEvent>(pkt => callback(pkt.Scope));
    }

    internal static void PopulateUpsertQuickReply(UpsertQuickReply req, OmniQuickReplySnapshot draft)
    {
        req.QuickReply = new QuickReplyWire
        {
            QuickReplyId = draft.Id,
            Scope = draft.Scope,
            OwnerMemberId = draft.OwnerMemberId,
            TopicId = draft.TopicId,
            Shortcut = draft.Shortcut ?? string.Empty,
            Title = draft.Title ?? string.Empty,
            Body = draft.Body ?? string.Empty,
            AttachmentObjectIds = draft.AttachmentObjectIds is null ? [] : [.. draft.AttachmentObjectIds],
            SendImmediately = draft.SendImmediately,
            SortOrder = draft.SortOrder,
            UpdatedAtUnixMs = draft.UpdatedAtUnixMs,
        };
    }

    internal static void PopulateDeleteQuickReply(DeleteQuickReply req, Guid quickReplyId)
        => req.QuickReplyId = quickReplyId;

    internal static OmniQuickReplySnapshot[] CopyOmniQuickReplies(QuickReplyWire[]? wire)
    {
        if (wire is null || wire.Length == 0)
        {
            return [];
        }

        OmniQuickReplySnapshot[] result = new OmniQuickReplySnapshot[wire.Length];
        for (int i = 0; i < wire.Length; i++)
        {
            result[i] = CopyOmniQuickReply(wire[i]);
        }

        return result;
    }

    internal static OmniQuickReplySnapshot CopyOmniQuickReply(QuickReplyWire w)
        => new(
            w.QuickReplyId,
            w.Scope,
            w.OwnerMemberId,
            w.TopicId,
            w.Shortcut ?? string.Empty,
            w.Title ?? string.Empty,
            w.Body ?? string.Empty,
            w.SendImmediately,
            w.SortOrder,
            w.UpdatedAtUnixMs,
            [.. w.AttachmentObjectIds ?? []]);
}

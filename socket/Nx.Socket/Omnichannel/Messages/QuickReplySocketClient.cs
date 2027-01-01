// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.QuickReplies;
using Nx.Contracts.Omnichannel.QuickReplies.C2S;
using Nx.Contracts.Omnichannel.QuickReplies.S2C;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Omnichannel.Abstractions;

namespace Nx.Socket.Omnichannel.Messages;

/// <summary>Quick replies.</summary>
internal sealed class QuickReplySocketClient : IQuickReplySocketClient
{
    private readonly ISocketRequestChannel _channel;

    public QuickReplySocketClient(ISocketRequestChannel channel) => _channel = channel;

    /// <inheritdoc />
    public Task<ListQuickRepliesOutcome> ListQuickRepliesAsync(CancellationToken ct = default)
        => _channel.RequestPooledAsync<ListQuickReplies, ListQuickRepliesReply, ListQuickRepliesOutcome>(
            static _ => { },
            static reply => new ListQuickRepliesOutcome(reply.Status, CopyQuickReplies(reply.QuickReplies)),
            ct);

    /// <inheritdoc />
    public Task<UpsertQuickReplyTemplateOutcome> UpsertQuickReplyTemplateAsync(QuickReplySnapshot draft, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        return _channel.RequestPooledAsync<UpsertQuickReplyTemplate, UpsertQuickReplyTemplateReply, UpsertQuickReplyTemplateOutcome>(
            req => PopulateUpsertQuickReplyTemplate(req, draft),
            static reply => new UpsertQuickReplyTemplateOutcome(reply.Status, reply.QuickReplyId),
            ct);
    }

    /// <inheritdoc />
    public Task<OpStatus> DeleteQuickReplyTemplateAsync(Guid quickReplyId, CancellationToken ct = default)
        => _channel.SendMutationAsync<DeleteQuickReplyTemplate>(req => PopulateDeleteQuickReplyTemplate(req, quickReplyId), ct);

    /// <inheritdoc />
    public IDisposable SubscribeQuickRepliesChanged(Action<QuickReplyScope> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return _channel.Subscribe<QuickRepliesChangedEvent>(pkt => callback(pkt.Scope));
    }

    internal static void PopulateUpsertQuickReplyTemplate(UpsertQuickReplyTemplate req, QuickReplySnapshot draft)
    {
        req.QuickReply = new QuickReplyWire
        {
            QuickReplyId = draft.Id,
            Scope = draft.Scope,
            OwnerMemberId = draft.OwnerMemberId,
            Shortcut = draft.Shortcut ?? string.Empty,
            Title = draft.Title ?? string.Empty,
            Body = draft.Body ?? string.Empty,
            AttachmentObjectIds = draft.AttachmentObjectIds is null ? [] : [.. draft.AttachmentObjectIds],
            SendImmediately = draft.SendImmediately,
            SortOrder = draft.SortOrder,
            UpdatedAtUnixMs = draft.UpdatedAtUnixMs,
        };
    }

    internal static void PopulateDeleteQuickReplyTemplate(DeleteQuickReplyTemplate req, Guid quickReplyId)
        => req.QuickReplyId = quickReplyId;

    internal static QuickReplySnapshot[] CopyQuickReplies(QuickReplyWire[]? wire)
    {
        if (wire is null || wire.Length == 0)
        {
            return [];
        }

        QuickReplySnapshot[] result = new QuickReplySnapshot[wire.Length];
        for (int i = 0; i < wire.Length; i++)
        {
            result[i] = CopyQuickReply(wire[i]);
        }

        return result;
    }

    internal static QuickReplySnapshot CopyQuickReply(QuickReplyWire w)
        => new(
            w.QuickReplyId,
            w.Scope,
            w.OwnerMemberId,
            w.Shortcut ?? string.Empty,
            w.Title ?? string.Empty,
            w.Body ?? string.Empty,
            w.SendImmediately,
            w.SortOrder,
            w.UpdatedAtUnixMs,
            [.. w.AttachmentObjectIds ?? []]);
}

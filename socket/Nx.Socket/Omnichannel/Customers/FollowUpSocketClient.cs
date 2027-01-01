// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.FollowUps;
using Nx.Contracts.Omnichannel.FollowUps.C2S;
using Nx.Contracts.Omnichannel.FollowUps.S2C;
using Nx.Socket.Connection;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Omnichannel.Abstractions;

namespace Nx.Socket.Omnichannel.Customers;

/// <summary>Follow-ups.</summary>
internal sealed class FollowUpSocketClient : IFollowUpSocketClient
{
    private readonly ISocketRequestChannel _channel;

    public FollowUpSocketClient(ISocketRequestChannel channel) => _channel = channel;

    /// <inheritdoc />
    public Task<GetFollowUpsOutcome> GetFollowUpsAsync(Guid contactId, CancellationToken ct = default)
        => _channel.RequestPooledAsync<GetFollowUps, GetFollowUpsReply, GetFollowUpsOutcome>(
            req => PopulateGet(req, contactId),
            static reply => CopyOutcome(reply),
            ct,
            RequestRetryMode.Idempotent);

    /// <inheritdoc />
    public Task<FollowUpOutcome> SetFollowUpAsync(Guid conversationId, FollowUpDraft draft, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        return _channel.RequestPooledAsync<SetFollowUp, SetFollowUpReply, FollowUpOutcome>(
            req => PopulateSet(req, conversationId, draft),
            static reply => new FollowUpOutcome(reply.Status, Copy(reply.FollowUp)),
            ct);
    }

    /// <inheritdoc />
    public Task<FollowUpOutcome> SetContactFollowUpAsync(Guid contactId, FollowUpDraft draft, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        return _channel.RequestPooledAsync<SetContactFollowUp, SetFollowUpReply, FollowUpOutcome>(
            req => PopulateSetForContact(req, contactId, draft),
            static reply => new FollowUpOutcome(reply.Status, Copy(reply.FollowUp)),
            ct);
    }

    /// <inheritdoc />
    public Task<FollowUpOutcome> FinishFollowUpAsync(Guid followUpId, int version, FollowUpDraft? nextFollowUp, CancellationToken ct = default)
        => _channel.RequestPooledAsync<FinishFollowUp, FinishFollowUpReply, FollowUpOutcome>(
            req => PopulateFinish(req, followUpId, version, nextFollowUp),
            static reply => new FollowUpOutcome(reply.Status, Copy(reply.Open)),
            ct);

    /// <inheritdoc />
    public Task<OpStatus> CancelFollowUpAsync(Guid followUpId, int version, CancellationToken ct = default)
        => _channel.SendMutationAsync<CancelFollowUp>(req => PopulateCancel(req, followUpId, version), ct);

    /// <inheritdoc />
    public IDisposable SubscribeFollowUpChanged(Action<FollowUpChange> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return _channel.Subscribe<FollowUpChangedEvent>(pkt => callback(CopyChange(pkt)));
    }

    /// <inheritdoc />
    public IDisposable SubscribeFollowUpDue(Action<FollowUpSnapshot> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return _channel.Subscribe<FollowUpDueEvent>(pkt =>
        {
            if (Copy(pkt.FollowUp) is { } due)
            {
                callback(due);
            }
        });
    }

    internal static void PopulateGet(GetFollowUps req, Guid contactId) => req.ContactId = contactId;

    internal static void PopulateSet(SetFollowUp req, Guid conversationId, FollowUpDraft draft)
    {
        req.ConversationId = conversationId;
        req.Kind = draft.Kind;
        req.Note = draft.Note ?? string.Empty;
        req.DueAtUnixMs = draft.DueAtUnixMs;
        req.MemberId = draft.MemberId;
    }

    internal static void PopulateSetForContact(SetContactFollowUp req, Guid contactId, FollowUpDraft draft)
    {
        req.ContactId = contactId;
        req.Kind = draft.Kind;
        req.Note = draft.Note ?? string.Empty;
        req.DueAtUnixMs = draft.DueAtUnixMs;
        req.MemberId = draft.MemberId;
    }

    internal static void PopulateFinish(FinishFollowUp req, Guid followUpId, int version, FollowUpDraft? next)
    {
        req.FollowUpId = followUpId;
        req.Version = version;
        req.NextKind = next?.Kind ?? default;
        req.NextNote = next?.Note ?? string.Empty;
        req.NextDueAtUnixMs = next?.DueAtUnixMs ?? 0;
        req.NextMemberId = next?.MemberId ?? Guid.Empty;
    }

    internal static void PopulateCancel(CancelFollowUp req, Guid followUpId, int version)
    {
        req.FollowUpId = followUpId;
        req.Version = version;
    }

    internal static GetFollowUpsOutcome CopyOutcome(GetFollowUpsReply reply)
    {
        FollowUpWire[] wires = reply.Finished ?? [];
        FollowUpSnapshot[] finished = new FollowUpSnapshot[wires.Length];
        int count = 0;
        for (int i = 0; i < wires.Length; i++)
        {
            if (Copy(wires[i]) is { } row)
            {
                finished[count++] = row;
            }
        }

        return new GetFollowUpsOutcome(reply.Status, Copy(reply.Open), finished[..count]);
    }

    internal static FollowUpChange CopyChange(FollowUpChangedEvent pkt) => new(pkt.ContactId, Copy(pkt.Open));

    // An empty id is the wire's "none".
    internal static FollowUpSnapshot? Copy(FollowUpWire? w)
        => w is null || w.FollowUpId == Guid.Empty
            ? null
            : new FollowUpSnapshot(
                w.FollowUpId,
                w.ContactId,
                w.ConversationId,
                w.Kind,
                w.Note ?? string.Empty,
                w.DueAtUnixMs,
                w.MemberId,
                w.CreatedByMemberId,
                w.CreatedAtUnixMs,
                w.Version,
                w.DoneAtUnixMs,
                w.DoneByMemberId);
}

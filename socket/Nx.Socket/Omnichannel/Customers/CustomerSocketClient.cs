// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Contracts.Omnichannel.Customers.C2S;
using Nx.Contracts.Omnichannel.Customers.S2C;
using Nx.Socket.Connection;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Omnichannel.Abstractions;

namespace Nx.Socket.Omnichannel.Customers;

/// <summary>The customers in care.</summary>
internal sealed class CustomerSocketClient : ICustomerSocketClient
{
    private readonly ISocketRequestChannel _channel;

    public CustomerSocketClient(ISocketRequestChannel channel) => _channel = channel;

    /// <inheritdoc />
    public Task<CustomerListOutcome> ListCustomersAsync(CustomerListQuery query, CustomerPageKey? after, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        return _channel.RequestPooledAsync<ListCustomers, ListCustomersReply, CustomerListOutcome>(
            req => PopulateList(req, query, after),
            static reply => CopyList(reply),
            ct,
            RequestRetryMode.Idempotent);
    }

    /// <inheritdoc />
    public Task<CustomerTotalsOutcome> GetCustomerTotalsAsync(bool mine, long endOfDayAtUnixMs, Guid pipelineId = default, CancellationToken ct = default)
        => _channel.RequestPooledAsync<GetCustomerTotals, GetCustomerTotalsReply, CustomerTotalsOutcome>(
            req => PopulateTotals(req, mine, endOfDayAtUnixMs, pipelineId),
            static reply => CopyTotals(reply),
            ct,
            RequestRetryMode.Idempotent);

    /// <inheritdoc />
    public Task<ClosedDealListOutcome> ListClosedDealsAsync(ClosedDealQuery query, ClosedDealPageKey? after, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        return _channel.RequestPooledAsync<ListClosedDeals, ListClosedDealsReply, ClosedDealListOutcome>(
            req => PopulateClosed(req, query, after),
            static reply => CopyClosed(reply),
            ct,
            RequestRetryMode.Idempotent);
    }

    internal static void PopulateClosed(ListClosedDeals req, ClosedDealQuery query, ClosedDealPageKey? after)
    {
        req.Outcome = query.Outcome;
        req.PipelineId = query.PipelineId;
        req.Mine = query.Mine;
        req.AfterDealId = after?.DealId ?? Guid.Empty;
        req.AfterClosedAtUnixMs = after?.ClosedAtUnixMs ?? 0;
        req.Limit = query.Limit;
    }

    internal static ClosedDealListOutcome CopyClosed(ListClosedDealsReply reply)
    {
        CustomerWire[] wires = reply.Customers ?? [];
        CustomerSnapshot[] rows = new CustomerSnapshot[wires.Length];
        for (int i = 0; i < wires.Length; i++)
        {
            rows[i] = Copy(wires[i]);
        }

        ClosedDealPageKey? next = reply.HasMore && rows.Length > 0 && rows[^1].Deal is { } last
            ? new ClosedDealPageKey(last.DealId, last.ClosedAtUnixMs)
            : null;
        return new ClosedDealListOutcome(reply.Status, rows, next);
    }

    // The request is pooled: every field is written, so nothing of an earlier one stays.
    internal static void PopulateList(ListCustomers req, CustomerListQuery query, CustomerPageKey? after)
    {
        req.Filter = query.Filter;
        req.StageId = query.StageId;
        req.Mine = query.Mine;
        req.EndOfDayAtUnixMs = query.EndOfDayAtUnixMs;
        req.AfterContactId = after?.ContactId ?? Guid.Empty;
        req.AfterHasFollowUp = after?.HasFollowUp ?? false;
        req.AfterAtUnixMs = after?.AtUnixMs ?? 0;
        req.Limit = query.Limit;
        req.PipelineId = query.PipelineId;
    }

    internal static void PopulateTotals(GetCustomerTotals req, bool mine, long endOfDayAtUnixMs, Guid pipelineId)
    {
        req.PipelineId = pipelineId;
        req.Mine = mine;
        req.EndOfDayAtUnixMs = endOfDayAtUnixMs;
    }

    internal static CustomerListOutcome CopyList(ListCustomersReply reply)
    {
        CustomerWire[] wires = reply.Customers ?? [];
        CustomerSnapshot[] rows = new CustomerSnapshot[wires.Length];
        for (int i = 0; i < wires.Length; i++)
        {
            rows[i] = Copy(wires[i]);
        }

        return new CustomerListOutcome(reply.Status, rows, reply.HasMore && rows.Length > 0 ? KeyOf(rows[^1]) : null);
    }

    internal static CustomerTotalsOutcome CopyTotals(GetCustomerTotalsReply reply)
    {
        CustomerStageTotalWire[] wires = reply.Stages ?? [];
        CustomerStageTotalSnapshot[] stages = new CustomerStageTotalSnapshot[wires.Length];
        for (int i = 0; i < wires.Length; i++)
        {
            stages[i] = new CustomerStageTotalSnapshot(wires[i].StageId, wires[i].OpenDeals, wires[i].Amount);
        }

        return new CustomerTotalsOutcome(reply.Status, reply.All, reply.Overdue, reply.Today, reply.WithoutFollowUp, stages, reply.WithoutDeal, reply.Won, reply.Lost);
    }

    private static CustomerSnapshot Copy(CustomerWire w)
        => new(
            w.ContactId,
            w.DisplayName ?? string.Empty,
            w.ConversationId,
            w.ChannelKind,
            [.. w.AssigneeMemberIds ?? []],
            w.LastMessageAtUnixMs,
            w.Deal is { } deal && deal.DealId != Guid.Empty ? DealSocketClient.CopyDeal(deal) : null,
            FollowUpSocketClient.Copy(w.FollowUp));

    // The server orders by the follow-up's due time, or without one by the deal's last change.
    private static CustomerPageKey KeyOf(CustomerSnapshot row)
        => row.FollowUp is { } followUp
            ? new CustomerPageKey(row.ContactId, HasFollowUp: true, followUp.DueAtUnixMs)
            : new CustomerPageKey(row.ContactId, HasFollowUp: false, row.Deal?.ChangedAtUnixMs ?? 0);
}

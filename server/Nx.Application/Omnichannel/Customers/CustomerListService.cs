// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Application.Access;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Customers;

namespace Nx.Application.Omnichannel.Customers;

/// <summary>
/// The list of customers in care. Both reads need <c>omnichannel.conversation.read</c>; who sees which contact is decided
/// by the store's statements. Names are never logged.
/// </summary>
public sealed class CustomerListService : ICustomerListService
{
    private readonly ICustomerListStore _customers;
    private readonly IMemberDirectoryReader _members;
    private readonly TimeProvider _time;

    /// <summary>Initializes a new <see cref="CustomerListService"/>.</summary>
    public CustomerListService(ICustomerListStore customers, IMemberDirectoryReader members, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(customers);
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(time);

        _customers = customers;
        _members = members;
        _time = time;
    }

    /// <inheritdoc />
    public async Task<CustomerListResult> ListAsync(RequestContext context, CustomerListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        OpStatus gate = await CallerAccess.RequireActivePermissionAsync(_members, context, Permissions.OmnichannelConversationRead, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new CustomerListResult(gate, null);
        }

        CustomerCursor? after = null;
        if (!Enum.IsDefined(request.Filter)
            || !this.TryReadScope(context, request.Mine, request.EndOfDayAtUnixMs, out CustomerScope? scope)
            || (request.AfterContactId != Guid.Empty && !TryReadCursor(request, out after)))
        {
            return new CustomerListResult(OpStatus.Invalid, null);
        }

        CustomerPage page = await _customers
            .ListAsync(context.OrganizationId, scope, request.Filter, request.StageId, request.PipelineId, after, CustomerListRules.ClampLimit(request.Limit), ct)
            .ConfigureAwait(false);
        return new CustomerListResult(OpStatus.Ok, page);
    }

    /// <inheritdoc />
    public async Task<CustomerTotalsResult> CountAsync(RequestContext context, bool mine, long endOfDayAtUnixMs, Guid pipelineId, CancellationToken ct = default)
    {
        OpStatus gate = await CallerAccess.RequireActivePermissionAsync(_members, context, Permissions.OmnichannelConversationRead, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new CustomerTotalsResult(gate, null);
        }

        if (!this.TryReadScope(context, mine, endOfDayAtUnixMs, out CustomerScope? scope))
        {
            return new CustomerTotalsResult(OpStatus.Invalid, null);
        }

        CustomerTotals totals = await _customers.CountAsync(context.OrganizationId, scope, pipelineId, ct).ConfigureAwait(false);
        return new CustomerTotalsResult(OpStatus.Ok, totals);
    }

    /// <inheritdoc />
    public async Task<CustomerListResult> ListClosedAsync(RequestContext context, ClosedDealListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        OpStatus gate = await CallerAccess.RequireActivePermissionAsync(_members, context, Permissions.OmnichannelConversationRead, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new CustomerListResult(gate, null);
        }

        ClosedDealCursor? after = null;
        if (request.AfterDealId != Guid.Empty)
        {
            if (request.AfterClosedAtUnixMs < DateTimeOffset.MinValue.ToUnixTimeMilliseconds()
                || request.AfterClosedAtUnixMs > DateTimeOffset.MaxValue.ToUnixTimeMilliseconds())
            {
                return new CustomerListResult(OpStatus.Invalid, null);
            }

            after = new ClosedDealCursor(DateTimeOffset.FromUnixTimeMilliseconds(request.AfterClosedAtUnixMs), request.AfterDealId);
        }

        if (request.Outcome is not (DealOutcome.Won or DealOutcome.Lost))
        {
            return new CustomerListResult(OpStatus.Invalid, null);
        }

        DateTimeOffset now = _time.GetUtcNow();
        CustomerScope scope = new(
            context.MemberId.Value,
            context.Permissions.HasPermission(Permissions.OmnichannelConversationAssign),
            request.Mine,
            now,
            now);
        CustomerPage page = await _customers
            .ListClosedAsync(
                context.OrganizationId,
                scope,
                request.Outcome,
                request.PipelineId,
                now - CustomerListRules.ClosedWindow,
                after,
                CustomerListRules.ClampLimit(request.Limit),
                ct)
            .ConfigureAwait(false);
        return new CustomerListResult(OpStatus.Ok, page);
    }

    private static bool TryReadCursor(CustomerListRequest request, out CustomerCursor? cursor)
    {
        cursor = null;
        if (request.AfterAtUnixMs < DateTimeOffset.MinValue.ToUnixTimeMilliseconds()
            || request.AfterAtUnixMs > DateTimeOffset.MaxValue.ToUnixTimeMilliseconds())
        {
            return false;
        }

        cursor = new CustomerCursor(request.AfterHasFollowUp, DateTimeOffset.FromUnixTimeMilliseconds(request.AfterAtUnixMs), request.AfterContactId);
        return true;
    }

    private bool TryReadScope(
        RequestContext context,
        bool mine,
        long endOfDayAtUnixMs,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out CustomerScope? scope)
    {
        DateTimeOffset now = _time.GetUtcNow();
        scope = CustomerListRules.TryReadEndOfDay(endOfDayAtUnixMs, now, out DateTimeOffset endOfDay)
            ? new CustomerScope(
                context.MemberId.Value,
                context.Permissions.HasPermission(Permissions.OmnichannelConversationAssign),
                mine,
                now,
                endOfDay)
            : null;
        return scope is not null;
    }
}

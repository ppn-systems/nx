// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel.Deals;
using Nx.Abstractions.Persistence.Omnichannel.Inbox;
using Nx.Application.Access;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Contacts;
using Nx.Domain.Omnichannel.Deals;

namespace Nx.Application.Omnichannel.Deals;

/// <summary>
/// The work with a deal. Reading needs <c>omnichannel.conversation.read</c>, writing <c>omnichannel.conversation.handle</c>.
/// A deal is only reached by a caller who sees its contact. Logs carry ids only: never a need, an amount or a name.
/// </summary>
public sealed class DealService : IDealService
{
    private readonly IDealStore _deals;
    private readonly IInboxStore _inbox;
    private readonly IMemberDirectoryReader _members;
    private readonly IDealRealtimeNotifier _realtime;
    private readonly TimeProvider _time;
    private readonly ILogger<DealService> _logger;

    /// <summary>Initializes a new <see cref="DealService"/>.</summary>
    public DealService(
        IDealStore deals,
        IInboxStore inbox,
        IMemberDirectoryReader members,
        IDealRealtimeNotifier realtime,
        TimeProvider time,
        ILogger<DealService> logger)
    {
        ArgumentNullException.ThrowIfNull(deals);
        ArgumentNullException.ThrowIfNull(inbox);
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(realtime);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);

        _deals = deals;
        _inbox = inbox;
        _members = members;
        _realtime = realtime;
        _time = time;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<DealListResult> GetContactDealsAsync(RequestContext context, Guid contactId, CancellationToken ct = default)
    {
        OpStatus gate = await CallerAccess.RequireActivePermissionAsync(_members, context, Permissions.OmnichannelConversationRead, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new DealListResult(gate, []);
        }

        if (contactId == Guid.Empty)
        {
            return new DealListResult(OpStatus.Invalid, []);
        }

        if (await this.SeenContactAsync(context, contactId, ct).ConfigureAwait(false) is not { } profile)
        {
            return new DealListResult(OpStatus.NotFound, []);
        }

        // The survivor: a merged contact's deals moved to it.
        IReadOnlyList<DealRecord> deals = await _deals.ListForContactAsync(context.OrganizationId, profile.Id, ct).ConfigureAwait(false);
        return new DealListResult(OpStatus.Ok, deals);
    }

    /// <inheritdoc />
    public async Task<DealMutationResult> OpenAsync(
        RequestContext context,
        Guid contactId,
        Guid conversationId,
        Guid pipelineId,
        CancellationToken ct = default)
    {
        OpStatus gate = await CallerAccess.RequireActivePermissionAsync(_members, context, Permissions.OmnichannelConversationHandle, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new DealMutationResult(gate, null);
        }

        if (contactId == Guid.Empty)
        {
            return new DealMutationResult(OpStatus.Invalid, null);
        }

        if (await this.SeenContactAsync(context, contactId, ct).ConfigureAwait(false) is null)
        {
            return new DealMutationResult(OpStatus.NotFound, null);
        }

        DealWriteResult result = await _deals
            .OpenAsync(context.OrganizationId, contactId, conversationId, pipelineId, DealActors.From(context), _time.GetUtcNow(), ct)
            .ConfigureAwait(false);
        return await this.CompleteAsync(context.OrganizationId, result, conversationsChanged: true).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<DealMutationResult> UpdateAsync(
        RequestContext context,
        Guid dealId,
        long version,
        string need,
        long? amount,
        CancellationToken ct = default)
    {
        string trimmed = (need ?? string.Empty).Trim();
        return this.WriteAsync(
            context,
            dealId,
            trimmed.Length <= DealRules.NeedMaxLength && DealRules.IsValidAmount(amount),
            conversationsChanged: false,
            (organizationId, now) => _deals.UpdateAsync(organizationId, dealId, version, trimmed, amount, now, ct),
            ct);
    }

    /// <inheritdoc />
    public Task<DealMutationResult> MoveAsync(RequestContext context, Guid dealId, long version, Guid stageId, CancellationToken ct = default)
        => this.WriteAsync(
            context,
            dealId,
            stageId != Guid.Empty,
            conversationsChanged: true,
            (organizationId, now) => _deals.MoveAsync(organizationId, dealId, version, stageId, DealActors.From(context), now, ct),
            ct);

    /// <inheritdoc />
    public Task<DealMutationResult> CloseAsync(
        RequestContext context,
        Guid dealId,
        long version,
        DealOutcome outcome,
        long? amount,
        DealLostReason lostReason,
        CancellationToken ct = default)
    {
        bool valid = outcome switch
        {
            DealOutcome.Won => amount is not null && DealRules.IsValidAmount(amount) && lostReason == DealLostReason.None,
            DealOutcome.Lost => DealRules.IsValidAmount(amount) && DealRules.IsClientLostReason(lostReason),
            DealOutcome.Open => false,
            _ => false,
        };
        return this.WriteAsync(
            context,
            dealId,
            valid,
            conversationsChanged: true,
            (organizationId, now) => _deals.CloseAsync(organizationId, dealId, version, outcome, amount, lostReason, context.MemberId, now, ct),
            ct);
    }

    /// <inheritdoc />
    public Task<DealMutationResult> ReopenAsync(RequestContext context, Guid dealId, long version, CancellationToken ct = default)
        => this.WriteAsync(
            context,
            dealId,
            true,
            conversationsChanged: true,
            (organizationId, now) => _deals.ReopenAsync(organizationId, dealId, version, context.MemberId, now, ct),
            ct);

    private static OpStatus MapStatus(DealWriteStatus status) => status switch
    {
        DealWriteStatus.Ok => OpStatus.Ok,
        DealWriteStatus.NotFound => OpStatus.NotFound,
        DealWriteStatus.Stale => OpStatus.Stale,
        DealWriteStatus.OpenDealExists => OpStatus.Conflict,
        DealWriteStatus.Refused => OpStatus.Invalid,
        DealWriteStatus.Forbidden => OpStatus.Forbidden,
        _ => OpStatus.Invalid,
    };

    // A contact the caller cannot see answers like one that does not exist.
    private async Task<ContactProfile?> SeenContactAsync(RequestContext context, Guid contactId, CancellationToken ct)
    {
        ContactProfile? profile = await _inbox.GetContactAsync(context.OrganizationId, contactId, ct).ConfigureAwait(false);
        return profile is not null && await OmnichannelAccess.CanSeeContactAsync(_inbox, context, profile, ct).ConfigureAwait(false)
            ? profile
            : null;
    }

    // The write of a deal that exists: the permission, the sight of its contact, then the input.
    private async Task<DealMutationResult> WriteAsync(
        RequestContext context,
        Guid dealId,
        bool valid,
        bool conversationsChanged,
        Func<OrganizationId, DateTimeOffset, Task<DealWriteResult>> write,
        CancellationToken ct)
    {
        OpStatus gate = await CallerAccess.RequireActivePermissionAsync(_members, context, Permissions.OmnichannelConversationHandle, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new DealMutationResult(gate, null);
        }

        if (dealId == Guid.Empty || !valid)
        {
            return new DealMutationResult(OpStatus.Invalid, null);
        }

        DealRecord? deal = await _deals.GetAsync(context.OrganizationId, dealId, ct).ConfigureAwait(false);
        if (deal is null || await this.SeenContactAsync(context, deal.ContactId, ct).ConfigureAwait(false) is null)
        {
            return new DealMutationResult(OpStatus.NotFound, null);
        }

        DealWriteResult result = await write(context.OrganizationId, _time.GetUtcNow()).ConfigureAwait(false);
        return await this.CompleteAsync(context.OrganizationId, result, conversationsChanged).ConfigureAwait(false);
    }

    private async Task<DealMutationResult> CompleteAsync(
        OrganizationId organizationId,
        DealWriteResult result,
        bool conversationsChanged)
    {
        if (result is { Status: DealWriteStatus.Ok, Deal: { } deal })
        {
            await DealPublishing
                .PublishAsync(_inbox, _realtime, _logger, organizationId, deal.ContactId, [deal], conversationsChanged)
                .ConfigureAwait(false);
        }

        return new DealMutationResult(MapStatus(result.Status), result.Deal);
    }
}

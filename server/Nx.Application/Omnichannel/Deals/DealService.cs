// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Application.Omnichannel.Tags;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel.Deals;
using Nx.Domain.Omnichannel.Inbox;

namespace Nx.Application.Omnichannel.Deals;

/// <summary>
/// Deals and their steps. Reading needs <c>omnichannel.conversation.read</c>, writing a deal
/// <c>omnichannel.conversation.handle</c>, changing the steps <c>omnichannel.conversation.assign</c>. A deal is only reached by
/// a caller who sees its contact. Logs carry ids only: never a need, an amount or a name.
/// </summary>
public sealed class DealService : IDealService
{
    private static readonly Action<ILogger, Guid, Exception?> s_stagePublishFailed = LoggerMessage.Define<Guid>(
        LogLevel.Warning,
        new EventId(2271, "DealStagePublishFailed"),
        "Publishing deal steps failed OrganizationId={OrganizationId}.");

    private readonly IDealStore _deals;
    private readonly IDealStageStore _stages;
    private readonly IInboxQueryStore _inbox;
    private readonly IMemberDirectoryReader _members;
    private readonly IDealRealtimeNotifier _realtime;
    private readonly TimeProvider _time;
    private readonly ILogger<DealService> _logger;

    /// <summary>Initializes a new <see cref="DealService"/>.</summary>
    public DealService(
        IDealStore deals,
        IDealStageStore stages,
        IInboxQueryStore inbox,
        IMemberDirectoryReader members,
        IDealRealtimeNotifier realtime,
        TimeProvider time,
        ILogger<DealService> logger)
    {
        ArgumentNullException.ThrowIfNull(deals);
        ArgumentNullException.ThrowIfNull(stages);
        ArgumentNullException.ThrowIfNull(inbox);
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(realtime);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);

        _deals = deals;
        _stages = stages;
        _inbox = inbox;
        _members = members;
        _realtime = realtime;
        _time = time;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<DealStageListResult> ListStagesAsync(RequestContext context, bool includeArchived, CancellationToken ct = default)
    {
        OpStatus gate = await this.GateAsync(context, Permissions.OmnichannelConversationRead, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new DealStageListResult(gate, []);
        }

        IReadOnlyList<DealStageRecord> stages = await _stages
            .ListAsync(context.OrganizationId, includeArchived, _time.GetUtcNow(), ct)
            .ConfigureAwait(false);
        return new DealStageListResult(OpStatus.Ok, stages);
    }

    /// <inheritdoc />
    public async Task<DealStageUpsertOutcome> UpsertStageAsync(
        RequestContext context,
        Guid stageId,
        string name,
        uint colorArgb,
        CancellationToken ct = default)
    {
        OpStatus gate = await this.GateAsync(context, Permissions.OmnichannelConversationAssign, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new DealStageUpsertOutcome(gate, Guid.Empty);
        }

        string trimmed = (name ?? string.Empty).Trim();
        if (!DealRules.IsValidName(trimmed))
        {
            return new DealStageUpsertOutcome(OpStatus.Invalid, Guid.Empty);
        }

        DateTimeOffset now = _time.GetUtcNow();
        DealStageUpsertResult result = await _stages
            .UpsertAsync(context.OrganizationId, stageId, trimmed, colorArgb, now, Audit(context, stageId, now), ct)
            .ConfigureAwait(false);
        OpStatus status = MapStatus(result.Status);
        if (status == OpStatus.Ok)
        {
            await this.PublishStagesAsync(context.OrganizationId, ct).ConfigureAwait(false);
        }

        return new DealStageUpsertOutcome(status, status == OpStatus.Ok ? result.StageId : Guid.Empty);
    }

    /// <inheritdoc />
    public async Task<OpStatus> SetStageArchivedAsync(
        RequestContext context,
        Guid stageId,
        bool archived,
        Guid moveToStageId,
        CancellationToken ct = default)
    {
        OpStatus gate = await this.GateAsync(context, Permissions.OmnichannelConversationAssign, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return gate;
        }

        if (stageId == Guid.Empty)
        {
            return OpStatus.Invalid;
        }

        DateTimeOffset now = _time.GetUtcNow();
        OpStatus status = MapStatus(await _stages
            .SetArchivedAsync(context.OrganizationId, stageId, archived, moveToStageId, now, Audit(context, stageId, now), ct)
            .ConfigureAwait(false));
        if (status == OpStatus.Ok)
        {
            await this.PublishStagesAsync(context.OrganizationId, ct).ConfigureAwait(false);
        }

        return status;
    }

    /// <inheritdoc />
    public async Task<OpStatus> ReorderStagesAsync(RequestContext context, IReadOnlyList<Guid> stageIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stageIds);

        OpStatus gate = await this.GateAsync(context, Permissions.OmnichannelConversationAssign, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return gate;
        }

        if (stageIds.Count is 0 or > DealRules.MaxActiveStages || stageIds.Distinct().Count() != stageIds.Count)
        {
            return OpStatus.Invalid;
        }

        DateTimeOffset now = _time.GetUtcNow();
        OpStatus status = MapStatus(await _stages
            .ReorderAsync(context.OrganizationId, stageIds, now, Audit(context, Guid.Empty, now), ct)
            .ConfigureAwait(false));
        if (status == OpStatus.Ok)
        {
            await this.PublishStagesAsync(context.OrganizationId, ct).ConfigureAwait(false);
        }

        return status;
    }

    /// <inheritdoc />
    public async Task<DealListResult> GetContactDealsAsync(RequestContext context, Guid contactId, CancellationToken ct = default)
    {
        OpStatus gate = await this.GateAsync(context, Permissions.OmnichannelConversationRead, ct).ConfigureAwait(false);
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
    public async Task<DealMutationResult> OpenAsync(RequestContext context, Guid contactId, Guid conversationId, CancellationToken ct = default)
    {
        OpStatus gate = await this.GateAsync(context, Permissions.OmnichannelConversationHandle, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new DealMutationResult(gate, null);
        }

        if (contactId == Guid.Empty || conversationId == Guid.Empty)
        {
            return new DealMutationResult(OpStatus.Invalid, null);
        }

        if (await this.SeenContactAsync(context, contactId, ct).ConfigureAwait(false) is null)
        {
            return new DealMutationResult(OpStatus.NotFound, null);
        }

        DealWriteResult result = await _deals
            .OpenAsync(context.OrganizationId, contactId, conversationId, context.MemberId, _time.GetUtcNow(), ct)
            .ConfigureAwait(false);
        return await this.CompleteAsync(context.OrganizationId, result, conversationsChanged: true, ct).ConfigureAwait(false);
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
            (organizationId, now) => _deals.MoveAsync(organizationId, dealId, version, stageId, context.MemberId, now, ct),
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

    private static OpStatus MapStatus(DealStageWriteStatus status) => status switch
    {
        DealStageWriteStatus.Ok => OpStatus.Ok,
        DealStageWriteStatus.NotFound => OpStatus.NotFound,
        DealStageWriteStatus.NameConflict or DealStageWriteStatus.MoveTargetRequired => OpStatus.Conflict,
        DealStageWriteStatus.LimitReached or DealStageWriteStatus.LastStage or DealStageWriteStatus.Invalid => OpStatus.Invalid,
        _ => OpStatus.Invalid,
    };

    private static OpStatus MapStatus(DealWriteStatus status) => status switch
    {
        DealWriteStatus.Ok => OpStatus.Ok,
        DealWriteStatus.NotFound => OpStatus.NotFound,
        DealWriteStatus.Stale => OpStatus.Stale,
        DealWriteStatus.OpenDealExists => OpStatus.Conflict,
        DealWriteStatus.Refused => OpStatus.Invalid,
        _ => OpStatus.Invalid,
    };

    private static AuditLogEntry Audit(RequestContext context, Guid stageId, DateTimeOffset now)
        => AuditLogEntry.Create(
            context.OrganizationId,
            context.MemberId,
            AuditAction.DealStagesChanged,
            now,
            targetKind: AuditTargetKind.None,
            targetId: stageId);

    private Task<OpStatus> GateAsync(RequestContext context, string permission, CancellationToken ct)
        => ConversationAccess.GateAsync(_members, context, permission, ct);

    // A contact the caller cannot see answers like one that does not exist.
    private async Task<ContactProfile?> SeenContactAsync(RequestContext context, Guid contactId, CancellationToken ct)
    {
        ContactProfile? profile = await _inbox.GetContactAsync(context.OrganizationId, contactId, ct).ConfigureAwait(false);
        return profile is not null && await ConversationAccess.CanSeeContactAsync(_inbox, context, profile, ct).ConfigureAwait(false)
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
        OpStatus gate = await this.GateAsync(context, Permissions.OmnichannelConversationHandle, ct).ConfigureAwait(false);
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
        return await this.CompleteAsync(context.OrganizationId, result, conversationsChanged, ct).ConfigureAwait(false);
    }

    private async Task<DealMutationResult> CompleteAsync(
        OrganizationId organizationId,
        DealWriteResult result,
        bool conversationsChanged,
        CancellationToken ct)
    {
        if (result is { Status: DealWriteStatus.Ok, Deal: { } deal })
        {
            await DealPublishing
                .PublishAsync(_inbox, _realtime, _logger, organizationId, deal.ContactId, [deal], conversationsChanged, ct)
                .ConfigureAwait(false);
        }

        return new DealMutationResult(MapStatus(result.Status), result.Deal);
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Realtime push is best-effort; clients converge by listing the steps again.")]
    private async Task PublishStagesAsync(OrganizationId organizationId, CancellationToken ct)
    {
        try
        {
            IReadOnlyList<DealStageRecord> stages = await _stages.ListAsync(organizationId, true, _time.GetUtcNow(), ct).ConfigureAwait(false);
            await _realtime.PublishDealStagesChangedAsync(organizationId, stages, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            s_stagePublishFailed(_logger, organizationId.Value, ex);
        }
    }
}

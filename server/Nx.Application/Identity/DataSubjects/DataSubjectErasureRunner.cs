// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.DataSubjects;
using Nx.Abstractions.Realtime;
using Nx.Application.Identity.StaffRecords;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Contracts.Identity.Sessions;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.DataSubjects;

namespace Nx.Application.Identity.DataSubjects;

/// <summary>
/// Resumable, idempotent erasure of one member's or one customer contact's personal data, or anonymisation of one Zalo group sender. Authored chat messages are anonymised,
/// never deleted or rewritten: the member row stays (foreign keys) and carries <c>erased_at</c>. The <c>phase</c> column is the
/// only resume state (last completed phase); the audit row is written exactly once, when the request moves to Completed.
/// </summary>
public sealed class DataSubjectErasureRunner
{
    /// <summary>Rows deleted or blanked per batch statement.</summary>
    public const int BatchSize = 1000;

    private readonly IDataSubjectRequestStore _requests;
    private readonly IDataSubjectStateReader _state;
    private readonly IDataSubjectErasureStore _erasure;
    private readonly ISessionRealtimeControl _realtimeControl;
    private readonly TimeProvider _timeProvider;

    /// <summary>Initializes a new <see cref="DataSubjectErasureRunner"/>.</summary>
    public DataSubjectErasureRunner(
        IDataSubjectRequestStore requests,
        IDataSubjectStateReader state,
        IDataSubjectErasureStore erasure,
        ISessionRealtimeControl realtimeControl,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(requests);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(erasure);
        ArgumentNullException.ThrowIfNull(realtimeControl);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _requests = requests;
        _state = state;
        _erasure = erasure;
        _realtimeControl = realtimeControl;
        _timeProvider = timeProvider;
    }

    /// <summary>Runs every remaining phase of <paramref name="request"/> and returns its final persisted state (Completed or Blocked).</summary>
    public Task<DataSubjectRequest> RunAsync(DataSubjectRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.Kind switch
        {
            DataSubjectRequestKind.MemberErasure => this.RunMemberAsync(request, ct),
            DataSubjectRequestKind.ContactErasure => this.RunContactAsync(request, ct),
            DataSubjectRequestKind.GroupSenderErasure => this.RunGroupSenderAsync(request, ct),
            DataSubjectRequestKind.Export or DataSubjectRequestKind.GroupSenderExport or DataSubjectRequestKind.ContactExport => throw new ArgumentException("An export is not an erasure.", nameof(request)),
            _ => throw new ArgumentException("Unknown request kind.", nameof(request)),
        };
    }

    private async Task<DataSubjectRequest> RunMemberAsync(DataSubjectRequest request, CancellationToken ct)
    {
        if (request.SubjectMemberId is not { } member)
        {
            throw new ArgumentException("A member erasure needs a subject member.", nameof(request));
        }

        OrganizationId organization = request.OrganizationId;
        DataSubjectRequest current = request;

        if (current.Phase < 1)
        {
            if (await _state.IsOrganizationOnLegalHoldAsync(organization, ct).ConfigureAwait(false))
            {
                return await this.BlockAsync(current, ct).ConfigureAwait(false);
            }

            DataSubjectMemberScrub scrub = await _erasure
                .ScrubMemberAsync(
                    organization,
                    member,
                    _timeProvider.GetUtcNow(),
                    (byte)SessionRevokeReason.MemberErased,
                    (recordId, fileId) => AuditLogEntry.Create(
                        organization,
                        current.RequestedBy,
                        AuditAction.StaffFileDeleted,
                        _timeProvider.GetUtcNow(),
                        detailJson: StaffRecordAuditDetail.StaffFile(fileId, StaffFileKind.Cv),
                        targetKind: AuditTargetKind.StaffRecord,
                        targetId: recordId),
                    ct)
                .ConfigureAwait(false);
            if (scrub.Refused)
            {
                return await this.BlockAsync(current, ct).ConfigureAwait(false);
            }

            IReadOnlyList<DeviceSessionId> revoked = scrub.RevokedSessions;
            current = await this.AdvanceAsync(current, 1, ct).ConfigureAwait(false);

            for (int i = 0; i < revoked.Count; i++)
            {
                await _realtimeControl
                    .DisconnectDeviceSessionAsync(organization, member, revoked[i], SessionRevokeReason.MemberErased, ct)
                    .ConfigureAwait(false);
            }
        }

        if (current.Phase < 2)
        {
            // The revocation is committed with the scrub, so it is durable; the live sockets are not. A crash or a failure after
            // phase 1 therefore resumes here and drops every live connection of the member again (an idempotent no-op when none)
            // before the phase can advance.
            await _realtimeControl
                .DisconnectMemberAsync(organization, member, SessionRevokeReason.MemberErased, ct)
                .ConfigureAwait(false);

            int deleted;
            do
            {
                deleted = await _erasure.DeleteMemberRelationsBatchAsync(organization, member, BatchSize, ct).ConfigureAwait(false);
            }
            while (deleted >= BatchSize);

            int removedReplies;
            do
            {
                removedReplies = await _erasure.DeleteMemberQuickRepliesBatchAsync(organization, member, _timeProvider.GetUtcNow(), BatchSize, ct).ConfigureAwait(false);
            }
            while (removedReplies >= BatchSize);

            await _erasure.ReleaseMemberDealPipelinesAsync(organization, member, _timeProvider.GetUtcNow(), ct).ConfigureAwait(false);

            int removedAssignments;
            do
            {
                removedAssignments = await _erasure.RemoveMemberOrganizationUnitAssignmentsBatchAsync(organization, member, BatchSize, ct).ConfigureAwait(false);
            }
            while (removedAssignments >= BatchSize);

            current = await this.AdvanceAsync(current, 2, ct).ConfigureAwait(false);
        }

        if (current.Phase < 3)
        {
            _ = await _erasure.QueueMemberProfileObjectsAsync(organization, member, _timeProvider.GetUtcNow(), ct).ConfigureAwait(false);
            current = await this.AdvanceAsync(current, 3, ct).ConfigureAwait(false);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        AuditLogEntry audit = AuditLogEntry.Create(
            organization,
            request.RequestedBy,
            AuditAction.MemberErased,
            now,
            targetMemberId: member,
            detailJson: DataSubjectAuditDetail.DataSubjectRequestId(request.Id),
            targetKind: AuditTargetKind.DataSubjectRequest,
            targetId: request.Id);
        return await this.CompleteAsync(current, audit, now, ct).ConfigureAwait(false);
    }

    private async Task<DataSubjectRequest> RunContactAsync(DataSubjectRequest request, CancellationToken ct)
    {
        if (request.SubjectContactId is not { } contactId)
        {
            throw new ArgumentException("A contact erasure needs a subject contact.", nameof(request));
        }

        OrganizationId organization = request.OrganizationId;
        DataSubjectRequest current = request;

        if (current.Phase < 1)
        {
            if (await _state.IsOrganizationOnLegalHoldAsync(organization, ct).ConfigureAwait(false))
            {
                return await this.BlockAsync(current, ct).ConfigureAwait(false);
            }

            await _erasure.ScrubContactAsync(organization, contactId, _timeProvider.GetUtcNow(), ct).ConfigureAwait(false);
            current = await this.AdvanceAsync(current, 1, ct).ConfigureAwait(false);
        }

        if (current.Phase < 2)
        {
            int blanked;
            do
            {
                blanked = await _erasure.BlankInboundMessagesBatchAsync(organization, contactId, _timeProvider.GetUtcNow(), BatchSize, ct).ConfigureAwait(false);
            }
            while (blanked >= BatchSize);

            current = await this.AdvanceAsync(current, 2, ct).ConfigureAwait(false);
        }

        if (current.Phase < 3)
        {
            // Media objects of blanked messages and contact avatars were queued with their phases; nothing more to do.
            current = await this.AdvanceAsync(current, 3, ct).ConfigureAwait(false);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        AuditLogEntry audit = AuditLogEntry.Create(
            organization,
            request.RequestedBy,
            AuditAction.ContactErased,
            now,
            detailJson: DataSubjectAuditDetail.DataSubjectRequestId(request.Id),
            targetKind: AuditTargetKind.OmniContact,
            targetId: contactId);
        return await this.CompleteAsync(current, audit, now, ct).ConfigureAwait(false);
    }

    private async Task<DataSubjectRequest> RunGroupSenderAsync(DataSubjectRequest request, CancellationToken ct)
    {
        if (request.SubjectChannelAccountId is not { } accountId || string.IsNullOrEmpty(request.SubjectProviderUserId))
        {
            throw new ArgumentException("A group-sender erasure needs a channel account and a provider user id.", nameof(request));
        }

        string providerId = request.SubjectProviderUserId;
        OrganizationId organization = request.OrganizationId;
        DataSubjectRequest current = request;

        if (current.Phase < 1)
        {
            if (await _state.IsOrganizationOnLegalHoldAsync(organization, ct).ConfigureAwait(false))
            {
                return await this.BlockAsync(current, ct).ConfigureAwait(false);
            }

            // One random token per request, applied to every matched message of this run; kept nowhere else.
            string pseudonym = GroupSenderPseudonym.Create();
            int changed;
            do
            {
                changed = await _erasure.AnonymiseGroupSenderBatchAsync(organization, accountId, providerId, pseudonym, BatchSize, ct).ConfigureAwait(false);
            }
            while (changed >= BatchSize);

            // The outbound @mentions that address the same person get the same pseudonym, so no table keeps the original id.
            do
            {
                changed = await _erasure.AnonymiseGroupMentionBatchAsync(organization, accountId, providerId, pseudonym, BatchSize, ct).ConfigureAwait(false);
            }
            while (changed >= BatchSize);

            current = await this.AdvanceAsync(current, 1, ct).ConfigureAwait(false);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        AuditLogEntry audit = AuditLogEntry.Create(
            organization,
            request.RequestedBy,
            AuditAction.GroupSenderErased,
            now,
            detailJson: DataSubjectAuditDetail.DataSubjectRequestId(request.Id),
            targetKind: AuditTargetKind.ChannelAccount,
            targetId: accountId);
        return await this.CompleteAsync(current, audit, now, ct).ConfigureAwait(false);
    }

    private async Task<DataSubjectRequest> AdvanceAsync(DataSubjectRequest request, short phase, CancellationToken ct)
    {
        DataSubjectRequest next = request with { Phase = phase };
        _ = await _requests.SaveAsync(next, null, ct).ConfigureAwait(false);
        return next;
    }

    private async Task<DataSubjectRequest> CompleteAsync(DataSubjectRequest request, AuditLogEntry audit, DateTimeOffset now, CancellationToken ct)
    {
        DataSubjectRequest completed = request with
        {
            Phase = 4,
            Status = DataSubjectRequestStatus.Completed,
            CompletedAt = now,
            LockedUntil = null,
            FailureCode = null,
        };

        // The audit row is written only when the status actually changes to Completed, so a re-run never duplicates it.
        _ = await _requests.SaveAsync(completed, audit, ct).ConfigureAwait(false);
        return completed;
    }

    private async Task<DataSubjectRequest> BlockAsync(DataSubjectRequest request, CancellationToken ct)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        DataSubjectRequest blocked = request with { Status = DataSubjectRequestStatus.Blocked, LockedUntil = null };
        AuditLogEntry audit = AuditLogEntry.Create(
            request.OrganizationId,
            request.RequestedBy,
            AuditAction.DataSubjectRequestBlocked,
            now,
            targetMemberId: request.SubjectMemberId,
            detailJson: DataSubjectAuditDetail.DataSubjectKind((int)request.Kind),
            targetKind: request.Kind == DataSubjectRequestKind.ContactErasure ? AuditTargetKind.OmniContact : AuditTargetKind.DataSubjectRequest,
            targetId: request.Kind == DataSubjectRequestKind.ContactErasure ? request.SubjectContactId : request.Id);
        _ = await _requests.SaveAsync(blocked, audit, ct).ConfigureAwait(false);
        return blocked;
    }
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity;
using Nx.Abstractions.Identity.Roles;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.DataSubjects;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Persistence.Storage;
using Nx.Abstractions.Storage;
using Nx.Application.Identity.Members;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.DataSubjects;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Storage;

namespace Nx.Application.Identity.DataSubjects;

/// <summary>
/// PDP data-subject requests created by organization administrators: member export and erasure, customer-contact export and erasure.
/// Rows and audit detail hold ids, enums and integers only; the typed erasure confirmation is compared and discarded.
/// </summary>
public sealed class DataSubjectService : IDataSubjectService
{
    private readonly IDataSubjectRequestStore _requests;
    private readonly IDataSubjectStateReader _state;
    private readonly IMemberDirectoryReader _memberDirectory;
    private readonly IMemberPermissionResolver _permissionResolver;
    private readonly IStorageObjectStore _objectStore;
    private readonly IStoredObjectWriter _objectWriter;
    private readonly IAuditLogWriter _auditWriter;
    private readonly TimeProvider _timeProvider;
    private readonly DataSubjectSettings _settings;

    /// <summary>Initializes a new <see cref="DataSubjectService"/>.</summary>
    public DataSubjectService(
        IDataSubjectRequestStore requests,
        IDataSubjectStateReader state,
        IMemberDirectoryReader memberDirectory,
        IMemberPermissionResolver permissionResolver,
        IStorageObjectStore objectStore,
        IStoredObjectWriter objectWriter,
        IAuditLogWriter auditWriter,
        TimeProvider timeProvider,
        DataSubjectSettings settings)
    {
        ArgumentNullException.ThrowIfNull(requests);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(memberDirectory);
        ArgumentNullException.ThrowIfNull(permissionResolver);
        ArgumentNullException.ThrowIfNull(objectStore);
        ArgumentNullException.ThrowIfNull(objectWriter);
        ArgumentNullException.ThrowIfNull(auditWriter);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(settings);

        _requests = requests;
        _state = state;
        _memberDirectory = memberDirectory;
        _permissionResolver = permissionResolver;
        _objectStore = objectStore;
        _objectWriter = objectWriter;
        _auditWriter = auditWriter;
        _timeProvider = timeProvider;
        _settings = settings;
    }

    // The permission decides. An erasure cannot be undone, so it also takes an administrator's rank.
    private static bool MayRequest(EffectivePermissionSet permissions, bool isErasure)
        => isErasure
            ? permissions.HasPermission(Permissions.ComplianceErase) && permissions.IsOrganizationAdminOrOwner
            : permissions.HasPermission(Permissions.ComplianceExport);

    /// <inheritdoc />
    public async Task<(OpStatus Status, Guid RequestId)> CreateAsync(
        RequestContext context,
        DataSubjectRequestKind kind,
        Guid targetMemberId,
        Guid targetContactId,
        string confirmation,
        CancellationToken ct = default)
    {
        if (context.OrganizationId.IsEmpty || context.MemberId.IsEmpty)
        {
            return (OpStatus.Unauthorized, Guid.Empty);
        }

        if (kind is not (DataSubjectRequestKind.Export or DataSubjectRequestKind.MemberErasure
            or DataSubjectRequestKind.ContactErasure or DataSubjectRequestKind.ContactExport))
        {
            return (OpStatus.Invalid, Guid.Empty);
        }

        bool isExport = kind is DataSubjectRequestKind.Export or DataSubjectRequestKind.ContactExport;
        if (!MayRequest(context.Permissions, isErasure: !isExport))
        {
            return (OpStatus.Forbidden, Guid.Empty);
        }

        bool isContact = kind is DataSubjectRequestKind.ContactErasure or DataSubjectRequestKind.ContactExport;
        if ((isContact && targetContactId == Guid.Empty) || (!isContact && targetMemberId == Guid.Empty))
        {
            return (OpStatus.NotFound, Guid.Empty);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        MemberRecord? member = null;
        if (!isContact)
        {
            member = await _memberDirectory
                .GetMemberAsync(context.OrganizationId, new MemberId(targetMemberId), ct)
                .ConfigureAwait(false);
            if (member is null)
            {
                return (OpStatus.NotFound, Guid.Empty);
            }
        }

        // A customer who was merged away is exported as the contact that holds the merged data.
        if (kind == DataSubjectRequestKind.ContactExport)
        {
            targetContactId = await _state.GetContactMergeRootAsync(context.OrganizationId, targetContactId, ct).ConfigureAwait(false);
        }

        DataSubjectState state = isContact
            ? await _state.GetContactStateAsync(context.OrganizationId, targetContactId, ct).ConfigureAwait(false)
            : await _state.GetMemberStateAsync(context.OrganizationId, member!.Id, now, ct).ConfigureAwait(false);
        if (!state.Exists)
        {
            return (OpStatus.NotFound, Guid.Empty);
        }

        if (state.Erased)
        {
            return (OpStatus.Conflict, Guid.Empty);
        }

        if (kind == DataSubjectRequestKind.MemberErasure)
        {
            OpStatus guard = await this.GuardMemberErasureAsync(context, member!, state, confirmation, ct).ConfigureAwait(false);
            if (guard != OpStatus.Ok)
            {
                return (guard, Guid.Empty);
            }
        }

        bool blocked = !isExport
            && await _state.IsOrganizationOnLegalHoldAsync(context.OrganizationId, ct).ConfigureAwait(false);

        Guid requestId = Guid.CreateVersion7();
        AuditAction auditAction = blocked
            ? AuditAction.DataSubjectRequestBlocked
            : isExport ? AuditAction.DataSubjectExportRequested : AuditAction.DataSubjectErasureRequested;
        // The log names the customer for an export and for an erasure request, by id.
        bool targetsContact = kind == DataSubjectRequestKind.ContactExport
            || (auditAction == AuditAction.DataSubjectErasureRequested && isContact);
        // Ids and the integer kind only: who asked, which subject, which request. The completion row (MemberErased or ContactErased)
        // is written by the worker; this one records the request itself, in the same transaction as the queue insert.
        AuditLogEntry audit = AuditLogEntry.Create(
            context.OrganizationId,
            context.MemberId,
            auditAction,
            now,
            targetMemberId: isContact ? null : new MemberId(targetMemberId),
            detailJson: auditAction == AuditAction.DataSubjectErasureRequested || targetsContact
                ? AuditDetail.DataSubjectErasureRequest((int)kind, requestId)
                : AuditDetail.DataSubjectKind((int)kind),
            targetKind: targetsContact ? AuditTargetKind.OmniContact : AuditTargetKind.DataSubjectRequest,
            targetId: targetsContact ? targetContactId : requestId);

        DataSubjectRequest row = new()
        {
            OrganizationId = context.OrganizationId,
            Id = requestId,
            Kind = kind,
            SubjectMemberId = isContact ? null : new MemberId(targetMemberId),
            SubjectContactId = isContact ? targetContactId : null,
            Status = blocked ? DataSubjectRequestStatus.Blocked : DataSubjectRequestStatus.Queued,
            RequestedBy = context.MemberId,
            RequestedAt = now,
            DueAt = now.AddDays(_settings.DueDays),
            NextAttemptAt = now,
        };

        (Guid id, _) = await _requests.InsertAsync(row, audit, ct).ConfigureAwait(false);
        if (blocked)
        {
            return (OpStatus.Conflict, id);
        }

        return id == Guid.Empty ? (OpStatus.Fault, Guid.Empty) : (OpStatus.Ok, id);
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, Guid RequestId)> CreateGroupSenderAsync(
        RequestContext context,
        DataSubjectRequestKind kind,
        Guid channelAccountId,
        string providerUserId,
        string confirmation,
        CancellationToken ct = default)
    {
        if (context.OrganizationId.IsEmpty || context.MemberId.IsEmpty)
        {
            return (OpStatus.Unauthorized, Guid.Empty);
        }

        if (kind is not (DataSubjectRequestKind.GroupSenderExport or DataSubjectRequestKind.GroupSenderErasure))
        {
            return (OpStatus.Invalid, Guid.Empty);
        }

        bool isErasure = kind == DataSubjectRequestKind.GroupSenderErasure;
        if (!MayRequest(context.Permissions, isErasure))
        {
            return (OpStatus.Forbidden, Guid.Empty);
        }

        string trimmed = (providerUserId ?? string.Empty).Trim();
        if (trimmed.Length == 0
            || trimmed.Length > GroupSenderPolicy.MaxProviderUserIdLength
            || trimmed.StartsWith(GroupSenderPolicy.ErasedPrefix, StringComparison.Ordinal))
        {
            return (OpStatus.Invalid, Guid.Empty);
        }

        // Another organization's account or sender is indistinguishable from a missing one (fail closed).
        if (channelAccountId == Guid.Empty)
        {
            return (OpStatus.NotFound, Guid.Empty);
        }

        DataSubjectState state = await _state
            .GetGroupSenderStateAsync(context.OrganizationId, channelAccountId, trimmed, ct)
            .ConfigureAwait(false);
        if (!state.Exists)
        {
            return (OpStatus.NotFound, Guid.Empty);
        }

        // The typed confirmation is compared and dropped; it is never stored or logged.
        if (isErasure && !string.Equals((confirmation ?? string.Empty).Trim(), trimmed, StringComparison.Ordinal))
        {
            return (OpStatus.Invalid, Guid.Empty);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        bool blocked = isErasure && await _state.IsOrganizationOnLegalHoldAsync(context.OrganizationId, ct).ConfigureAwait(false);

        Guid requestId = Guid.CreateVersion7();
        AuditAction auditAction = blocked
            ? AuditAction.DataSubjectRequestBlocked
            : isErasure ? AuditAction.DataSubjectErasureRequested : AuditAction.DataSubjectExportRequested;
        // Ids and the integer kind only: the audit target is the request, never the sender.
        AuditLogEntry audit = AuditLogEntry.Create(
            context.OrganizationId,
            context.MemberId,
            auditAction,
            now,
            detailJson: auditAction == AuditAction.DataSubjectErasureRequested
                ? AuditDetail.DataSubjectErasureRequest((int)kind, requestId)
                : AuditDetail.DataSubjectKind((int)kind),
            targetKind: AuditTargetKind.DataSubjectRequest,
            targetId: requestId);

        DataSubjectRequest row = new()
        {
            OrganizationId = context.OrganizationId,
            Id = requestId,
            Kind = kind,
            SubjectChannelAccountId = channelAccountId,
            SubjectProviderUserId = blocked ? null : trimmed,
            Status = blocked ? DataSubjectRequestStatus.Blocked : DataSubjectRequestStatus.Queued,
            RequestedBy = context.MemberId,
            RequestedAt = now,
            DueAt = now.AddDays(_settings.DueDays),
            NextAttemptAt = now,
        };

        (Guid id, _) = await _requests.InsertAsync(row, audit, ct).ConfigureAwait(false);
        if (blocked)
        {
            return (OpStatus.Conflict, id);
        }

        return id == Guid.Empty ? (OpStatus.Fault, Guid.Empty) : (OpStatus.Ok, id);
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, IReadOnlyList<DataSubjectRequestView> Items)> ListAsync(
        RequestContext context,
        int limit,
        Guid beforeRequestId,
        CancellationToken ct = default)
    {
        if (context.OrganizationId.IsEmpty || context.MemberId.IsEmpty)
        {
            return (OpStatus.Unauthorized, []);
        }

        if (!context.Permissions.HasPermission(Permissions.ComplianceExport)
            && !context.Permissions.HasPermission(Permissions.ComplianceErase))
        {
            return (OpStatus.Forbidden, []);
        }

        int clamped = Math.Clamp(limit, 1, DataSubjectPolicy.MaxListLimit);
        IReadOnlyList<DataSubjectRequest> rows = await _requests
            .ListAsync(context.OrganizationId, clamped, beforeRequestId, ct)
            .ConfigureAwait(false);

        DateTimeOffset now = _timeProvider.GetUtcNow();
        List<DataSubjectRequestView> items = new(rows.Count);
        for (int i = 0; i < rows.Count; i++)
        {
            DataSubjectRequest r = rows[i];
            bool overdue = r.DueAt < now && r.Status is DataSubjectRequestStatus.Queued or DataSubjectRequestStatus.Running;
            items.Add(new DataSubjectRequestView(r, overdue));
        }

        return (OpStatus.Ok, items);
    }

    /// <inheritdoc />
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A failed audit write must fail closed without surfacing details.")]
    public async Task<(OpStatus Status, string Url)> IssueExportDownloadAsync(
        RequestContext context,
        Guid requestId,
        CancellationToken ct = default)
    {
        static (OpStatus Status, string Url) none(OpStatus status)
            => (status, string.Empty);

        if (context.OrganizationId.IsEmpty || context.MemberId.IsEmpty)
        {
            return none(OpStatus.Unauthorized);
        }

        if (!context.Permissions.HasPermission(Permissions.ComplianceExport))
        {
            return none(OpStatus.Forbidden);
        }

        DataSubjectRequest? request = requestId == Guid.Empty
            ? null
            : await _requests.GetAsync(context.OrganizationId, requestId, ct).ConfigureAwait(false);
        DateTimeOffset now = _timeProvider.GetUtcNow();
        if (request is null
            || request.Kind is not (DataSubjectRequestKind.Export or DataSubjectRequestKind.GroupSenderExport
                or DataSubjectRequestKind.ContactExport)
            || request.RequestedBy != context.MemberId
            || request.Status != DataSubjectRequestStatus.Completed
            || request.ResultObjectId is not { } objectId
            || request.ExpiresAt is not { } expiresAt
            || expiresAt <= now)
        {
            return none(OpStatus.NotFound);
        }

        StorageObjectRecord? record = await _objectStore.GetObjectAsync(context.OrganizationId, objectId, ct).ConfigureAwait(false);
        if (record is null || record.Purpose != StorageObjectPurpose.DataExport || record.Status != StorageObjectStatus.Committed)
        {
            return none(OpStatus.NotFound);
        }

        string? url = await _objectWriter
            .PresignDownloadAsync(context.OrganizationId, record.Id, record.ObjectKey, record.ContentType, record.SizeBytes, ct)
            .ConfigureAwait(false);
        if (string.IsNullOrEmpty(url))
        {
            return none(OpStatus.Unavailable);
        }

        // Fail closed: the download is audited before the URL (a bearer credential) leaves the service.
        try
        {
            AuditLogEntry audit = AuditLogEntry.Create(
                context.OrganizationId,
                context.MemberId,
                AuditAction.DataSubjectExportDownloaded,
                now,
                targetMemberId: request.SubjectMemberId,
                detailJson: AuditDetail.DataSubjectKind((int)request.Kind),
                targetKind: AuditTargetKind.DataSubjectRequest,
                targetId: request.Id);
            await _auditWriter.AppendAsync(context.OrganizationId, audit, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            return none(OpStatus.Unavailable);
        }

        return (OpStatus.Ok, url);
    }

    private async Task<OpStatus> GuardMemberErasureAsync(
        RequestContext context,
        MemberRecord target,
        DataSubjectState state,
        string confirmation,
        CancellationToken ct)
    {
        if (target.Id == context.MemberId || state.IsLastActiveOwner)
        {
            return OpStatus.Conflict;
        }

        OpStatus authority = await MemberTargetAuthorityGuard.RequireAuthorityOverAsync(_permissionResolver, context.Permissions, target, ct)
            .ConfigureAwait(false);
        if (authority != OpStatus.Ok)
        {
            return authority;
        }

        string expected = !string.IsNullOrWhiteSpace(target.EmailNormalized) ? target.EmailNormalized : target.DisplayName;
        return !string.IsNullOrWhiteSpace(confirmation)
            && string.Equals(confirmation.Trim(), expected, StringComparison.OrdinalIgnoreCase)
            ? OpStatus.Ok
            : OpStatus.Invalid;
    }
}

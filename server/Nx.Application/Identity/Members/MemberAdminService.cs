// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Codec.Security.Hashing;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.Members;
using Nx.Abstractions.Identity.Roles;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.DataSubjects;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Persistence.Push;
using Nx.Abstractions.Realtime;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Identity.Sessions;

namespace Nx.Application.Identity.Members;

/// <summary>
/// Organization administration commands over member accounts. Mutations run the shared guards
/// (target exists, not self, caller outranks the target and holds every permission the target holds), then one store transaction that also commits the audit row.
/// </summary>
public sealed class MemberAdminService : IMemberAdminService
{
    private const int MaxDeviceSessions = 100;
    private const int MaxListedMembers = 5000;

    private readonly IMemberDirectoryReader _memberDirectory;
    private readonly IMemberAdministrationStore _administrationStore;
    private readonly IDeviceSessionStore _sessionStore;
    private readonly IMemberPermissionResolver _permissionResolver;
    private readonly ISessionRealtimeControl _realtimeControl;
    private readonly TimeProvider _timeProvider;
    private readonly IPushDeviceRegistry _pushDevices;
    private readonly IDataSubjectStateReader _dataSubjects;
    private readonly IOrganizationStore _organizations;

    /// <summary>Initializes a new <see cref="MemberAdminService"/>.</summary>
    public MemberAdminService(
        IMemberDirectoryReader memberDirectory,
        IMemberAdministrationStore administrationStore,
        IDeviceSessionStore sessionStore,
        IMemberPermissionResolver permissionResolver,
        ISessionRealtimeControl realtimeControl,
        TimeProvider timeProvider,
        IPushDeviceRegistry pushDevices,
        IDataSubjectStateReader dataSubjects,
        IOrganizationStore organizations)
    {
        ArgumentNullException.ThrowIfNull(organizations);
        ArgumentNullException.ThrowIfNull(memberDirectory);
        ArgumentNullException.ThrowIfNull(administrationStore);
        ArgumentNullException.ThrowIfNull(sessionStore);
        ArgumentNullException.ThrowIfNull(permissionResolver);
        ArgumentNullException.ThrowIfNull(realtimeControl);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(pushDevices);
        ArgumentNullException.ThrowIfNull(dataSubjects);

        _memberDirectory = memberDirectory;
        _administrationStore = administrationStore;
        _sessionStore = sessionStore;
        _permissionResolver = permissionResolver;
        _realtimeControl = realtimeControl;
        _timeProvider = timeProvider;
        _pushDevices = pushDevices;
        _dataSubjects = dataSubjects;
        _organizations = organizations;
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, IReadOnlyList<AdminMemberRow> Members)> ListMembersAsync(
        RequestContext context,
        CancellationToken ct = default)
    {
        if (context.OrganizationId.IsEmpty || context.MemberId.IsEmpty)
        {
            return (OpStatus.Unauthorized, []);
        }

        // Every standard role holds organization.member.read (the chat directory), but this list also exposes status,
        // roles, last-seen and session counts, so it additionally requires a member-administration permission.
        if (!context.Permissions.HasPermission(Permissions.OrganizationMemberRead)
            || !(context.Permissions.HasPermission(Permissions.OrganizationMemberUpdate)
                || context.Permissions.HasPermission(Permissions.OrganizationMemberDisable)))
        {
            return (OpStatus.Forbidden, []);
        }

        IReadOnlyList<AdminMemberRow> rows = await _memberDirectory
            .ListMembersForAdminAsync(context.OrganizationId, _timeProvider.GetUtcNow(), ct)
            .ConfigureAwait(false);

        if (rows.Count > MaxListedMembers)
        {
            List<AdminMemberRow> page = new(MaxListedMembers);
            for (int i = 0; i < MaxListedMembers; i++)
            {
                page.Add(rows[i]);
            }

            return (OpStatus.Ok, page);
        }

        return (OpStatus.Ok, rows);
    }

    /// <inheritdoc />
    public async Task<OpStatus> SetDisabledAsync(
        RequestContext context,
        MemberId targetMemberId,
        bool disabled,
        CancellationToken ct = default)
    {
        if (context.OrganizationId.IsEmpty || context.MemberId.IsEmpty)
        {
            return OpStatus.Unauthorized;
        }

        if (!context.Permissions.HasPermission(Permissions.OrganizationMemberDisable))
        {
            return OpStatus.Forbidden;
        }

        (OpStatus guard, MemberRecord? target) = await this.GuardTargetAsync(context, targetMemberId, ct).ConfigureAwait(false);
        if (guard != OpStatus.Ok || target is null)
        {
            return guard;
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        if (disabled)
        {
            // A disable that was interrupted after its commit is finished by disabling again, without a second audit row.
            if (target.Status == MemberStatus.Disabled)
            {
                await this.DisconnectAsync(context.OrganizationId, target.Id, [], SessionRevokeReason.AccountDisabled, invalidatePush: true)
                    .ConfigureAwait(false);
                return OpStatus.Ok;
            }

            AuditLogEntry audit = AuditLogEntry.Create(
                context.OrganizationId,
                context.MemberId,
                AuditAction.MemberDisabled,
                now,
                targetMemberId: target.Id);

            MemberMutationOutcome outcome = await _administrationStore
                .DisableMemberAsync(context.OrganizationId, target.Id, SessionRevokeReason.AccountDisabled, now, audit, ct)
                .ConfigureAwait(false);

            if (outcome.Status is not (MemberMutationStatus.Applied or MemberMutationStatus.Unchanged))
            {
                return MapOutcome(outcome.Status);
            }

            await this.DisconnectAsync(context.OrganizationId, target.Id, outcome.RevokedSessionIds, SessionRevokeReason.AccountDisabled, outcome.RevokedSessionIds.Count > 0)
                .ConfigureAwait(false);
            return OpStatus.Ok;
        }

        if (target.Status != MemberStatus.Disabled)
        {
            return OpStatus.Ok;
        }

        AuditLogEntry enableAudit = AuditLogEntry.Create(
            context.OrganizationId,
            context.MemberId,
            AuditAction.MemberEnabled,
            now,
            targetMemberId: target.Id);

        MemberMutationOutcome enabled = await _administrationStore
            .EnableMemberAsync(context.OrganizationId, target.Id, enableAudit, ct)
            .ConfigureAwait(false);
        return MapOutcome(enabled.Status);
    }

    /// <inheritdoc />
    public async Task<OpStatus> UpdateAsync(
        RequestContext context,
        MemberId targetMemberId,
        string displayName,
        string email,
        CancellationToken ct = default)
    {
        if (context.OrganizationId.IsEmpty || context.MemberId.IsEmpty)
        {
            return OpStatus.Unauthorized;
        }

        if (!context.Permissions.HasPermission(Permissions.OrganizationMemberUpdate))
        {
            return OpStatus.Forbidden;
        }

        // An empty field is one the administrator did not change.
        string? normalizedName = null;
        string? normalizedEmail = null;
        if (string.IsNullOrEmpty(displayName) && string.IsNullOrEmpty(email))
        {
            return OpStatus.Invalid;
        }

        if (!string.IsNullOrEmpty(displayName))
        {
            if (!IdentityValidationPolicy.TryNormalizeDisplayName(displayName, out string acceptedName))
            {
                return OpStatus.Invalid;
            }

            normalizedName = acceptedName;
        }

        if (!string.IsNullOrEmpty(email))
        {
            if (!EmailAddressNormalizer.TryNormalize(email, out string acceptedEmail))
            {
                return OpStatus.Invalid;
            }

            normalizedEmail = acceptedEmail;
        }

        (OpStatus guard, MemberRecord? target) = await this.GuardTargetAsync(context, targetMemberId, ct).ConfigureAwait(false);
        if (guard != OpStatus.Ok || target is null)
        {
            return guard;
        }

        if (normalizedEmail is not null && !string.Equals(target.EmailNormalized, normalizedEmail, StringComparison.Ordinal))
        {
            MemberRecord? duplicate = await _memberDirectory
                .FindMemberByEmailAsync(context.OrganizationId, normalizedEmail, ct)
                .ConfigureAwait(false);
            if (duplicate is not null && duplicate.Id != target.Id)
            {
                return OpStatus.Conflict;
            }
        }

        // What changed is judged by the store, against the row it holds locked.
        AuditLogEntry AuditFor(bool nameChanges, bool emailChanges)
        {
            List<string> changed = new(2);
            if (nameChanges)
            {
                changed.Add("displayName");
            }

            if (emailChanges)
            {
                changed.Add("email");
            }

            return AuditLogEntry.Create(
                context.OrganizationId,
                context.MemberId,
                AuditAction.MemberUpdatedByAdmin,
                _timeProvider.GetUtcNow(),
                targetMemberId: target.Id,
                detailJson: AuditDetail.MemberFields(changed));
        }

        MemberMutationOutcome outcome = await _administrationStore
            .UpdateMemberIdentityAsync(context.OrganizationId, target.Id, normalizedName, normalizedEmail, AuditFor, ct)
            .ConfigureAwait(false);
        return MapOutcome(outcome.Status);
    }

    /// <inheritdoc />
    public async Task<PasswordWriteOutcome> ResetPasswordAsync(
        RequestContext context,
        MemberId targetMemberId,
        string newPassword,
        CancellationToken ct = default)
    {
        if (context.OrganizationId.IsEmpty || context.MemberId.IsEmpty)
        {
            return OpStatus.Unauthorized;
        }

        if (!context.Permissions.HasPermission(Permissions.OrganizationMemberUpdate))
        {
            return OpStatus.Forbidden;
        }

        OrganizationRecord? organization = await _organizations.GetOrganizationAsync(context.OrganizationId, ct).ConfigureAwait(false);
        SignInRules rules = organization?.SignInRules ?? SignInRules.Default;
        if (!rules.AllowsPassword(newPassword))
        {
            return new PasswordWriteOutcome(OpStatus.Invalid, rules.LengthNeededFor(newPassword));
        }

        (OpStatus guard, MemberRecord? target) = await this.GuardTargetAsync(context, targetMemberId, ct).ConfigureAwait(false);
        if (guard != OpStatus.Ok || target is null)
        {
            return guard;
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        string hash = Pbkdf2.Encoded.Hash(newPassword);
        AuditLogEntry audit = AuditLogEntry.Create(
            context.OrganizationId,
            context.MemberId,
            AuditAction.PasswordResetByAdmin,
            now,
            targetMemberId: target.Id);

        MemberMutationOutcome outcome = await _administrationStore
            .ResetMemberPasswordAsync(context.OrganizationId, target.Id, hash, SessionRevokeReason.AdminRevoked, now, audit, ct)
            .ConfigureAwait(false);

        if (outcome.Status != MemberMutationStatus.Applied)
        {
            return MapOutcome(outcome.Status);
        }

        await this.DisconnectAsync(context.OrganizationId, target.Id, outcome.RevokedSessionIds, SessionRevokeReason.AdminRevoked, invalidatePush: true)
            .ConfigureAwait(false);
        return OpStatus.Ok;
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, IReadOnlyList<DeviceSessionRecord> Sessions)> ListDeviceSessionsAsync(
        RequestContext context,
        MemberId targetMemberId,
        CancellationToken ct = default)
    {
        if (context.OrganizationId.IsEmpty || context.MemberId.IsEmpty)
        {
            return (OpStatus.Unauthorized, []);
        }

        bool isSelf = targetMemberId.IsEmpty || targetMemberId == context.MemberId;
        if (isSelf)
        {
            if (!context.Permissions.HasPermission(Permissions.SessionManageOwn))
            {
                return (OpStatus.Forbidden, []);
            }
        }
        else
        {
            if (!context.Permissions.HasPermission(Permissions.OrganizationSessionRevokeAny))
            {
                return (OpStatus.Forbidden, []);
            }

            MemberRecord? target = await _memberDirectory
                .GetMemberAsync(context.OrganizationId, targetMemberId, ct)
                .ConfigureAwait(false);
            if (target is null)
            {
                return (OpStatus.NotFound, []);
            }
        }

        MemberId effective = isSelf ? context.MemberId : targetMemberId;
        IReadOnlyList<DeviceSessionRecord> sessions = await _sessionStore
            .ListActiveDeviceSessionsAsync(context.OrganizationId, effective, _timeProvider.GetUtcNow(), MaxDeviceSessions, ct)
            .ConfigureAwait(false);
        return (OpStatus.Ok, sessions);
    }

    private static OpStatus MapOutcome(MemberMutationStatus status)
        => status switch
        {
            MemberMutationStatus.Applied or MemberMutationStatus.Unchanged => OpStatus.Ok,
            MemberMutationStatus.NotFound => OpStatus.NotFound,
            MemberMutationStatus.Conflict => OpStatus.Conflict,
            MemberMutationStatus.Stale or MemberMutationStatus.CatalogChanged => OpStatus.Stale,
            _ => OpStatus.Fault,
        };

    /// <summary>Shared mutation guards, in order: target exists, target is not the caller, caller outranks the target and holds every permission the target holds.</summary>
    private async Task<(OpStatus Status, MemberRecord? Target)> GuardTargetAsync(
        RequestContext context,
        MemberId targetMemberId,
        CancellationToken ct)
    {
        if (targetMemberId.IsEmpty)
        {
            return (OpStatus.NotFound, null);
        }

        MemberRecord? target = await _memberDirectory
            .GetMemberAsync(context.OrganizationId, targetMemberId, ct)
            .ConfigureAwait(false);
        if (target is null)
        {
            return (OpStatus.NotFound, null);
        }

        if (target.Id == context.MemberId)
        {
            return (OpStatus.Invalid, null);
        }

        // An erased member can never be revived or edited (erasure is irreversible). Erased accounts are always Disabled,
        // so the lookup only runs for disabled targets.
        if (target.Status == MemberStatus.Disabled
            && await _dataSubjects.IsMemberErasedAsync(context.OrganizationId, target.Id, ct).ConfigureAwait(false))
        {
            return (OpStatus.Conflict, null);
        }

        OpStatus authority = await MemberTargetAuthorityGuard.RequireAuthorityOverAsync(_permissionResolver, context.Permissions, target, ct)
            .ConfigureAwait(false);
        return authority == OpStatus.Ok ? (OpStatus.Ok, target) : (authority, null);
    }

    /// <summary>
    /// Ends what is left of a member whose sessions are all revoked. The change is committed, so nothing here depends on the
    /// caller's token. Connections go first, so a failing push registry cannot leave one open. Each newly revoked session is
    /// named in its event; the member-wide disconnect reaches what an earlier, interrupted command left behind.
    /// </summary>
    private async Task DisconnectAsync(
        OrganizationId organizationId,
        MemberId memberId,
        IReadOnlyList<DeviceSessionId> sessionIds,
        SessionRevokeReason reason,
        bool invalidatePush)
    {
        for (int i = 0; i < sessionIds.Count; i++)
        {
            await _realtimeControl
                .DisconnectDeviceSessionAsync(organizationId, memberId, sessionIds[i], reason, CancellationToken.None)
                .ConfigureAwait(false);
        }

        await _realtimeControl
            .DisconnectMemberAsync(organizationId, memberId, reason, CancellationToken.None)
            .ConfigureAwait(false);

        if (invalidatePush)
        {
            _ = await _pushDevices
                .InvalidateDevicesForMemberAsync(organizationId, memberId, CancellationToken.None)
                .ConfigureAwait(false);
        }
    }
}

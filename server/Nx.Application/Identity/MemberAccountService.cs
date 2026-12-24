// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Codec.Security.Hashing;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Persistence.Push;
using Nx.Abstractions.Realtime;
using Nx.Abstractions.Storage;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Members.C2S;
using Nx.Contracts.Identity.Sessions;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Storage;

namespace Nx.Application.Identity;

/// <summary>
/// Manages pre-provisioned member creation and self-service password updates inside an organization.
/// </summary>
public sealed class MemberAccountService : IMemberAccountService
{
    private readonly IMemberDirectoryReader _memberDirectory;
    private readonly IMemberCredentialStore _credentialStore;
    private readonly IOrganizationRoleStore _roleStore;
    private readonly IDeviceSessionStore _sessionStore;
    private readonly ISessionRealtimeControl _realtimeControl;
    private readonly IStorageObjectStore _storageStore;
    private readonly TimeProvider _timeProvider;
    private readonly IPushDeviceRegistry _pushDevices;
    private readonly IOrganizationStore _organizations;

    /// <summary>Initializes a new <see cref="MemberAccountService"/>.</summary>
    public MemberAccountService(
        IMemberDirectoryReader memberDirectory,
        IMemberCredentialStore credentialStore,
        IOrganizationRoleStore roleStore,
        IDeviceSessionStore sessionStore,
        ISessionRealtimeControl realtimeControl,
        TimeProvider timeProvider,
        IStorageObjectStore storageStore,
        IPushDeviceRegistry pushDevices,
        IOrganizationStore organizations)
    {
        ArgumentNullException.ThrowIfNull(organizations);
        ArgumentNullException.ThrowIfNull(memberDirectory);
        ArgumentNullException.ThrowIfNull(credentialStore);
        ArgumentNullException.ThrowIfNull(roleStore);
        ArgumentNullException.ThrowIfNull(sessionStore);
        ArgumentNullException.ThrowIfNull(realtimeControl);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(storageStore);
        ArgumentNullException.ThrowIfNull(pushDevices);

        _organizations = organizations;
        _pushDevices = pushDevices;
        _memberDirectory = memberDirectory;
        _credentialStore = credentialStore;
        _roleStore = roleStore;
        _sessionStore = sessionStore;
        _realtimeControl = realtimeControl;
        _timeProvider = timeProvider;
        _storageStore = storageStore;
    }

    /// <inheritdoc />
    public async Task<ProvisionMemberOutcome> ProvisionMemberAsync(
        RequestContext context,
        ProvisionMemberCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (!context.Permissions.HasPermission(Permissions.OrganizationMemberCreate))
        {
            return new ProvisionMemberOutcome(OpStatus.Forbidden, default);
        }

        if (!EmailAddressNormalizer.TryNormalize(command.Email, out string normalizedEmail)
            || !IdentityValidationPolicy.TryNormalizeDisplayName(command.DisplayName, out string displayName))
        {
            return new ProvisionMemberOutcome(OpStatus.Invalid, default);
        }

        SignInRules rules = await this.ReadRulesAsync(context.OrganizationId, ct).ConfigureAwait(false);
        if (!rules.AllowsPassword(command.InitialPassword))
        {
            return new ProvisionMemberOutcome(OpStatus.Invalid, default, rules.LengthNeededFor(command.InitialPassword));
        }

        MemberRecord? duplicate = await _memberDirectory
            .FindMemberByEmailAsync(context.OrganizationId, normalizedEmail, ct)
            .ConfigureAwait(false);
        if (duplicate is not null)
        {
            return new ProvisionMemberOutcome(OpStatus.Conflict, default);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        await _roleStore
            .EnsureSystemRolesSeededAsync(context.OrganizationId, SystemRoleCatalog.CreateSystemRoles(context.OrganizationId, now), ct)
            .ConfigureAwait(false);

        // Hashed once, and only for a request that is allowed, however often the roles are decided again.
        string? passwordHash = null;
        MemberId memberId = MemberId.NewVersion7();

        return await RoleCatalogDecision.WriteAsync(
            _roleStore,
            context.OrganizationId,
            DecideAndCreateAsync,
            new ProvisionMemberOutcome(OpStatus.Stale, default),
            ct).ConfigureAwait(false);

        async Task<(bool CatalogChanged, ProvisionMemberOutcome Result)> DecideAndCreateAsync(
            IReadOnlyList<OrganizationRoleDefinition> catalog,
            RoleCatalogStamp stamp)
        {
            IReadOnlyList<string> requestedSlugs = command.RoleSlugs.Count == 0
                ? [SystemRoleCatalog.MemberSlug]
                : command.RoleSlugs;

            IReadOnlyList<DateTimeOffset?>? requestedExpires = command.RoleSlugs.Count == 0
                ? null
                : command.RoleExpiresAtUtc;

            AssignableRolesResolution resolution =
                RoleAuthorizationPolicy.ResolveAssignableRoles(context.Permissions, catalog, requestedSlugs, requestedExpires, now);

            if (resolution.Status != OpStatus.Ok)
            {
                return (false, new ProvisionMemberOutcome(resolution.Status, default));
            }

            EffectivePermissionSet effective = resolution.Effective;

            MemberRecord member = new()
            {
                OrganizationId = context.OrganizationId,
                Id = memberId,
                DisplayName = displayName,
                EmailNormalized = normalizedEmail,
                PasswordHash = passwordHash ??= Pbkdf2.Encoded.Hash(command.InitialPassword),
                MustChangePassword = command.MustChangePassword,
                PermissionEpoch = 1,
                Role = effective.ToSummaryRole(),
                Capabilities = effective.ToSummaryCapabilities(),
                Status = MemberStatus.Active,
                CreatedAt = now,
            };

            AuditLogEntry audit = AuditLogEntry.Create(
                context.OrganizationId,
                context.MemberId,
                AuditAction.MemberProvisioned,
                now,
                targetMemberId: memberId);

            bool created = await _credentialStore
                .TryCreateMemberWithDecidedRolesAsync(context.OrganizationId, member, resolution.Assignments, audit, stamp, ct)
                .ConfigureAwait(false);

            return (!created, new ProvisionMemberOutcome(OpStatus.Ok, memberId));
        }
    }

    /// <inheritdoc />
    public async Task<PasswordWriteOutcome> ChangeOwnPasswordAsync(
        RequestContext context,
        ChangeOwnPasswordCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        MemberRecord? member = await _memberDirectory
            .GetMemberAsync(context.OrganizationId, context.MemberId, ct)
            .ConfigureAwait(false);

        // Whatever the roles of the member grant, a temporary password can be changed.
        if (member is not { MustChangePassword: true } && !context.Permissions.HasPermission(Permissions.PasswordChangeOwn))
        {
            return OpStatus.Forbidden;
        }

        SignInRules rules = await this.ReadRulesAsync(context.OrganizationId, ct).ConfigureAwait(false);
        if (!rules.AllowsPassword(command.NewPassword))
        {
            return new PasswordWriteOutcome(OpStatus.Invalid, rules.LengthNeededFor(command.NewPassword));
        }

        if (member is null || !AccountAccessPolicy.CanActAsSelf(member.Status))
        {
            return OpStatus.NotFound;
        }

        if (!string.IsNullOrWhiteSpace(member.PasswordHash)
            && (string.IsNullOrEmpty(command.CurrentPassword)
                || !Pbkdf2.Encoded.Verify(command.CurrentPassword, member.PasswordHash)))
        {
            return OpStatus.Forbidden;
        }

        // The temporary password was given out by someone else: keeping it is not a change.
        if (member.MustChangePassword
            && !string.IsNullOrWhiteSpace(member.PasswordHash)
            && Pbkdf2.Encoded.Verify(command.NewPassword, member.PasswordHash))
        {
            return new PasswordWriteOutcome(OpStatus.Invalid, 0);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        string newHash = Pbkdf2.Encoded.Hash(command.NewPassword);
        AuditLogEntry audit = AuditLogEntry.Create(
            context.OrganizationId,
            context.MemberId,
            AuditAction.PasswordChanged,
            now,
            targetMemberId: context.MemberId);

        DeviceSessionId? keptSessionId = command.RevokeOtherSessions && !context.DeviceSessionId.IsEmpty
            ? context.DeviceSessionId
            : null;

        // The member can change while the new password is hashed. The write then refuses and nothing is changed.
        IReadOnlyList<DeviceSessionId>? revokedSessions = await _sessionStore
            .ChangeOwnPasswordAsync(context.OrganizationId, member, newHash, keptSessionId, SessionRevokeReason.AdminRevoked, now, audit, ct)
            .ConfigureAwait(false);
        if (revokedSessions is null)
        {
            return OpStatus.Conflict;
        }

        // The write has committed. A later step that fails or is cancelled must not fail the change: the caller would stay
        // held, and a retry would be told that the current password is wrong. Connections end first, so a failing push
        // registry leaves none open.
        for (int i = 0; i < revokedSessions.Count; i++)
        {
            DeviceSessionId revoked = revokedSessions[i];
            await AttemptAfterCommitAsync(() => _realtimeControl.DisconnectDeviceSessionAsync(
                context.OrganizationId,
                context.MemberId,
                revoked,
                SessionRevokeReason.AdminRevoked,
                CancellationToken.None)).ConfigureAwait(false);
        }

        if (revokedSessions.Count > 0)
        {
            await AttemptAfterCommitAsync(() => _pushDevices.InvalidateDevicesForSessionsAsync(
                context.OrganizationId,
                revokedSessions,
                CancellationToken.None)).ConfigureAwait(false);
        }

        return OpStatus.Ok;
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "The password is changed; a failed clean-up of the revoked sessions cannot take that back.")]
    private static async Task AttemptAfterCommitAsync(Func<Task> step)
    {
        try
        {
            await step().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The sessions are revoked in the store: none of them can authenticate again.
        }
    }

    private async Task<SignInRules> ReadRulesAsync(OrganizationId organizationId, CancellationToken ct)
    {
        OrganizationRecord? organization = await _organizations.GetOrganizationAsync(organizationId, ct).ConfigureAwait(false);
        return organization?.SignInRules ?? SignInRules.Default;
    }

    /// <inheritdoc />
    public async Task<MemberSearchOutcome> SearchOrganizationMembersAsync(
        RequestContext context,
        string text,
        int pageSize,
        MemberSearchCursor? after,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (context.OrganizationId.IsEmpty || context.MemberId.IsEmpty)
        {
            return new MemberSearchOutcome(OpStatus.Unauthorized, [], null);
        }

        if (!context.Permissions.HasPermission(Permissions.OrganizationMemberRead))
        {
            return new MemberSearchOutcome(OpStatus.Forbidden, [], null);
        }

        // A cursor is both fields or neither: a name without the member it belongs to is no place in the order.
        if (pageSize < 1
            || pageSize > SearchOrganizationMembers.MaxPageSize
            || (after is { } cursor && cursor.MemberId.IsEmpty))
        {
            return new MemberSearchOutcome(OpStatus.Invalid, [], null);
        }

        // One row more than asked says whether another page follows.
        IReadOnlyList<MemberSearchRow> rows = await _memberDirectory
            .SearchActiveMembersAsync(context.OrganizationId, text.Trim(), after, pageSize + 1, ct)
            .ConfigureAwait(false);

        bool hasMore = rows.Count > pageSize;
        int count = hasMore ? pageSize : rows.Count;
        MemberRecord[] members = new MemberRecord[count];
        for (int i = 0; i < count; i++)
        {
            members[i] = rows[i].Member;
        }

        MemberSearchCursor? next = hasMore
            ? new MemberSearchCursor(rows[count - 1].SortName, rows[count - 1].Member.Id)
            : null;
        return new MemberSearchOutcome(OpStatus.Ok, members, next);
    }

    /// <inheritdoc />
    public async Task<MemberProfileOutcome> GetMemberProfileAsync(
        RequestContext context,
        MemberId? targetMemberId,
        CancellationToken ct = default)
    {
        if (context.OrganizationId.IsEmpty || context.MemberId.IsEmpty)
        {
            return new MemberProfileOutcome { Status = OpStatus.Unauthorized };
        }

        MemberId effectiveTarget = targetMemberId is { IsEmpty: false } id ? id : context.MemberId;
        MemberRecord? member = await _memberDirectory
            .GetMemberAsync(context.OrganizationId, effectiveTarget, ct)
            .ConfigureAwait(false);

        if (member is null)
        {
            return new MemberProfileOutcome { Status = OpStatus.NotFound };
        }

        return new MemberProfileOutcome
        {
            Status = OpStatus.Ok,
            Member = member,
        };
    }

    /// <inheritdoc />
    public async Task<MemberProfileOutcome> UpdateOwnProfileAsync(
        RequestContext context,
        UpdateOwnProfileCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (context.OrganizationId.IsEmpty || context.MemberId.IsEmpty)
        {
            return new MemberProfileOutcome { Status = OpStatus.Unauthorized };
        }

        if (!IdentityValidationPolicy.TryNormalizeDisplayName(command.DisplayName, out string displayName)
            || !Enum.IsDefined(command.Gender)
            || !IdentityValidationPolicy.IsValidBirthday(command.BirthDay, command.BirthMonth, command.BirthYear)
            || !IdentityValidationPolicy.TryNormalizeProfileDetails(command.BioDescription, command.PhoneNumber, out string bio, out string phone))
        {
            return new MemberProfileOutcome { Status = OpStatus.Invalid };
        }

        MemberRecord? current = await _memberDirectory
            .GetMemberAsync(context.OrganizationId, context.MemberId, ct)
            .ConfigureAwait(false);
        if (current is null || !AccountAccessPolicy.CanActAsSelf(current.Status))
        {
            return new MemberProfileOutcome { Status = OpStatus.Forbidden };
        }

        if (command.AvatarObjectId is { IsEmpty: false } avatarId)
        {
            StorageObjectRecord? avatarObj = await _storageStore
                .GetObjectAsync(context.OrganizationId, avatarId, ct)
                .ConfigureAwait(false);
            if (avatarObj?.Purpose == StorageObjectPurpose.OmniMedia
                || !StorageDomainPolicy.IsValidCommittedObject(avatarObj, StorageObjectPurpose.UserAvatar))
            {
                return new MemberProfileOutcome { Status = OpStatus.Invalid };
            }
        }

        if (command.CoverObjectId is { IsEmpty: false } coverId)
        {
            StorageObjectRecord? coverObj = await _storageStore
                .GetObjectAsync(context.OrganizationId, coverId, ct)
                .ConfigureAwait(false);
            if (coverObj?.Purpose == StorageObjectPurpose.OmniMedia
                || !StorageDomainPolicy.IsValidCommittedObject(coverObj, StorageObjectPurpose.UserCover))
            {
                return new MemberProfileOutcome { Status = OpStatus.Invalid };
            }
        }

        MemberRecord updated = current with
        {
            DisplayName = displayName,
            BioDescription = bio,
            Gender = command.Gender,
            BirthDay = command.BirthDay,
            BirthMonth = command.BirthMonth,
            BirthYear = command.BirthYear,
            PhoneNumber = phone,
            AvatarObjectId = command.AvatarObjectId is { IsEmpty: false } av ? av : null,
            CoverObjectId = command.CoverObjectId is { IsEmpty: false } cv ? cv : null,
        };

        (OpStatus status, MemberRecord? saved) = await _credentialStore
            .UpdateMemberProfileAsync(context.OrganizationId, updated, ct)
            .ConfigureAwait(false);

        return new MemberProfileOutcome { Status = status, Member = saved };
    }
}

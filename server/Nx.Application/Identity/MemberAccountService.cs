// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Codec.Security.Hashing;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Realtime;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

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
    private readonly TimeProvider _timeProvider;

    /// <summary>Initializes a new <see cref="MemberAccountService"/>.</summary>
    public MemberAccountService(
        IMemberDirectoryReader memberDirectory,
        IMemberCredentialStore credentialStore,
        IOrganizationRoleStore roleStore,
        IDeviceSessionStore sessionStore,
        ISessionRealtimeControl realtimeControl,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(memberDirectory);
        ArgumentNullException.ThrowIfNull(credentialStore);
        ArgumentNullException.ThrowIfNull(roleStore);
        ArgumentNullException.ThrowIfNull(sessionStore);
        ArgumentNullException.ThrowIfNull(realtimeControl);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _memberDirectory = memberDirectory;
        _credentialStore = credentialStore;
        _roleStore = roleStore;
        _sessionStore = sessionStore;
        _realtimeControl = realtimeControl;
        _timeProvider = timeProvider;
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
            || !IdentityValidationPolicy.TryNormalizeDisplayName(command.DisplayName, out string displayName)
            || !IdentityValidationPolicy.IsValidPassword(command.InitialPassword))
        {
            return new ProvisionMemberOutcome(OpStatus.Invalid, default);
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

        IReadOnlyList<OrganizationRoleDefinition> catalog = await _roleStore
            .ListOrganizationRolesAsync(context.OrganizationId, ct)
            .ConfigureAwait(false);

        IReadOnlyList<string> requestedSlugs = command.RoleSlugs.Count == 0
            ? [SystemRoleCatalog.MemberSlug]
            : command.RoleSlugs;

        IReadOnlyList<DateTimeOffset?>? requestedExpires = command.RoleSlugs.Count == 0
            ? null
            : command.RoleExpiresAtUtc;

        (OpStatus resolveStatus, List<MemberRoleAssignment> assignments, List<MemberAssignedRole> assignedRoles) =
            RoleAuthorizationPolicy.ResolveAssignableRoles(context.Permissions, catalog, requestedSlugs, requestedExpires, now);

        if (resolveStatus != OpStatus.Ok)
        {
            return new ProvisionMemberOutcome(resolveStatus, default);
        }

        EffectivePermissionSet effective = EffectivePermissionSet.FromAssignedRoles(assignedRoles, catalog, now);

        MemberId memberId = MemberId.NewVersion7();
        MemberRecord member = new()
        {
            OrganizationId = context.OrganizationId,
            Id = memberId,
            DisplayName = displayName,
            EmailNormalized = normalizedEmail,
            PasswordHash = Pbkdf2.Encoded.Hash(command.InitialPassword),
            MustChangePassword = command.MustChangePassword,
            PermissionEpoch = 1,
            Role = effective.ToSummaryRole(),
            Capabilities = effective.ToSummaryCapabilities(),
            Status = MemberStatus.Active,
            CreatedAt = now,
        };

        AuditLogEntry audit = new()
        {
            OrganizationId = context.OrganizationId,
            Id = Guid.CreateVersion7(),
            ActorMemberId = context.MemberId,
            TargetMemberId = memberId,
            Action = AuditActionKind.MemberProvisioned,
            CreatedAt = now,
        };

        await _credentialStore
            .CreateProvisionedMemberAsync(context.OrganizationId, member, assignments, audit, ct)
            .ConfigureAwait(false);

        return new ProvisionMemberOutcome(OpStatus.Ok, memberId);
    }

    /// <inheritdoc />
    public async Task<OpStatus> ChangeOwnPasswordAsync(
        RequestContext context,
        ChangeOwnPasswordCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (!context.Permissions.HasPermission(Permissions.PasswordChangeOwn))
        {
            return OpStatus.Forbidden;
        }

        if (!IdentityValidationPolicy.IsValidPassword(command.NewPassword))
        {
            return OpStatus.Invalid;
        }

        MemberRecord? member = await _memberDirectory
            .GetMemberAsync(context.OrganizationId, context.MemberId, ct)
            .ConfigureAwait(false);
        if (member is null || member.Status != MemberStatus.Active)
        {
            return OpStatus.NotFound;
        }

        if (!string.IsNullOrWhiteSpace(member.PasswordHash)
            && (string.IsNullOrEmpty(command.CurrentPassword)
                || !Pbkdf2.Encoded.Verify(command.CurrentPassword, member.PasswordHash)))
        {
            return OpStatus.Forbidden;
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        string newHash = Pbkdf2.Encoded.Hash(command.NewPassword);
        AuditLogEntry audit = new()
        {
            OrganizationId = context.OrganizationId,
            Id = Guid.CreateVersion7(),
            ActorMemberId = context.MemberId,
            TargetMemberId = context.MemberId,
            Action = AuditActionKind.PasswordChanged,
            CreatedAt = now,
        };

        await _credentialStore
            .UpdateMemberPasswordAsync(context.OrganizationId, context.MemberId, newHash, mustChangePassword: false, audit, ct)
            .ConfigureAwait(false);

        if (command.RevokeOtherSessions && !context.DeviceSessionId.IsEmpty)
        {
            IReadOnlyList<DeviceSessionId> revokedSessions = await _sessionStore
                .RevokeOtherMemberSessionsAsync(
                    context.OrganizationId,
                    context.MemberId,
                    context.DeviceSessionId,
                    SessionRevokeReason.AdminRevoked,
                    now,
                    ct)
                .ConfigureAwait(false);

            for (int i = 0; i < revokedSessions.Count; i++)
            {
                await _realtimeControl
                    .DisconnectDeviceSessionAsync(
                        context.OrganizationId,
                        context.MemberId,
                        revokedSessions[i],
                        SessionRevokeReason.AdminRevoked,
                        ct)
                    .ConfigureAwait(false);
            }
        }

        return OpStatus.Ok;
    }
}

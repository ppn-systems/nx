// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Codec.Security.Hashing;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.Members;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Identity;
using Nx.Application.Identity.Roles;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Identity.Sessions;

namespace Nx.Application.Identity.Members;

/// <summary>
/// What making an account takes, whoever asks for it: the checks of e-mail, name and password, the system roles, the role
/// decision and the password hash. The caller has checked who may ask, and says how the account is written.
/// </summary>
public sealed class MemberProvisioning
{
    private readonly IMemberDirectoryReader _memberDirectory;
    private readonly IOrganizationRoleStore _roleStore;
    private readonly IOrganizationStore _organizations;
    private readonly TimeProvider _timeProvider;

    /// <summary>Initializes a new <see cref="MemberProvisioning"/>.</summary>
    public MemberProvisioning(
        IMemberDirectoryReader memberDirectory,
        IOrganizationRoleStore roleStore,
        IOrganizationStore organizations,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(memberDirectory);
        ArgumentNullException.ThrowIfNull(roleStore);
        ArgumentNullException.ThrowIfNull(organizations);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _memberDirectory = memberDirectory;
        _roleStore = roleStore;
        _organizations = organizations;
        _timeProvider = timeProvider;
    }

    /// <summary>
    /// Decides the account of <paramref name="command"/> and hands it to <paramref name="write"/>, which answers null when
    /// the role catalog is no longer the one decided on.
    /// </summary>
    internal async Task<ProvisionMemberOutcome> CreateAsync(
        RequestContext context,
        ProvisionMemberCommand command,
        Func<MemberRecord, IReadOnlyList<MemberRoleAssignment>, AuditLogEntry, RoleCatalogStamp, Task<OpStatus?>> write,
        CancellationToken ct)
    {
        if (!EmailAddressNormalizer.TryNormalize(command.Email, out string normalizedEmail)
            || !IdentityValidationPolicy.TryNormalizeDisplayName(command.DisplayName, out string displayName))
        {
            return new ProvisionMemberOutcome(OpStatus.Invalid, default);
        }

        OrganizationRecord? organization = await _organizations.GetOrganizationAsync(context.OrganizationId, ct).ConfigureAwait(false);
        SignInRules rules = organization?.SignInRules ?? SignInRules.Default;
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

            OpStatus? written = await write(member, resolution.Assignments, audit, stamp).ConfigureAwait(false);
            return written is { } status
                ? (false, new ProvisionMemberOutcome(status, status == OpStatus.Ok ? memberId : default))
                : (true, new ProvisionMemberOutcome(OpStatus.Ok, default));
        }
    }
}

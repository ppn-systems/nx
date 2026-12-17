// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Identifiers;
using Nx.Abstractions.Identity;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Security;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Application.Identity;

/// <summary>
/// Idempotent first-run server bootstrap creating an <see cref="OrganizationRecord"/>,
/// seeding its 8 built-in RBAC system roles, and creating its initial <c>owner</c> account.
/// </summary>
public sealed class ServerBootstrapService : IServerBootstrapService
{
    private readonly IIdentityStore _store;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IIdGenerator _ids;
    private readonly TimeProvider _timeProvider;

    /// <summary>Initializes a new <see cref="ServerBootstrapService"/>.</summary>
    public ServerBootstrapService(
        IIdentityStore store,
        IPasswordHasher passwordHasher,
        IIdGenerator ids,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(passwordHasher);
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _store = store;
        _passwordHasher = passwordHasher;
        _ids = ids;
        _timeProvider = timeProvider;
    }

    /// <summary>
    /// Ensures the organization, system RBAC roles, and initial owner account exist idempotently.
    /// </summary>
    public async Task<(OrganizationId OrganizationId, MemberId OwnerMemberId)> BootstrapAsync(
        BootstrapOrganizationCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        string slug = OrganizationRbacService.NormalizeSlug(command.OrganizationSlug);
        if (slug.Length == 0 || string.IsNullOrWhiteSpace(command.OrganizationName))
        {
            throw new ArgumentException("OrganizationSlug and OrganizationName are required.", nameof(command));
        }

        if (!EmailAddressNormalizer.TryNormalize(command.OwnerEmail, out string normalizedEmail))
        {
            throw new ArgumentException("OwnerEmail is invalid.", nameof(command));
        }

        if (string.IsNullOrWhiteSpace(command.OwnerPassword) || command.OwnerPassword.Length < 8)
        {
            throw new ArgumentException("OwnerPassword must be at least 8 characters.", nameof(command));
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        OrganizationRecord? existingOrg = await _store.GetOrganizationBySlugAsync(slug, ct).ConfigureAwait(false);

        OrganizationRecord organization;
        if (existingOrg is null)
        {
            organization = new OrganizationRecord
            {
                Id = new OrganizationId(_ids.NewId()),
                Slug = slug,
                Name = command.OrganizationName.Trim(),
                Status = OrganizationStatus.Active,
                PermissionEpoch = 1,
                AllowedGoogleDomains = command.AllowedGoogleDomains,
                AllowedEntraTenants = command.AllowedEntraTenants,
                AllowConsumerGoogle = false,
                CreatedAt = now,
            };

            await _store.UpsertOrganizationAsync(organization, ct).ConfigureAwait(false);
        }
        else
        {
            organization = existingOrg;
        }

        IReadOnlyList<OrganizationRoleDefinition> systemRoles = SystemRoleCatalog.CreateSystemRoles(organization.Id, now);
        await _store.EnsureSystemRolesSeededAsync(organization.Id, systemRoles, ct).ConfigureAwait(false);

        MemberRecord? existingOwner = await _store
            .FindMemberByEmailAsync(organization.Id, normalizedEmail, ct)
            .ConfigureAwait(false);

        if (existingOwner is not null)
        {
            return (organization.Id, existingOwner.Id);
        }

        RoleId ownerRoleId = SystemRoleCatalog.DeriveDeterministicRoleId(organization.Id, SystemRoleCatalog.OwnerSlug);
        MemberId ownerMemberId = new(_ids.NewId());

        MemberRecord owner = new()
        {
            OrganizationId = organization.Id,
            Id = ownerMemberId,
            DisplayName = string.IsNullOrWhiteSpace(command.OwnerDisplayName) ? "Owner" : command.OwnerDisplayName.Trim(),
            EmailNormalized = normalizedEmail,
            PasswordHash = _passwordHasher.HashPassword(command.OwnerPassword),
            MustChangePassword = false,
            PermissionEpoch = 1,
            Role = OrganizationRole.Owner,
            Capabilities = OrganizationCapabilities.None,
            Status = MemberStatus.Active,
            CreatedAt = now,
        };

        AuditLogEntry audit = new()
        {
            OrganizationId = organization.Id,
            Id = _ids.NewId(),
            ActorMemberId = ownerMemberId,
            TargetMemberId = ownerMemberId,
            Action = AuditActionKind.OrganizationBootstrapped,
            CreatedAt = now,
        };

        await _store
            .CreateProvisionedMemberAsync(
                organization.Id,
                owner,
                [new MemberRoleAssignment(ownerRoleId, null)],
                optionalInvite: null,
                audit,
                ct)
            .ConfigureAwait(false);

        return (organization.Id, ownerMemberId);
    }
}

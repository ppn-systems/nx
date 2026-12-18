// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Codec.Security.Hashing;
using Nx.Abstractions.Identity;
using Nx.Abstractions.Persistence;
using Nx.Contracts.Identity;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Application.Identity;

/// <summary>
/// Idempotent first-run server bootstrap creating an <see cref="OrganizationRecord"/>,
/// seeding its 8 built-in RBAC system roles, and creating its initial <c>owner</c> account.
/// </summary>
public sealed class ServerBootstrapService
{
    private readonly IOrganizationStore _organizationStore;
    private readonly IMemberDirectoryReader _memberDirectory;
    private readonly IMemberCredentialStore _memberStore;
    private readonly IOrganizationRoleStore _roleStore;
    private readonly TimeProvider _timeProvider;

    /// <summary>Initializes a new <see cref="ServerBootstrapService"/> from a composite identity store.</summary>
    public ServerBootstrapService(IIdentityStore store, TimeProvider timeProvider)
        : this(
            store ?? throw new ArgumentNullException(nameof(store)),
            store,
            store,
            store,
            timeProvider)
    {
    }

    /// <summary>Initializes a new <see cref="ServerBootstrapService"/>.</summary>
    public ServerBootstrapService(
        IOrganizationStore organizationStore,
        IMemberDirectoryReader memberDirectory,
        IMemberCredentialStore memberStore,
        IOrganizationRoleStore roleStore,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(organizationStore);
        ArgumentNullException.ThrowIfNull(memberDirectory);
        ArgumentNullException.ThrowIfNull(memberStore);
        ArgumentNullException.ThrowIfNull(roleStore);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _organizationStore = organizationStore;
        _memberDirectory = memberDirectory;
        _memberStore = memberStore;
        _roleStore = roleStore;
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

        string slug = IdentityValidationPolicy.NormalizeSlug(command.OrganizationSlug);
        if (!IdentityValidationPolicy.IsValidSlug(slug) || string.IsNullOrWhiteSpace(command.OrganizationName))
        {
            throw new ArgumentException("OrganizationSlug and OrganizationName are required.", nameof(command));
        }

        if (!EmailAddressNormalizer.TryNormalize(command.OwnerEmail, out string normalizedEmail))
        {
            throw new ArgumentException("OwnerEmail is invalid.", nameof(command));
        }

        if (!IdentityValidationPolicy.IsValidPassword(command.OwnerPassword))
        {
            throw new ArgumentException("OwnerPassword must be at least 8 characters.", nameof(command));
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        OrganizationRecord? existingOrg = await _organizationStore.GetOrganizationBySlugAsync(slug, ct).ConfigureAwait(false);

        OrganizationRecord organization;
        if (existingOrg is null)
        {
            organization = new OrganizationRecord
            {
                Id = OrganizationId.NewVersion7(),
                Slug = slug,
                Name = command.OrganizationName.Trim(),
                Status = OrganizationStatus.Active,
                PermissionEpoch = 1,
                CreatedAt = now,
            };

            await _organizationStore.UpsertOrganizationAsync(organization, ct).ConfigureAwait(false);
        }
        else
        {
            organization = existingOrg;
        }

        IReadOnlyList<OrganizationRoleDefinition> systemRoles = SystemRoleCatalog.CreateSystemRoles(organization.Id, now);
        await _roleStore.EnsureSystemRolesSeededAsync(organization.Id, systemRoles, ct).ConfigureAwait(false);

        MemberRecord? existingOwner = await _memberDirectory
            .FindMemberByEmailAsync(organization.Id, normalizedEmail, ct)
            .ConfigureAwait(false);

        if (existingOwner is not null)
        {
            return (organization.Id, existingOwner.Id);
        }

        RoleId ownerRoleId = SystemRoleCatalog.DeriveDeterministicRoleId(organization.Id, SystemRoleCatalog.OwnerSlug);
        MemberId ownerMemberId = MemberId.NewVersion7();

        MemberRecord owner = new()
        {
            OrganizationId = organization.Id,
            Id = ownerMemberId,
            DisplayName = string.IsNullOrWhiteSpace(command.OwnerDisplayName) ? "Owner" : command.OwnerDisplayName.Trim(),
            EmailNormalized = normalizedEmail,
            PasswordHash = Pbkdf2.Encoded.Hash(command.OwnerPassword),
            MustChangePassword = false,
            PermissionEpoch = 1,
            Role = OrganizationRole.Owner,
            Capabilities = OrganizationCapabilities.None,
            Status = MemberStatus.Active,
            CreatedAt = now,
        };

        AuditLogEntry audit = AuditLogEntry.Create(
            organization.Id,
            ownerMemberId,
            AuditActionKind.OrganizationBootstrapped,
            now,
            targetMemberId: ownerMemberId);

        await _memberStore
            .CreateProvisionedMemberAsync(
                organization.Id,
                owner,
                [new MemberRoleAssignment(ownerRoleId, null)],
                audit,
                ct)
            .ConfigureAwait(false);

        return (organization.Id, ownerMemberId);
    }
}

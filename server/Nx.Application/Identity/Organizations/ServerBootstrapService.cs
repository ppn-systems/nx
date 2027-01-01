// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Codec.Security.Hashing;
using Nx.Abstractions.Identity.Organizations;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Identity;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;

namespace Nx.Application.Identity.Organizations;

/// <summary>
/// Creates an <see cref="OrganizationRecord"/>, seeds its built-in RBAC system roles and creates its first
/// <c>owner</c> account. Runs at every start of the host, so an account is created only for an organization that never
/// had a member; adding an owner later is <see cref="AddOwnerAsync"/>, which an operator asks for explicitly.
/// </summary>
public sealed class ServerBootstrapService
{
    private readonly IOrganizationStore _organizationStore;
    private readonly IMemberDirectoryReader _memberDirectory;
    private readonly IMemberCredentialStore _memberStore;
    private readonly IOrganizationRoleStore _roleStore;
    private readonly TimeProvider _timeProvider;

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
    /// Ensures the organization and its system RBAC roles exist, and creates the owner account while the organization
    /// has never had a member. Idempotent, also across hosts starting together and after a start that was cut off.
    /// </summary>
    /// <returns>
    /// The organization, and the identifier of the member holding the owner email; <see langword="default"/> when the
    /// organization already has members and none has that email.
    /// </returns>
    public async Task<(OrganizationId OrganizationId, MemberId OwnerMemberId)> BootstrapAsync(
        BootstrapOrganizationCommand command,
        CancellationToken ct = default)
    {
        (string slug, string normalizedEmail) = Validate(command);

        DateTimeOffset now = _timeProvider.GetUtcNow();
        OrganizationRecord organization = await this.GetOrCreateOrganizationAsync(slug, command.OrganizationName, now, ct).ConfigureAwait(false);
        await this.SeedSystemRolesAsync(organization.Id, now, ct).ConfigureAwait(false);

        if (!await _memberStore.HasAnyMemberAsync(organization.Id, ct).ConfigureAwait(false))
        {
            MemberRecord owner = CreateOwner(organization.Id, command, normalizedEmail, now);
            AuditLogEntry audit = CreateAudit(owner, now, detailJson: null);
            if (await _memberStore
                .TryCreateFirstMemberAsync(organization.Id, owner, OwnerAssignment(organization.Id), audit, ct)
                .ConfigureAwait(false))
            {
                return (organization.Id, owner.Id);
            }
        }

        MemberRecord? existing = await _memberDirectory
            .FindMemberByEmailAsync(organization.Id, normalizedEmail, ct)
            .ConfigureAwait(false);
        return (organization.Id, existing?.Id ?? default);
    }

    /// <summary>
    /// Adds an owner account to an organization that exists, whether or not it has members. Never creates an
    /// organization.
    /// </summary>
    public async Task<AddOwnerOutcome> AddOwnerAsync(BootstrapOrganizationCommand command, CancellationToken ct = default)
    {
        (string slug, string normalizedEmail) = Validate(command);

        OrganizationRecord? organization = await _organizationStore.GetOrganizationBySlugAsync(slug, ct).ConfigureAwait(false);
        if (organization is null)
        {
            return AddOwnerOutcome.UnknownOrganization;
        }

        if (await _memberDirectory.FindMemberByEmailAsync(organization.Id, normalizedEmail, ct).ConfigureAwait(false) is not null)
        {
            return AddOwnerOutcome.EmailTaken;
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        await this.SeedSystemRolesAsync(organization.Id, now, ct).ConfigureAwait(false);

        MemberRecord owner = CreateOwner(organization.Id, command, normalizedEmail, now);
        AuditLogEntry audit = CreateAudit(owner, now, AuditDetail.OwnerAddedByOperator());
        await _memberStore
            .CreateProvisionedMemberAsync(organization.Id, owner, OwnerAssignment(organization.Id), audit, ct)
            .ConfigureAwait(false);
        return AddOwnerOutcome.Added;
    }

    /// <summary>
    /// Re-syncs the system RBAC roles of the organization with slug <paramref name="organizationSlug"/>, if it exists.
    /// A start without the owner values does this, so removing them does not stop role upgrades.
    /// </summary>
    public async Task SyncSystemRolesAsync(string organizationSlug, CancellationToken ct = default)
    {
        string slug = IdentityValidationPolicy.NormalizeSlug(organizationSlug);
        OrganizationRecord? organization = await _organizationStore.GetOrganizationBySlugAsync(slug, ct).ConfigureAwait(false);
        if (organization is not null)
        {
            await this.SeedSystemRolesAsync(organization.Id, _timeProvider.GetUtcNow(), ct).ConfigureAwait(false);
        }
    }

    private static (string Slug, string NormalizedEmail) Validate(BootstrapOrganizationCommand command)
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

        return (slug, normalizedEmail);
    }

    private async Task<OrganizationRecord> GetOrCreateOrganizationAsync(string slug, string name, DateTimeOffset now, CancellationToken ct)
    {
        OrganizationRecord? existing = await _organizationStore.GetOrganizationBySlugAsync(slug, ct).ConfigureAwait(false);
        if (existing is not null)
        {
            return existing;
        }

        await _organizationStore
            .UpsertOrganizationAsync(
                new OrganizationRecord
                {
                    Id = OrganizationId.NewVersion7(),
                    Slug = slug,
                    Name = name.Trim(),
                    Status = OrganizationStatus.Active,
                    PermissionEpoch = 1,
                    CreatedAt = now,
                },
                ct)
            .ConfigureAwait(false);

        // Read back: another host starting now may have created the organization first.
        return await _organizationStore.GetOrganizationBySlugAsync(slug, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The bootstrap organization was not stored.");
    }

    private Task SeedSystemRolesAsync(OrganizationId organizationId, DateTimeOffset now, CancellationToken ct)
        => _roleStore.EnsureSystemRolesSeededAsync(organizationId, SystemRoleCatalog.CreateSystemRoles(organizationId, now), ct);

    private static MemberRecord CreateOwner(
        OrganizationId organizationId,
        BootstrapOrganizationCommand command,
        string normalizedEmail,
        DateTimeOffset now)
        => new()
        {
            OrganizationId = organizationId,
            Id = MemberId.NewVersion7(),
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

    private static MemberRoleAssignment[] OwnerAssignment(OrganizationId organizationId)
        => [new MemberRoleAssignment(SystemRoleCatalog.DeriveDeterministicRoleId(organizationId, SystemRoleCatalog.OwnerSlug), null)];

    private static AuditLogEntry CreateAudit(MemberRecord owner, DateTimeOffset now, string? detailJson)
        => AuditLogEntry.Create(
            owner.OrganizationId,
            owner.Id,
            AuditAction.OrganizationBootstrapped,
            now,
            targetMemberId: owner.Id,
            detailJson: detailJson);
}

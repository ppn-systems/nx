// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.Roles;
using Nx.Application.Identity.Roles;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Roles;
using Xunit;

namespace Nx.Application.Tests.Identity.Roles;

/// <summary>A stored role may name a node that was removed since; it is read without it and can still be saved.</summary>
[Trait("Category", "Integration")]
public sealed class PostgresRemovedPermissionIntegrationTests : IAsyncLifetime
{
    private const string Stored =
        "SELECT array_to_string(permissions, ',') FROM organization_role WHERE organization_id = $1 AND slug = $2";

    private SendPathHarness _harness = null!;

    public async Task InitializeAsync() => _harness = await SendPathHarness.StartAsync().ConfigureAwait(false);

    public async Task DisposeAsync()
    {
        if (_harness is not null)
        {
            await _harness.DisposeAsync().ConfigureAwait(false);
        }
    }

    [Fact]
    public async Task ARoleStoredWithARemovedNode_IsReadWithoutIt_AndSavesAgain()
    {
        (OrganizationId organization, List<MemberId> members) = await _harness.SeedOrganizationAsync("removed", 1).ConfigureAwait(true);
        RoleChangeHarness.RecordingRealtime realtime = new();
        MemberPermissionResolver resolver = new(_harness.Identity.Roles, _harness.Identity.RoleBatch, _harness.Identity.Members, realtime, _harness.Time);
        OrganizationRbacService rbac = new(_harness.Identity.Roles, _harness.Identity.Members, resolver, realtime, _harness.Time);
        IReadOnlyList<OrganizationRoleDefinition> system = await rbac.ListRolesAsync(Context(organization, members[0], [])).ConfigureAwait(true);
        RequestContext owner = Context(organization, members[0], [system.Single(static r => r.Slug == SystemRoleCatalog.OwnerSlug)]);

        // Written past the service, as an earlier release stored it.
        _ = await _harness.Identity.Roles.UpsertOrganizationRoleAsync(
            organization,
            new OrganizationRoleDefinition
            {
                Id = RoleId.NewVersion7(),
                OrganizationId = organization,
                Slug = "support",
                DisplayName = "Support",
                Priority = 50,
                AuthorityTier = PermissionLevel.USER,
                Permissions = [Permissions.ChatMessagePost, "organization.member.invite", "chat.room.*", "chat.room.manage_settings", "organization.member.*"],
                CreatedAt = _harness.Now,
            },
            AuditLogEntry.Create(organization, null, AuditAction.CustomRoleUpserted, _harness.Now),
            null).ConfigureAwait(true);
        Assert.Contains("organization.member.invite", await this.StoredAsync(organization).ConfigureAwait(true), StringComparison.Ordinal);

        OrganizationRoleDefinition read = (await rbac.ListRolesAsync(owner).ConfigureAwait(true)).Single(static r => r.Slug == "support");
        Assert.Equal([Permissions.ChatMessagePost, "chat.room.*", "organization.member.*"], read.Permissions);

        UpsertOrganizationRoleOutcome outcome = await rbac.UpsertOrganizationRoleAsync(
            owner,
            new UpsertOrganizationRoleCommand
            {
                Slug = read.Slug,
                DisplayName = "Renamed",
                Priority = read.Priority,
                Permissions = read.Permissions,
                Inherits = read.Inherits,
                BaseRevision = read.Revision,
            }).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, outcome.Status);
        Assert.Equal(
            $"{Permissions.ChatMessagePost},chat.room.*,organization.member.*",
            await this.StoredAsync(organization).ConfigureAwait(true));
    }

    private Task<string> StoredAsync(OrganizationId organization)
        => _harness.AdminScalarAsync<string>(Stored, organization.Value, "support");

    private static RequestContext Context(OrganizationId organization, MemberId member, OrganizationRoleDefinition[] roles)
        => new(
            organization,
            member,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Member,
            OrganizationCapabilities.None,
            EffectivePermissionSet.FromDefinitions(roles),
            1,
            1UL,
            CancellationToken.None);
}

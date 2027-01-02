// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Application.Access;
using Nx.Application.Omnichannel;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Omnichannel;
using Xunit;

namespace Nx.Application.Tests.Omnichannel;

/// <summary>The decision table of the check that reads the caller, through both entry points.</summary>
public sealed class OmnichannelCallerGateTests
{
    private const string Permission = "omnichannel.conversation.read";

    private static readonly OrganizationId s_organization = new(Guid.Parse("01930000-0000-7000-8000-00000000e001"));
    private static readonly MemberId s_active = new(Guid.Parse("01930000-0000-7000-8000-00000000e101"));
    private static readonly MemberId s_inactive = new(Guid.Parse("01930000-0000-7000-8000-00000000e102"));
    private static readonly MemberId s_unknown = new(Guid.Parse("01930000-0000-7000-8000-00000000e103"));

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 20, 3, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryOmnichannelStore _store = new();

    [Fact]
    public Task Gate_ActiveCallerWithPermission_IsOk()
        => this.AssertAllAsync(s_organization, s_active, [Permission], OpStatus.Ok);

    [Fact]
    public Task Gate_ActiveCallerWithoutPermission_IsForbidden()
        => this.AssertAllAsync(s_organization, s_active, [], OpStatus.Forbidden);

    [Fact]
    public Task Gate_InactiveCaller_IsUnauthorized()
        => this.AssertAllAsync(s_organization, s_inactive, [Permission], OpStatus.Unauthorized);

    [Fact]
    public Task Gate_UnknownMember_IsUnauthorized()
        => this.AssertAllAsync(s_organization, s_unknown, [Permission], OpStatus.Unauthorized);

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public Task Gate_EmptyMemberOrOrganization_IsUnauthorized(bool emptyOrganization, bool emptyMember)
        => this.AssertAllAsync(
            emptyOrganization ? default : s_organization,
            emptyMember ? default : s_active,
            [Permission],
            OpStatus.Unauthorized);

    private async Task AssertAllAsync(OrganizationId organization, MemberId member, string[] permissions, OpStatus expected)
    {
        await this.SeedAsync(s_active, MemberStatus.Active).ConfigureAwait(true);
        await this.SeedAsync(s_inactive, MemberStatus.Disabled).ConfigureAwait(true);
        RequestContext context = Ctx(organization, member, permissions);

        CallerAccessGuard caller = new(_identity, _store);

        Assert.Equal(expected, await CallerAccess.RequireActivePermissionAsync(_identity, context, Permission, default).ConfigureAwait(true));
        Assert.Equal(expected, await caller.RequirePermissionAsync(context, Permission, default).ConfigureAwait(true));
    }

    [Theory]
    [InlineData(false, false, true, OpStatus.Ok)]
    [InlineData(false, false, false, OpStatus.Forbidden)]
    [InlineData(true, false, true, OpStatus.Unauthorized)]
    [InlineData(false, true, true, OpStatus.Unauthorized)]
    public void RequirePermission_AnswersFromTheSnapshot(bool emptyOrganization, bool emptyMember, bool holds, OpStatus expected)
    {
        RequestContext context = Ctx(
            emptyOrganization ? default : s_organization,
            emptyMember ? default : s_active,
            holds ? [Permission] : []);

        Assert.Equal(expected, CallerAccess.RequirePermission(context, Permission));
    }

    private Task SeedAsync(MemberId member, MemberStatus status)
        => _identity.CreateProvisionedMemberAsync(
            s_organization,
            new MemberRecord
            {
                OrganizationId = s_organization,
                Id = member,
                DisplayName = "Member",
                EmailNormalized = $"{member.Value:N}@example.test",
                PasswordHash = "unused",
                Role = OrganizationRole.Member,
                Status = status,
                CreatedAt = _time.GetUtcNow(),
            },
            [],
            new AuditLogEntry
            {
                OrganizationId = s_organization,
                Id = Guid.CreateVersion7(),
                ActorMemberId = member,
                TargetMemberId = member,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = _time.GetUtcNow(),
            });

    private static RequestContext Ctx(OrganizationId organization, MemberId member, params string[] permissions)
        => new()
        {
            OrganizationId = organization,
            MemberId = member,
            ConnectionKey = 1,
            Permissions = EffectivePermissionSet.FromDefinitions(
            [
                new OrganizationRoleDefinition
                {
                    OrganizationId = organization,
                    Id = RoleId.NewVersion7(),
                    Slug = "test",
                    DisplayName = "Test",
                    Priority = 10,
                    AuthorityTier = PermissionLevel.USER,
                    IsSystem = false,
                    Permissions = [.. permissions],
                    Inherits = [],
                    CreatedAt = DateTimeOffset.UnixEpoch,
                },
            ]),
        };
}

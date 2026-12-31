// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using NSubstitute;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.Members;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Realtime;
using Nx.Application.Identity.Members;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Members.C2S;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Identity.Members;

/// <summary>Right, page bounds, cursor and paging of the member search.</summary>
public sealed class MemberSearchServiceTests
{
    private readonly InMemoryIdentityStore _store = new();
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();

    [Fact]
    public async Task WithoutTheMemberReadRight_IsForbidden_AndFindsNothing()
    {
        _ = await this.AddMemberAsync(_organization, "Anna").ConfigureAwait(true);

        MemberSearchOutcome outcome = await this.CreateService()
            .SearchOrganizationMembersAsync(this.Context(Permissions.SessionManageOwn), string.Empty, 10, null)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, outcome.Status);
        Assert.Empty(outcome.Members);
        Assert.Null(outcome.Next);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(SearchOrganizationMembers.MaxPageSize + 1)]
    public async Task PageSizeOutOfBounds_IsInvalid(int pageSize)
    {
        _ = await this.AddMemberAsync(_organization, "Anna").ConfigureAwait(true);

        MemberSearchOutcome outcome = await this.CreateService()
            .SearchOrganizationMembersAsync(this.Context(Permissions.OrganizationMemberRead), string.Empty, pageSize, null)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, outcome.Status);
        Assert.Empty(outcome.Members);
    }

    [Fact]
    public async Task CursorWithoutAMember_IsInvalid()
    {
        MemberSearchOutcome outcome = await this.CreateService()
            .SearchOrganizationMembersAsync(
                this.Context(Permissions.OrganizationMemberRead),
                string.Empty,
                10,
                new MemberSearchCursor("anna", new MemberId(Guid.Empty)))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, outcome.Status);
    }

    [Fact]
    public async Task Pages_SayWhetherThereIsMore_AndSkipOtherOrganizations()
    {
        MemberId first = await this.AddMemberAsync(_organization, "An").ConfigureAwait(true);
        MemberId second = await this.AddMemberAsync(_organization, "Ánh").ConfigureAwait(true);
        MemberId third = await this.AddMemberAsync(_organization, "Bình").ConfigureAwait(true);
        _ = await this.AddMemberAsync(OrganizationId.NewVersion7(), "An").ConfigureAwait(true);
        MemberAccountService service = this.CreateService();
        RequestContext context = this.Context(Permissions.OrganizationMemberRead);

        MemberSearchOutcome page = await service.SearchOrganizationMembersAsync(context, string.Empty, 2, null).ConfigureAwait(true);

        Assert.Equal([first, second], page.Members.Select(static m => m.Id));
        _ = Assert.NotNull(page.Next);

        MemberSearchOutcome last = await service.SearchOrganizationMembersAsync(context, string.Empty, 2, page.Next).ConfigureAwait(true);

        Assert.Equal(third, Assert.Single(last.Members).Id);
        Assert.Null(last.Next);
    }

    // The apps' name directory asks for one page; it has to hold as many names as the removed member list did.
    [Fact]
    public async Task OnePage_HoldsTwoHundredMembers()
    {
        for (int i = 0; i < 201; i++)
        {
            _ = await this.AddMemberAsync(_organization, "Member " + i.ToString("D4", System.Globalization.CultureInfo.InvariantCulture)).ConfigureAwait(true);
        }

        MemberSearchOutcome page = await this.CreateService()
            .SearchOrganizationMembersAsync(this.Context(Permissions.OrganizationMemberRead), string.Empty, 200, null)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, page.Status);
        Assert.Equal(200, page.Members.Count);
        _ = Assert.NotNull(page.Next);
    }

    private MemberAccountService CreateService()
        => new(_store, _store, _store, _store, Substitute.For<ISessionRealtimeControl>(), new FakeTimeProvider(), new InMemoryStorageObjectStore(), new InMemoryPushDeviceRegistry(), _store);

    private RequestContext Context(params string[] permissions)
        => new()
        {
            OrganizationId = _organization,
            MemberId = MemberId.NewVersion7(),
            ConnectionKey = 1,
            Permissions = EffectivePermissionSet.FromDefinitions(
            [
                new OrganizationRoleDefinition
                {
                    OrganizationId = _organization,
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

    private async Task<MemberId> AddMemberAsync(OrganizationId organization, string name)
    {
        MemberId id = MemberId.NewVersion7();
        List<MemberRoleAssignment> assignments = [];
        await _store.CreateProvisionedMemberAsync(
            organization,
            new MemberRecord
            {
                OrganizationId = organization,
                Id = id,
                DisplayName = name,
                EmailNormalized = id.Value.ToString("N") + "@x.vn",
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                PasswordHash = "hash",
                CreatedAt = DateTimeOffset.UnixEpoch,
            },
            assignments,
            AuditLogEntry.Create(organization, null, AuditAction.MemberProvisioned, DateTimeOffset.UnixEpoch, targetMemberId: id)).ConfigureAwait(false);
        return id;
    }
}

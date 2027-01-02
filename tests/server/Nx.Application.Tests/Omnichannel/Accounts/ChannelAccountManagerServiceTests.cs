// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Host.Composition;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Omnichannel;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Accounts;

public sealed class ChannelAccountManagerServiceTests
{
    private static readonly OrganizationId s_organizationA = new(Guid.Parse("01930000-0000-7000-8000-00000000e001"));
    private static readonly OrganizationId s_organizationB = new(Guid.Parse("01930000-0000-7000-8000-00000000f001"));
    private static readonly MemberId s_supervisor = new(Guid.Parse("01930000-0000-7000-8000-00000000e101"));
    private static readonly MemberId s_agent = new(Guid.Parse("01930000-0000-7000-8000-00000000e102"));
    private static readonly MemberId s_invited = new(Guid.Parse("01930000-0000-7000-8000-00000000e103"));
    private static readonly MemberId s_disabled = new(Guid.Parse("01930000-0000-7000-8000-00000000e104"));
    private static readonly MemberId s_inactiveSupervisor = new(Guid.Parse("01930000-0000-7000-8000-00000000e105"));
    private static readonly MemberId s_outsider = new(Guid.Parse("01930000-0000-7000-8000-00000000f101"));
    private static readonly Guid s_accountId = Guid.Parse("01930000-0000-7000-8000-00000000e201");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 3, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryOmnichannelStore _store = new();
    private readonly RecordingOmnichannelRealtimeNotifier _realtime = new();

    [Fact]
    public async Task Set_CallerWithoutManage_ReturnsForbidden()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);

        OpStatus status = await service
            .AccountManager.SetChannelAccountManagerAsync(Ctx(s_agent, Permissions.OmnichannelConversationRead), s_accountId, s_agent.Value)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, status);
        Assert.Null((await _store.GetChannelAccountAsync(s_organizationA, s_accountId).ConfigureAwait(true))!.ManagerMemberId);
    }

    [Fact]
    public async Task Set_InactiveCaller_ReturnsUnauthorized()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);

        OpStatus status = await service
            .AccountManager.SetChannelAccountManagerAsync(Ctx(s_inactiveSupervisor, Permissions.OmnichannelChannelAccountManage), s_accountId, s_agent.Value)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Unauthorized, status);
    }

    [Fact]
    public async Task Set_Supervisor_ActiveMember_ReturnsOkAndStoresManager()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);

        OpStatus status = await service.AccountManager.SetChannelAccountManagerAsync(Supervisor(), s_accountId, s_agent.Value).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal(s_agent, (await _store.GetChannelAccountAsync(s_organizationA, s_accountId).ConfigureAwait(true))!.ManagerMemberId);
    }

    [Fact]
    public async Task Set_EmptyAccountId_ReturnsInvalid()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, await service.AccountManager.SetChannelAccountManagerAsync(Supervisor(), Guid.Empty, s_agent.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task Set_UnknownAccount_ReturnsNotFound()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, await service.AccountManager.SetChannelAccountManagerAsync(Supervisor(), Guid.CreateVersion7(), s_agent.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task Set_MemberOfAnotherOrganization_ReturnsNotFound()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);

        OpStatus status = await service.AccountManager.SetChannelAccountManagerAsync(Supervisor(), s_accountId, s_outsider.Value).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, status);
        Assert.Null((await _store.GetChannelAccountAsync(s_organizationA, s_accountId).ConfigureAwait(true))!.ManagerMemberId);
    }

    [Fact]
    public async Task Set_InvitedOrDisabledMember_ReturnsInvalid()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, await service.AccountManager.SetChannelAccountManagerAsync(Supervisor(), s_accountId, s_invited.Value).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await service.AccountManager.SetChannelAccountManagerAsync(Supervisor(), s_accountId, s_disabled.Value).ConfigureAwait(true));
        Assert.Null((await _store.GetChannelAccountAsync(s_organizationA, s_accountId).ConfigureAwait(true))!.ManagerMemberId);
    }

    [Fact]
    public async Task Set_EmptyManager_ClearsAndReturnsOk()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await service.AccountManager.SetChannelAccountManagerAsync(Supervisor(), s_accountId, s_agent.Value).ConfigureAwait(true));

        OpStatus status = await service.AccountManager.SetChannelAccountManagerAsync(Supervisor(), s_accountId, Guid.Empty).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.Null((await _store.GetChannelAccountAsync(s_organizationA, s_accountId).ConfigureAwait(true))!.ManagerMemberId);
    }

    [Fact]
    public async Task Set_SameManager_ReturnsOk()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await service.AccountManager.SetChannelAccountManagerAsync(Supervisor(), s_accountId, s_agent.Value).ConfigureAwait(true));

        Assert.Equal(OpStatus.Ok, await service.AccountManager.SetChannelAccountManagerAsync(Supervisor(), s_accountId, s_agent.Value).ConfigureAwait(true));
        Assert.Equal(s_agent, (await _store.GetChannelAccountAsync(s_organizationA, s_accountId).ConfigureAwait(true))!.ManagerMemberId);
    }

    private static RequestContext Supervisor() => Ctx(s_supervisor, Permissions.OmnichannelChannelAccountManage);

    private static RequestContext Ctx(MemberId member, params string[] permissions)
    {
        return new RequestContext
        {
            OrganizationId = s_organizationA,
            MemberId = member,
            ConnectionKey = 1,
            Permissions = EffectivePermissionSet.FromDefinitions(
            [
                new OrganizationRoleDefinition
                {
                    OrganizationId = s_organizationA,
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

    private async Task<OmnichannelServices> CreateAsync()
    {
        await this.SeedMemberAsync(s_organizationA, s_supervisor, MemberStatus.Active).ConfigureAwait(false);
        await this.SeedMemberAsync(s_organizationA, s_agent, MemberStatus.Active).ConfigureAwait(false);
        await this.SeedMemberAsync(s_organizationA, s_invited, MemberStatus.Invited).ConfigureAwait(false);
        await this.SeedMemberAsync(s_organizationA, s_disabled, MemberStatus.Disabled).ConfigureAwait(false);
        await this.SeedMemberAsync(s_organizationA, s_inactiveSupervisor, MemberStatus.Disabled).ConfigureAwait(false);
        await this.SeedMemberAsync(s_organizationB, s_outsider, MemberStatus.Active).ConfigureAwait(false);

        _store.SeedAccount(new ChannelAccountRecord
        {
            OrganizationId = s_organizationA,
            Id = s_accountId,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Shop",
            State = ChannelAccountState.Active,
            CreatedByMemberId = s_supervisor,
            CreatedAt = _time.GetUtcNow(),
            UpdatedAt = _time.GetUtcNow(),
        });

        return OmnichannelServiceComposer.Create(_store, _identity, _realtime, _time, new InMemoryRoutingStore(_store, _time));
    }

    private Task SeedMemberAsync(OrganizationId organization, MemberId member, MemberStatus status)
        => _identity.CreateProvisionedMemberAsync(
            organization,
            new MemberRecord
            {
                OrganizationId = organization,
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
                OrganizationId = organization,
                Id = Guid.CreateVersion7(),
                ActorMemberId = member,
                TargetMemberId = member,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = _time.GetUtcNow(),
            });
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using NSubstitute;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Omnichannel.Contacts;
using Nx.Application.Omnichannel.Contacts;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Contacts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Routing;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Omnichannel;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Inbox;

public sealed class ContactServiceVisibilityBatchTests
{
    private static readonly OrganizationId s_organization = new(Guid.Parse("01930000-0000-7000-8000-00000000f001"));
    private static readonly MemberId s_admin = new(Guid.Parse("01930000-0000-7000-8000-00000000f100"));
    private static readonly MemberId s_a1 = new(Guid.Parse("01930000-0000-7000-8000-00000000f101"));
    private static readonly MemberId s_a2 = new(Guid.Parse("01930000-0000-7000-8000-00000000f102"));
    private static readonly Guid s_account = Guid.Parse("01930000-0000-7000-8000-00000000f201");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 3, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryOmnichannelStore _store = new();
    private readonly InMemoryRoutingStore _routing;
    private readonly InMemoryInboxStore _inbox;
    private readonly RecordingOmnichannelRealtimeNotifier _realtime = new();
    private readonly IDealRealtimeNotifier _deals = Substitute.For<IDealRealtimeNotifier>();

    private ContactService? _service;

    public ContactServiceVisibilityBatchTests()
    {
        _routing = new InMemoryRoutingStore(_store, _time);
        _inbox = new InMemoryInboxStore(_store);
    }

    private static RequestContext AdminCtx => Ctx(s_admin, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationHandle, Permissions.OmnichannelConversationAssign);

    private static RequestContext AgentCtx(MemberId member) => Ctx(member, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationHandle);

    [Fact]
    public async Task GetContact_NonAssigner_VisibleViaAnyOfTheContactsConversations_UsesOneQuery()
    {
        ContactService service = await this.CreateAsync().ConfigureAwait(true);
        await this.SetModeAsync(VisibilityMode.AssignedOnly).ConfigureAwait(true);
        Guid contact = Guid.CreateVersion7();
        _ = this.Seed([s_a2.Value], contact);
        _ = this.Seed([], contact);
        (Guid third, _) = this.Seed([s_a1.Value], contact);

        ContactResult visible = await service.GetContactAsync(AgentCtx(s_a1), contact).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, visible.Status);
        Assert.Equal(1, _inbox.VisibleConversationQueries);

        _ = await _store.SetConversationAssigneesAsync(s_organization, third, [s_a2.Value], MemberId.NewVersion7()).ConfigureAwait(true);
        ContactResult hidden = await service.GetContactAsync(AgentCtx(s_a1), contact).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, hidden.Status);
    }

    [Fact]
    public async Task GetContact_ContactWithoutConversations_NonAssigner_IsNotFound_WithoutQuery()
    {
        ContactService service = await this.CreateAsync().ConfigureAwait(true);
        Guid contact = Guid.CreateVersion7();
        _inbox.SeedContact(s_organization, new ContactProfile { Id = contact, DisplayName = "X" });

        ContactResult result = await service.GetContactAsync(AgentCtx(s_a1), contact).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, result.Status);
        Assert.Equal(0, _inbox.VisibleConversationQueries);
    }

    [Fact]
    public async Task GetContact_Assigner_IsOk_WithoutQuery()
    {
        ContactService service = await this.CreateAsync().ConfigureAwait(true);
        await this.SetModeAsync(VisibilityMode.AssignedOnly).ConfigureAwait(true);
        Guid contact = Guid.CreateVersion7();
        _ = this.Seed([s_a2.Value], contact);

        ContactResult result = await service.GetContactAsync(AdminCtx, contact).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        Assert.Equal(0, _inbox.VisibleConversationQueries);
    }

    [Fact]
    public async Task UpdateContact_NonAssigner_NotFoundWhenNoConversationVisible_OkWhenOneIs()
    {
        ContactService service = await this.CreateAsync().ConfigureAwait(true);
        await this.SetModeAsync(VisibilityMode.AssignedOnly).ConfigureAwait(true);
        Guid contact = Guid.CreateVersion7();
        (Guid conversation, _) = this.Seed([s_a2.Value], contact);

        Assert.Equal(OpStatus.NotFound, await service.UpdateContactAsync(AgentCtx(s_a1), contact, "Lan", "").ConfigureAwait(true));

        _ = await _store.SetConversationAssigneesAsync(s_organization, conversation, [s_a1.Value], MemberId.NewVersion7()).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, await service.UpdateContactAsync(AgentCtx(s_a1), contact, "Lan", "").ConfigureAwait(true));
    }

    private static RequestContext Ctx(MemberId member, params string[] permissions)
        => new()
        {
            OrganizationId = s_organization,
            MemberId = member,
            ConnectionKey = 1,
            Permissions = EffectivePermissionSet.FromDefinitions(
            [
                new OrganizationRoleDefinition
                {
                    OrganizationId = s_organization,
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

    private Task SetModeAsync(VisibilityMode mode)
        => _routing.SaveSettingsAsync(s_organization, new RoutingSettings { ChannelAccountId = s_account, Visibility = mode }, [], false, s_admin);

    private (Guid ConversationId, Guid ContactId) Seed(IReadOnlyList<Guid> assignees, Guid? contactId = null)
    {
        Guid id = Guid.CreateVersion7();
        Guid contact = contactId ?? Guid.CreateVersion7();
        _store.SeedConversation(
            new ConversationRecord
            {
                OrganizationId = s_organization,
                Id = id,
                ChannelAccountId = s_account,
                ContactId = contact,
                ProviderThreadId = "thread-" + id.ToString("N"),
                State = ConversationState.Open,
                AssigneeMemberIds = assignees,
                CreatedAt = _time.GetUtcNow(),
            },
            "Khách Zalo");
        _inbox.SeedContact(
            s_organization,
            new ContactProfile
            {
                Id = contact,
                DisplayName = "Khách Zalo",
            });
        return (id, contact);
    }

    private async Task<ContactService> CreateAsync(MemberId? managerMemberId = null)
    {
        if (_service is not null)
        {
            return _service;
        }

        await this.SeedMemberAsync(s_admin).ConfigureAwait(false);
        await this.SeedMemberAsync(s_a1).ConfigureAwait(false);
        await this.SeedMemberAsync(s_a2).ConfigureAwait(false);

        _store.SeedAccount(new ChannelAccountRecord
        {
            OrganizationId = s_organization,
            Id = s_account,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Shop",
            State = ChannelAccountState.Active,
            ManagerMemberId = managerMemberId,
            CreatedByMemberId = s_admin,
            CreatedAt = _time.GetUtcNow(),
        });

        _service = new ContactService(_inbox, _identity, _realtime, _deals, _realtime, _time, NullLogger<ContactService>.Instance);
        return _service;
    }

    private Task SeedMemberAsync(MemberId member)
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
                Status = MemberStatus.Active,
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
}

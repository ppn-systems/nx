// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Omnichannel.Routing;
using Nx.Application.Omnichannel;
using Nx.Application.Omnichannel.QuickReplies;
using Nx.Application.Omnichannel.Routing;
using Nx.Application.Omnichannel.Tags;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Omnichannel.QuickReplies;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Omnichannel;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Omnichannel;

/// <summary>Which changes to tags, shared quick replies and availability reach the audit log, and with what.</summary>
public sealed class OmnichannelAdminAuditTests
{
    private static readonly OrganizationId s_organization = new(Guid.Parse("01930000-0000-7000-8000-00000000a001"));
    private static readonly MemberId s_admin = new(Guid.Parse("01930000-0000-7000-8000-00000000a100"));
    private static readonly MemberId s_agent = new(Guid.Parse("01930000-0000-7000-8000-00000000a101"));

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 23, 3, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryOmnichannelStore _store = new();
    private readonly RecordingOmnichannelRealtimeNotifier _realtime = new();

    private static RequestContext Admin => Context(
        s_admin,
        Permissions.OmnichannelConversationAssign,
        Permissions.OmnichannelConversationRead,
        Permissions.OmnichannelConversationHandle,
        Permissions.OmnichannelQuickReplyManage,
        Permissions.OmnichannelChannelAccountManage);

    private static RequestContext Agent => Context(s_agent, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationHandle);

    [Fact]
    public async Task Tag_CreateChangeArchiveRestore_EachWritesOneRow()
    {
        TagService service = await this.TagsAsync().ConfigureAwait(true);

        TagUpsertOutcome created = await service.UpsertAsync(Admin, Guid.Empty, "VIP", 1).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, created.Status);
        Assert.Equal(OpStatus.Ok, (await service.UpsertAsync(Admin, created.TagId, "VIP 2", 1).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, (await service.UpsertAsync(Admin, created.TagId, "VIP 2", 7).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, await service.SetArchivedAsync(Admin, created.TagId, true).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await service.SetArchivedAsync(Admin, created.TagId, false).ConfigureAwait(true));

        AuditLogEntry[] rows = this.Rows();
        Assert.Equal(
            [AuditAction.TagCreated, AuditAction.TagChanged, AuditAction.TagChanged, AuditAction.TagArchived, AuditAction.TagRestored],
            rows.Select(static r => r.Action));
        Assert.All(rows, row => AssertTarget(row, AuditTargetKind.Tag, created.TagId));
    }

    [Fact]
    public async Task Tag_UnchangedOrRefused_WritesNoRow()
    {
        TagService service = await this.TagsAsync().ConfigureAwait(true);
        Guid tagId = (await service.UpsertAsync(Admin, Guid.Empty, "VIP", 1).ConfigureAwait(true)).TagId;
        Guid other = (await service.UpsertAsync(Admin, Guid.Empty, "Khác", 1).ConfigureAwait(true)).TagId;
        int before = this.Rows().Length;

        Assert.Equal(OpStatus.Ok, (await service.UpsertAsync(Admin, tagId, "VIP", 1).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, await service.SetArchivedAsync(Admin, tagId, false).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, (await service.UpsertAsync(Agent, Guid.Empty, "New", 1).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, await service.SetArchivedAsync(Agent, tagId, true).ConfigureAwait(true));
        Assert.Equal(OpStatus.Conflict, (await service.UpsertAsync(Admin, other, "vip", 1).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, await service.SetArchivedAsync(Admin, Guid.CreateVersion7(), true).ConfigureAwait(true));

        Assert.Equal(before, this.Rows().Length);
    }

    [Fact]
    public async Task SharedQuickReply_CreateChangeDelete_EachWritesOneRow()
    {
        QuickReplyService service = await this.QuickRepliesAsync().ConfigureAwait(true);

        QuickReplyUpsertOutcome created = await service.UpsertAsync(Admin, Reply(Guid.Empty, QuickReplyScope.Organization, "Chào")).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, created.Status);
        Assert.Equal(OpStatus.Ok, (await service.UpsertAsync(Admin, Reply(created.QuickReplyId, QuickReplyScope.Organization, "Xin chào")).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, await service.DeleteAsync(Admin, created.QuickReplyId).ConfigureAwait(true));

        AuditLogEntry[] rows = this.Rows();
        Assert.Equal(
            [AuditAction.QuickReplyCreated, AuditAction.QuickReplyChanged, AuditAction.QuickReplyDeleted],
            rows.Select(static r => r.Action));
        Assert.All(rows, row => AssertTarget(row, AuditTargetKind.QuickReply, created.QuickReplyId));
    }

    [Fact]
    public async Task SharedQuickReply_UnchangedOrRefused_WritesNoRow()
    {
        QuickReplyService service = await this.QuickRepliesAsync().ConfigureAwait(true);
        Guid id = (await service.UpsertAsync(Admin, Reply(Guid.Empty, QuickReplyScope.Organization, "Chào")).ConfigureAwait(true)).QuickReplyId;
        int before = this.Rows().Length;

        Assert.Equal(OpStatus.Ok, (await service.UpsertAsync(Admin, Reply(id, QuickReplyScope.Organization, "Chào")).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, (await service.UpsertAsync(Agent, Reply(id, QuickReplyScope.Organization, "Khác")).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, await service.DeleteAsync(Agent, id).ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, await service.DeleteAsync(Admin, Guid.CreateVersion7()).ConfigureAwait(true));

        Assert.Equal(before, this.Rows().Length);
    }

    [Fact]
    public async Task PersonalQuickReply_WritesNoRow()
    {
        QuickReplyService service = await this.QuickRepliesAsync().ConfigureAwait(true);

        QuickReplyUpsertOutcome created = await service.UpsertAsync(Agent, Reply(Guid.Empty, QuickReplyScope.Personal, "Riêng")).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, created.Status);
        Assert.Equal(OpStatus.Ok, (await service.UpsertAsync(Agent, Reply(created.QuickReplyId, QuickReplyScope.Personal, "Riêng 2")).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, await service.DeleteAsync(Agent, created.QuickReplyId).ConfigureAwait(true));

        Assert.Empty(this.Rows());
    }

    [Fact]
    public async Task AvailabilityOfAnotherMember_WritesTheNewStateOncePerChange()
    {
        AgentAvailabilityService service = await this.AvailabilityAsync().ConfigureAwait(true);

        // Available is what a member without a row already is.
        Assert.Equal(OpStatus.Ok, await service.SetAvailabilityAsync(Admin, s_agent.Value, AgentAvailability.Available).ConfigureAwait(true));
        Assert.Empty(this.Rows());

        Assert.Equal(OpStatus.Ok, await service.SetAvailabilityAsync(Admin, s_agent.Value, AgentAvailability.Locked).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await service.SetAvailabilityAsync(Admin, s_agent.Value, AgentAvailability.Locked).ConfigureAwait(true));

        AuditLogEntry row = Assert.Single(this.Rows());
        Assert.Equal(AuditAction.AgentAvailabilityChanged, row.Action);
        AssertTarget(row, AuditTargetKind.Member, s_agent.Value);
        Assert.Equal(s_agent, row.TargetMemberId);
        Assert.Equal($$"""{"state":{{(int)AgentAvailability.Locked}}}""", row.DetailJson);
        Assert.Equal(_time.GetUtcNow(), row.CreatedAt);
    }

    [Fact]
    public async Task AvailabilityOfOneself_OrRefused_WritesNoRow()
    {
        AgentAvailabilityService service = await this.AvailabilityAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, await service.SetAvailabilityAsync(Agent, Guid.Empty, AgentAvailability.Away).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await service.SetAvailabilityAsync(Admin, s_admin.Value, AgentAvailability.Locked).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, await service.SetAvailabilityAsync(Agent, s_admin.Value, AgentAvailability.Away).ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, await service.SetAvailabilityAsync(Admin, Guid.CreateVersion7(), AgentAvailability.Away).ConfigureAwait(true));

        Assert.Empty(this.Rows());
    }

    private static void AssertTarget(AuditLogEntry row, AuditTargetKind kind, Guid targetId)
    {
        Assert.Equal(s_organization, row.OrganizationId);
        Assert.Equal(s_admin, row.ActorMemberId);
        Assert.Equal(kind, row.TargetKind);
        Assert.Equal(targetId, row.TargetId);
    }

    private static UpsertQuickReplyTemplateCommand Reply(Guid id, QuickReplyScope scope, string title)
        => new() { QuickReplyId = id, Scope = scope, Shortcut = "chao", Title = title, Body = "Xin chào quý khách" };

    private static RequestContext Context(MemberId member, params string[] permissions)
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

    // The rows of the actions under test; seeding members writes rows of its own.
    private AuditLogEntry[] Rows()
        => [.. _identity.AuditEntriesSnapshot().Where(static a => a.Action >= AuditAction.TagCreated)];

    private async Task<TagService> TagsAsync()
    {
        await this.SeedMembersAsync().ConfigureAwait(false);
        return new TagService(
            new InMemoryTagStore(_store, _identity),
            new InMemoryInboxStore(_store),
            _identity,
            _realtime,
            _realtime,
            _time,
            NullLogger<TagService>.Instance);
    }

    private async Task<QuickReplyService> QuickRepliesAsync()
    {
        await this.SeedMembersAsync().ConfigureAwait(false);
        return new QuickReplyService(
            new InMemoryQuickReplyStore(_identity),
            new InMemoryStorageObjectStore(),
            _identity,
            _realtime,
            _time,
            NullLogger<QuickReplyService>.Instance);
    }

    private async Task<AgentAvailabilityService> AvailabilityAsync()
    {
        await this.SeedMembersAsync().ConfigureAwait(false);
        InMemoryRoutingStore routing = new(_store, _time, _identity);
        NoPresence presence = new();
        RoutingEventPublisher events = new(new ConversationEventPublisher(_store, _realtime, NullLogger<RoutingService>.Instance), _realtime, NullLogger<RoutingService>.Instance);
        RoutingEngine engine = new(_store, routing, routing, routing, routing, _identity, presence, events, NullLogger<RoutingService>.Instance);
        return new AgentAvailabilityService(_store, routing, routing, _identity, presence, engine, events, _time);
    }

    private async Task SeedMembersAsync()
    {
        foreach (MemberId member in new List<MemberId> { s_admin, s_agent })
        {
            await _identity.CreateProvisionedMemberAsync(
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
                AuditLogEntry.Create(s_organization, member, AuditAction.MemberProvisioned, _time.GetUtcNow(), targetMemberId: member))
                .ConfigureAwait(false);
        }
    }

    private sealed class NoPresence : IAgentPresence
    {
        public bool IsOnline(OrganizationId organizationId, MemberId memberId) => false;
    }
}

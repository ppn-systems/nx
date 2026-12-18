// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Application.Omnichannel.QuickReplies;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel.QuickReplies;
using Nx.Domain.Storage;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

public sealed class OmniQuickReplyServiceTests
{
    private static readonly OrganizationId s_org = new(Guid.Parse("01930000-0000-7000-8000-00000000c001"));
    private static readonly OrganizationId s_otherOrg = new(Guid.Parse("01930000-0000-7000-8000-00000000c901"));
    private static readonly MemberId s_admin = new(Guid.Parse("01930000-0000-7000-8000-00000000c100"));
    private static readonly MemberId s_a1 = new(Guid.Parse("01930000-0000-7000-8000-00000000c101"));
    private static readonly MemberId s_a2 = new(Guid.Parse("01930000-0000-7000-8000-00000000c102"));
    private static readonly MemberId s_foreign = new(Guid.Parse("01930000-0000-7000-8000-00000000c901"));

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 3, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryOmniQuickReplyStore _store = new();
    private readonly InMemoryStorageObjectStore _storage = new();
    private readonly RecordingOmnichannelRealtimeNotifier _realtime = new();

    private OmniQuickReplyService? _service;

    private static RequestContext AdminCtx => Ctx(s_admin, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationHandle, Permissions.OmnichannelQuickReplyManage);

    private static RequestContext AgentCtx(MemberId member) => Ctx(member, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationHandle);

    [Fact]
    public async Task PermissionMatrix_OrganizationScopeNeedsManage_PersonalNeedsHandle_ListNeedsRead()
    {
        OmniQuickReplyService service = await this.CreateAsync().ConfigureAwait(true);
        RequestContext none = Ctx(s_a1);
        RequestContext reader = Ctx(s_a1, Permissions.OmnichannelConversationRead);
        RequestContext handler = AgentCtx(s_a1);

        Assert.Equal(OpStatus.Forbidden, (await service.ListAsync(none).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, (await service.ListAsync(reader).ConfigureAwait(true)).Status);

        Assert.Equal(OpStatus.Forbidden, (await service.UpsertAsync(handler, Command("hi", OmniQuickReplyScopeKind.Organization)).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, (await service.UpsertAsync(reader, Command("hi", OmniQuickReplyScopeKind.Personal)).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, (await service.UpsertAsync(handler, Command("hi", OmniQuickReplyScopeKind.Personal)).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, (await service.UpsertAsync(AdminCtx, Command("hi", OmniQuickReplyScopeKind.Organization)).ConfigureAwait(true)).Status);

        Assert.Equal(OpStatus.Forbidden, (await service.UpsertTopicAsync(handler, Guid.Empty, "Chào", 1, 0).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, await service.DeleteTopicAsync(handler, Guid.CreateVersion7()).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, await service.DeleteAsync(none, Guid.CreateVersion7()).ConfigureAwait(true));

        // An agent cannot delete an organization reply.
        Guid orgReply = (await service.ListAsync(handler).ConfigureAwait(true)).QuickReplies.Single(static r => r.Scope == OmniQuickReplyScopeKind.Organization).Id;
        Assert.Equal(OpStatus.Forbidden, await service.DeleteAsync(handler, orgReply).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await service.DeleteAsync(AdminCtx, orgReply).ConfigureAwait(true));
    }

    [Fact]
    public async Task Personal_OwnerIsForcedToCaller_AndOtherAgentsCannotSeeOrEditIt()
    {
        OmniQuickReplyService service = await this.CreateAsync().ConfigureAwait(true);

        OmniQuickReplyUpsertOutcome created = await service.UpsertAsync(AgentCtx(s_a1), Command("secret", OmniQuickReplyScopeKind.Personal)).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, created.Status);

        OmniQuickReplyRecord mine = Assert.Single((await service.ListAsync(AgentCtx(s_a1)).ConfigureAwait(true)).QuickReplies);
        Assert.Equal(s_a1.Value, mine.OwnerMemberId);
        Assert.Equal(OmniQuickReplyScopeKind.Personal, mine.Scope);

        Assert.Empty((await service.ListAsync(AgentCtx(s_a2)).ConfigureAwait(true)).QuickReplies);
        Assert.Empty((await service.ListAsync(AdminCtx).ConfigureAwait(true)).QuickReplies);

        UpsertOmniQuickReplyCommand edit = Command("secret", OmniQuickReplyScopeKind.Personal) with { QuickReplyId = created.QuickReplyId, Body = "hijacked" };
        Assert.Equal(OpStatus.NotFound, (await service.UpsertAsync(AgentCtx(s_a2), edit).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, await service.DeleteAsync(AgentCtx(s_a2), created.QuickReplyId).ConfigureAwait(true));
        Assert.Equal("Xin chào {{contact.name}}", (await service.ListAsync(AgentCtx(s_a1)).ConfigureAwait(true)).QuickReplies.Single().Body);

        // The same shortcut is free for another member.
        Assert.Equal(OpStatus.Ok, (await service.UpsertAsync(AgentCtx(s_a2), Command("secret", OmniQuickReplyScopeKind.Personal)).ConfigureAwait(true)).Status);
        Assert.Equal(s_a2.Value, Assert.Single((await service.ListAsync(AgentCtx(s_a2)).ConfigureAwait(true)).QuickReplies).OwnerMemberId);

        // Only the owner's connections hear about personal changes.
        Assert.All(_realtime.QuickReplyChanges, c => Assert.Equal(OmniQuickReplyScopeKind.Personal, c.Scope));
        Assert.Equal([s_a1, s_a2], [.. _realtime.QuickReplyChanges.Select(static c => c.Owner!.Value)]);

        // Scope cannot be changed on an existing reply; another member's personal reply is simply not found.
        Guid shared = (await service.UpsertAsync(AdminCtx, Command("shared", OmniQuickReplyScopeKind.Organization)).ConfigureAwait(true)).QuickReplyId;
        Assert.Equal(OpStatus.Invalid, (await service.UpsertAsync(AdminCtx, Command("shared", OmniQuickReplyScopeKind.Personal) with { QuickReplyId = shared }).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, (await service.UpsertAsync(AdminCtx, Command("secret", OmniQuickReplyScopeKind.Organization) with { QuickReplyId = created.QuickReplyId }).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task Body_UnknownVariable_IsInvalid_AndKnownVariablesAreAccepted()
    {
        OmniQuickReplyService service = await this.CreateAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, (await service.UpsertAsync(AdminCtx, Command("bad", OmniQuickReplyScopeKind.Organization) with { Body = "Chào {{customer.email}}" }).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await service.UpsertAsync(AdminCtx, Command("long", OmniQuickReplyScopeKind.Organization) with { Body = new string('x', 4001) }).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await service.UpsertAsync(AdminCtx, Command("empty", OmniQuickReplyScopeKind.Organization) with { Body = "  " }).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await service.UpsertAsync(AdminCtx, Command("bad shortcut", OmniQuickReplyScopeKind.Organization)).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await service.UpsertAsync(AdminCtx, Command("ok", OmniQuickReplyScopeKind.Organization) with { Title = " " }).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, (await service.UpsertAsync(AdminCtx, Command("all", OmniQuickReplyScopeKind.Organization) with { Body = "{{contact.name}} {{contact.first_name}} {{agent.name}} {{account.name}}" }).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task Shortcut_LeadingSlashAndCaseFold_AreTheSameShortcut()
    {
        OmniQuickReplyService service = await this.CreateAsync().ConfigureAwait(true);

        OmniQuickReplyUpsertOutcome first = await service.UpsertAsync(AdminCtx, Command("/Chao", OmniQuickReplyScopeKind.Organization)).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, first.Status);
        Assert.Equal(OpStatus.Conflict, (await service.UpsertAsync(AdminCtx, Command("chao", OmniQuickReplyScopeKind.Organization)).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Conflict, (await service.UpsertAsync(AdminCtx, Command("  /CHAO ", OmniQuickReplyScopeKind.Organization)).ConfigureAwait(true)).Status);

        Assert.Equal("chao", Assert.Single((await service.ListAsync(AdminCtx).ConfigureAwait(true)).QuickReplies).Shortcut);

        // Updating the same reply keeps its own shortcut without conflicting with itself.
        Assert.Equal(OpStatus.Ok, (await service.UpsertAsync(AdminCtx, Command("/chao", OmniQuickReplyScopeKind.Organization) with { QuickReplyId = first.QuickReplyId, Title = "Renamed" }).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task Attachments_MustBeCommittedImagesOfTheSameOrganization_AtMostFive()
    {
        OmniQuickReplyService service = await this.CreateAsync().ConfigureAwait(true);
        Guid image = await this.SeedObjectAsync(s_org, "image/png", commit: true).ConfigureAwait(true);
        Guid pdf = await this.SeedObjectAsync(s_org, "application/pdf", commit: true).ConfigureAwait(true);
        Guid pending = await this.SeedObjectAsync(s_org, "image/png", commit: false).ConfigureAwait(true);
        Guid foreign = await this.SeedObjectAsync(s_otherOrg, "image/png", commit: true).ConfigureAwait(true);

        UpsertOmniQuickReplyCommand template = Command("pic", OmniQuickReplyScopeKind.Organization);
        Assert.Equal(OpStatus.Invalid, (await service.UpsertAsync(AdminCtx, template with { AttachmentObjectIds = [pdf] }).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await service.UpsertAsync(AdminCtx, template with { AttachmentObjectIds = [pending] }).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await service.UpsertAsync(AdminCtx, template with { AttachmentObjectIds = [foreign] }).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await service.UpsertAsync(AdminCtx, template with { AttachmentObjectIds = [Guid.CreateVersion7()] }).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await service.UpsertAsync(AdminCtx, template with { AttachmentObjectIds = [image, image] }).ConfigureAwait(true)).Status);

        Guid[] six = new Guid[6];
        for (int i = 0; i < six.Length; i++)
        {
            six[i] = await this.SeedObjectAsync(s_org, "image/jpeg", commit: true).ConfigureAwait(true);
        }

        Assert.Equal(OpStatus.Invalid, (await service.UpsertAsync(AdminCtx, template with { AttachmentObjectIds = six }).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, (await service.UpsertAsync(AdminCtx, template with { AttachmentObjectIds = [.. six.Take(5)] }).ConfigureAwait(true)).Status);

        // An image without text is a valid quick reply.
        Assert.Equal(OpStatus.Ok, (await service.UpsertAsync(AdminCtx, Command("onlypic", OmniQuickReplyScopeKind.Organization) with { Body = string.Empty, AttachmentObjectIds = [image] }).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task Topics_AreOrganizationWide_DeleteNullsTopicOnItsReplies_AndPublishes()
    {
        OmniQuickReplyService service = await this.CreateAsync().ConfigureAwait(true);

        OmniQuickReplyTopicUpsertOutcome topic = await service.UpsertTopicAsync(AdminCtx, Guid.Empty, "Chào hỏi", 0xFF112233, 0).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, topic.Status);
        Assert.Equal(OpStatus.Invalid, (await service.UpsertTopicAsync(AdminCtx, Guid.Empty, " ", 0, 0).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, (await service.UpsertTopicAsync(AdminCtx, Guid.CreateVersion7(), "Ghost", 0, 0).ConfigureAwait(true)).Status);

        Assert.Equal(OpStatus.Invalid, (await service.UpsertAsync(AdminCtx, Command("a", OmniQuickReplyScopeKind.Organization) with { TopicId = Guid.CreateVersion7() }).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, (await service.UpsertAsync(AdminCtx, Command("a", OmniQuickReplyScopeKind.Organization) with { TopicId = topic.TopicId }).ConfigureAwait(true)).Status);
        Assert.Equal(topic.TopicId, (await service.ListAsync(AgentCtx(s_a1)).ConfigureAwait(true)).QuickReplies.Single().TopicId);

        Assert.Equal(OpStatus.Ok, await service.DeleteTopicAsync(AdminCtx, topic.TopicId).ConfigureAwait(true));
        OmniQuickReplyListResult after = await service.ListAsync(AgentCtx(s_a1)).ConfigureAwait(true);
        Assert.Null(after.QuickReplies.Single().TopicId);
        Assert.Empty(after.Topics);
        Assert.Equal(OpStatus.NotFound, await service.DeleteTopicAsync(AdminCtx, topic.TopicId).ConfigureAwait(true));

        Assert.All(_realtime.QuickReplyChanges, c =>
        {
            Assert.Equal(OmniQuickReplyScopeKind.Organization, c.Scope);
            Assert.Null(c.Owner);
        });
        Assert.Equal(3, _realtime.QuickReplyChanges.Count);
    }

    [Fact]
    public async Task Limits_AndOrganizationIsolation()
    {
        OmniQuickReplyService service = await this.CreateAsync().ConfigureAwait(true);
        for (int i = 0; i < OmniQuickReplyService.MaxPersonalQuickReplies; i++)
        {
            Assert.Equal(OpStatus.Ok, (await service.UpsertAsync(AgentCtx(s_a1), Command("p" + i, OmniQuickReplyScopeKind.Personal)).ConfigureAwait(true)).Status);
        }

        Assert.Equal(OpStatus.Invalid, (await service.UpsertAsync(AgentCtx(s_a1), Command("overflow", OmniQuickReplyScopeKind.Personal)).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, (await service.UpsertAsync(AgentCtx(s_a2), Command("p0", OmniQuickReplyScopeKind.Personal)).ConfigureAwait(true)).Status);

        Guid reply = (await service.UpsertAsync(AdminCtx, Command("shared", OmniQuickReplyScopeKind.Organization)).ConfigureAwait(true)).QuickReplyId;
        RequestContext foreign = Ctx(s_foreign, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationHandle, Permissions.OmnichannelQuickReplyManage);
        Assert.Empty((await service.ListAsync(foreign).ConfigureAwait(true)).QuickReplies);
        Assert.Equal(OpStatus.NotFound, await service.DeleteAsync(foreign, reply).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, (await service.UpsertAsync(foreign, Command("shared", OmniQuickReplyScopeKind.Organization)).ConfigureAwait(true)).Status);
    }

    private static UpsertOmniQuickReplyCommand Command(string shortcut, OmniQuickReplyScopeKind scope)
        => new()
        {
            Scope = scope,
            Shortcut = shortcut,
            Title = "Chào khách",
            Body = "Xin chào {{contact.name}}",
        };

    private static RequestContext Ctx(MemberId member, params string[] permissions)
    {
        OrganizationId org = member == s_foreign ? s_otherOrg : s_org;
        return new RequestContext
        {
            OrganizationId = org,
            MemberId = member,
            ConnectionKey = 1,
            Permissions = EffectivePermissionSet.FromDefinitions(
            [
                new OrganizationRoleDefinition
                {
                    OrganizationId = org,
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

    private async Task<Guid> SeedObjectAsync(OrganizationId org, string contentType, bool commit)
    {
        StorageObjectId id = StorageObjectId.NewVersion7();
        MemberId uploader = org == s_org ? s_admin : s_foreign;
        await _storage.CreatePendingObjectAsync(
            org,
            new StorageObjectRecord
            {
                OrganizationId = org,
                Id = id,
                UploaderId = uploader,
                Purpose = StorageObjectPurpose.ChatAttachment,
                ObjectKey = "k/" + id.Value.ToString("N"),
                OriginalFileName = "f",
                ContentType = contentType,
                SizeBytes = 10,
                CreatedAt = _time.GetUtcNow(),
            }).ConfigureAwait(false);
        if (commit)
        {
            Assert.True(await _storage.CommitObjectAsync(org, id, uploader, _time.GetUtcNow()).ConfigureAwait(false));
        }

        return id.Value;
    }

    private async Task<OmniQuickReplyService> CreateAsync()
    {
        if (_service is not null)
        {
            return _service;
        }

        await this.SeedMemberAsync(s_org, s_admin).ConfigureAwait(false);
        await this.SeedMemberAsync(s_org, s_a1).ConfigureAwait(false);
        await this.SeedMemberAsync(s_org, s_a2).ConfigureAwait(false);
        await this.SeedMemberAsync(s_otherOrg, s_foreign).ConfigureAwait(false);

        _service = new OmniQuickReplyService(new TestOmniQuickReplyRules(), _store, _storage, _identity, _realtime, _time, NullLogger<OmniQuickReplyService>.Instance);
        return _service;
    }

    private Task SeedMemberAsync(OrganizationId org, MemberId member)
        => _identity.CreateProvisionedMemberAsync(
            org,
            new MemberRecord
            {
                OrganizationId = org,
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
                OrganizationId = org,
                Id = Guid.CreateVersion7(),
                ActorMemberId = member,
                TargetMemberId = member,
                Action = AuditActionKind.MemberProvisioned,
                CreatedAt = _time.GetUtcNow(),
            });
}

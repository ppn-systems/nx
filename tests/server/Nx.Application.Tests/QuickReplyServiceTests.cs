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
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel.QuickReplies;
using Nx.Domain.Storage;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

public sealed class QuickReplyServiceTests
{
    private static readonly OrganizationId s_organization = new(Guid.Parse("01930000-0000-7000-8000-00000000c001"));
    private static readonly OrganizationId s_otherOrganization = new(Guid.Parse("01930000-0000-7000-8000-00000000c901"));
    private static readonly MemberId s_admin = new(Guid.Parse("01930000-0000-7000-8000-00000000c100"));
    private static readonly MemberId s_a1 = new(Guid.Parse("01930000-0000-7000-8000-00000000c101"));
    private static readonly MemberId s_a2 = new(Guid.Parse("01930000-0000-7000-8000-00000000c102"));
    private static readonly MemberId s_foreign = new(Guid.Parse("01930000-0000-7000-8000-00000000c901"));

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 3, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryQuickReplyStore _store = new();
    private readonly InMemoryStorageObjectStore _storage = new();
    private readonly RecordingOmnichannelRealtimeNotifier _realtime = new();

    private QuickReplyService? _service;

    private static RequestContext AdminCtx => Ctx(s_admin, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationHandle, Permissions.OmnichannelQuickReplyManage);

    private static RequestContext AgentCtx(MemberId member) => Ctx(member, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationHandle);

    [Fact]
    public async Task PermissionMatrix_OrganizationScopeNeedsManage_PersonalNeedsHandle_ListNeedsRead()
    {
        QuickReplyService service = await this.CreateAsync().ConfigureAwait(true);
        RequestContext none = Ctx(s_a1);
        RequestContext reader = Ctx(s_a1, Permissions.OmnichannelConversationRead);
        RequestContext handler = AgentCtx(s_a1);

        Assert.Equal(OpStatus.Forbidden, (await service.ListAsync(none).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, (await service.ListAsync(reader).ConfigureAwait(true)).Status);

        Assert.Equal(OpStatus.Forbidden, (await service.UpsertAsync(handler, Command("hi", QuickReplyScope.Organization)).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, (await service.UpsertAsync(reader, Command("hi", QuickReplyScope.Personal)).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, (await service.UpsertAsync(handler, Command("hi", QuickReplyScope.Personal)).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, (await service.UpsertAsync(AdminCtx, Command("hi", QuickReplyScope.Organization)).ConfigureAwait(true)).Status);

        Assert.Equal(OpStatus.Forbidden, (await service.UpsertTopicAsync(handler, Guid.Empty, "Chào", 1, 0).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, await service.DeleteTopicAsync(handler, Guid.CreateVersion7()).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, await service.DeleteAsync(none, Guid.CreateVersion7()).ConfigureAwait(true));

        // An agent cannot delete an organization reply.
        Guid organizationReply = (await service.ListAsync(handler).ConfigureAwait(true)).QuickReplies.Single(static r => r.Scope == QuickReplyScope.Organization).Id;
        Assert.Equal(OpStatus.Forbidden, await service.DeleteAsync(handler, organizationReply).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await service.DeleteAsync(AdminCtx, organizationReply).ConfigureAwait(true));
    }

    [Fact]
    public async Task Personal_OwnerIsForcedToCaller_AndOtherAgentsCannotSeeOrEditIt()
    {
        QuickReplyService service = await this.CreateAsync().ConfigureAwait(true);

        QuickReplyUpsertOutcome created = await service.UpsertAsync(AgentCtx(s_a1), Command("secret", QuickReplyScope.Personal)).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, created.Status);

        QuickReplyRecord mine = Assert.Single((await service.ListAsync(AgentCtx(s_a1)).ConfigureAwait(true)).QuickReplies);
        Assert.Equal(s_a1.Value, mine.OwnerMemberId);
        Assert.Equal(QuickReplyScope.Personal, mine.Scope);

        Assert.Empty((await service.ListAsync(AgentCtx(s_a2)).ConfigureAwait(true)).QuickReplies);
        Assert.Empty((await service.ListAsync(AdminCtx).ConfigureAwait(true)).QuickReplies);

        UpsertQuickReplyTemplateCommand edit = Command("secret", QuickReplyScope.Personal) with { QuickReplyId = created.QuickReplyId, Body = "hijacked" };
        Assert.Equal(OpStatus.NotFound, (await service.UpsertAsync(AgentCtx(s_a2), edit).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, await service.DeleteAsync(AgentCtx(s_a2), created.QuickReplyId).ConfigureAwait(true));
        Assert.Equal("Xin chào {{contact.name}}", (await service.ListAsync(AgentCtx(s_a1)).ConfigureAwait(true)).QuickReplies.Single().Body);

        // The same shortcut is free for another member.
        Assert.Equal(OpStatus.Ok, (await service.UpsertAsync(AgentCtx(s_a2), Command("secret", QuickReplyScope.Personal)).ConfigureAwait(true)).Status);
        Assert.Equal(s_a2.Value, Assert.Single((await service.ListAsync(AgentCtx(s_a2)).ConfigureAwait(true)).QuickReplies).OwnerMemberId);

        // Only the owner's connections hear about personal changes.
        Assert.All(_realtime.QuickReplyChanges, c => Assert.Equal(QuickReplyScope.Personal, c.Scope));
        Assert.Equal([s_a1, s_a2], [.. _realtime.QuickReplyChanges.Select(static c => c.Owner!.Value)]);

        // Scope cannot be changed on an existing reply; another member's personal reply is simply not found.
        Guid shared = (await service.UpsertAsync(AdminCtx, Command("shared", QuickReplyScope.Organization)).ConfigureAwait(true)).QuickReplyId;
        Assert.Equal(OpStatus.Invalid, (await service.UpsertAsync(AdminCtx, Command("shared", QuickReplyScope.Personal) with { QuickReplyId = shared }).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, (await service.UpsertAsync(AdminCtx, Command("secret", QuickReplyScope.Organization) with { QuickReplyId = created.QuickReplyId }).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task Body_UnknownVariable_IsInvalid_AndKnownVariablesAreAccepted()
    {
        QuickReplyService service = await this.CreateAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, (await service.UpsertAsync(AdminCtx, Command("bad", QuickReplyScope.Organization) with { Body = "Chào {{customer.email}}" }).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await service.UpsertAsync(AdminCtx, Command("long", QuickReplyScope.Organization) with { Body = new string('x', 4001) }).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await service.UpsertAsync(AdminCtx, Command("empty", QuickReplyScope.Organization) with { Body = "  " }).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await service.UpsertAsync(AdminCtx, Command("bad shortcut", QuickReplyScope.Organization)).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await service.UpsertAsync(AdminCtx, Command("ok", QuickReplyScope.Organization) with { Title = " " }).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, (await service.UpsertAsync(AdminCtx, Command("all", QuickReplyScope.Organization) with { Body = "{{contact.name}} {{contact.first_name}} {{agent.name}} {{account.name}}" }).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task Shortcut_LeadingSlashAndCaseFold_AreTheSameShortcut()
    {
        QuickReplyService service = await this.CreateAsync().ConfigureAwait(true);

        QuickReplyUpsertOutcome first = await service.UpsertAsync(AdminCtx, Command("/Chao", QuickReplyScope.Organization)).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, first.Status);
        Assert.Equal(OpStatus.Conflict, (await service.UpsertAsync(AdminCtx, Command("chao", QuickReplyScope.Organization)).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Conflict, (await service.UpsertAsync(AdminCtx, Command("  /CHAO ", QuickReplyScope.Organization)).ConfigureAwait(true)).Status);

        Assert.Equal("chao", Assert.Single((await service.ListAsync(AdminCtx).ConfigureAwait(true)).QuickReplies).Shortcut);

        // Updating the same reply keeps its own shortcut without conflicting with itself.
        Assert.Equal(OpStatus.Ok, (await service.UpsertAsync(AdminCtx, Command("/chao", QuickReplyScope.Organization) with { QuickReplyId = first.QuickReplyId, Title = "Renamed" }).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task Attachments_RejectOmniMediaObjects()
    {
        QuickReplyService service = await this.CreateAsync().ConfigureAwait(true);
        StorageObjectId id = StorageObjectId.NewVersion7();
        await _storage.CreatePendingObjectAsync(
            s_organization,
            new StorageObjectRecord
            {
                OrganizationId = s_organization,
                Id = id,
                UploaderId = s_admin,
                Purpose = StorageObjectPurpose.OmniMedia,
                ObjectKey = "k/" + id.Value.ToString("N"),
                OriginalFileName = "f",
                ContentType = "image/png",
                SizeBytes = 10,
                CreatedAt = _time.GetUtcNow(),
            }).ConfigureAwait(true);
        Assert.True(await _storage.CommitObjectAsync(s_organization, id, s_admin, _time.GetUtcNow()).ConfigureAwait(true));

        QuickReplyUpsertOutcome outcome = await service
            .UpsertAsync(AdminCtx, Command("pic", QuickReplyScope.Organization) with { AttachmentObjectIds = [id.Value] })
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, outcome.Status);
    }

    [Fact]
    public async Task Attachments_MustBeCommittedImagesOfTheSameOrganization_AtMostFive()
    {
        QuickReplyService service = await this.CreateAsync().ConfigureAwait(true);
        Guid image = await this.SeedObjectAsync(s_organization, "image/png", commit: true).ConfigureAwait(true);
        Guid pdf = await this.SeedObjectAsync(s_organization, "application/pdf", commit: true).ConfigureAwait(true);
        Guid pending = await this.SeedObjectAsync(s_organization, "image/png", commit: false).ConfigureAwait(true);
        Guid foreign = await this.SeedObjectAsync(s_otherOrganization, "image/png", commit: true).ConfigureAwait(true);

        UpsertQuickReplyTemplateCommand template = Command("pic", QuickReplyScope.Organization);
        Assert.Equal(OpStatus.Invalid, (await service.UpsertAsync(AdminCtx, template with { AttachmentObjectIds = [pdf] }).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await service.UpsertAsync(AdminCtx, template with { AttachmentObjectIds = [pending] }).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await service.UpsertAsync(AdminCtx, template with { AttachmentObjectIds = [foreign] }).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await service.UpsertAsync(AdminCtx, template with { AttachmentObjectIds = [Guid.CreateVersion7()] }).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await service.UpsertAsync(AdminCtx, template with { AttachmentObjectIds = [image, image] }).ConfigureAwait(true)).Status);

        Guid[] six = new Guid[6];
        for (int i = 0; i < six.Length; i++)
        {
            six[i] = await this.SeedObjectAsync(s_organization, "image/jpeg", commit: true).ConfigureAwait(true);
        }

        Assert.Equal(OpStatus.Invalid, (await service.UpsertAsync(AdminCtx, template with { AttachmentObjectIds = six }).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, (await service.UpsertAsync(AdminCtx, template with { AttachmentObjectIds = [.. six.Take(5)] }).ConfigureAwait(true)).Status);

        // An image without text is a valid quick reply.
        Assert.Equal(OpStatus.Ok, (await service.UpsertAsync(AdminCtx, Command("onlypic", QuickReplyScope.Organization) with { Body = string.Empty, AttachmentObjectIds = [image] }).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task Topics_AreOrganizationWide_DeleteNullsTopicOnItsReplies_AndPublishes()
    {
        QuickReplyService service = await this.CreateAsync().ConfigureAwait(true);

        QuickReplyTopicUpsertOutcome topic = await service.UpsertTopicAsync(AdminCtx, Guid.Empty, "Chào hỏi", 0xFF112233, 0).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, topic.Status);
        Assert.Equal(OpStatus.Invalid, (await service.UpsertTopicAsync(AdminCtx, Guid.Empty, " ", 0, 0).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, (await service.UpsertTopicAsync(AdminCtx, Guid.CreateVersion7(), "Ghost", 0, 0).ConfigureAwait(true)).Status);

        Assert.Equal(OpStatus.Invalid, (await service.UpsertAsync(AdminCtx, Command("a", QuickReplyScope.Organization) with { TopicId = Guid.CreateVersion7() }).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, (await service.UpsertAsync(AdminCtx, Command("a", QuickReplyScope.Organization) with { TopicId = topic.TopicId }).ConfigureAwait(true)).Status);
        Assert.Equal(topic.TopicId, (await service.ListAsync(AgentCtx(s_a1)).ConfigureAwait(true)).QuickReplies.Single().TopicId);

        Assert.Equal(OpStatus.Ok, await service.DeleteTopicAsync(AdminCtx, topic.TopicId).ConfigureAwait(true));
        QuickReplyListResult after = await service.ListAsync(AgentCtx(s_a1)).ConfigureAwait(true);
        Assert.Null(after.QuickReplies.Single().TopicId);
        Assert.Empty(after.Topics);
        Assert.Equal(OpStatus.NotFound, await service.DeleteTopicAsync(AdminCtx, topic.TopicId).ConfigureAwait(true));

        Assert.All(_realtime.QuickReplyChanges, c =>
        {
            Assert.Equal(QuickReplyScope.Organization, c.Scope);
            Assert.Null(c.Owner);
        });
        Assert.Equal(3, _realtime.QuickReplyChanges.Count);
    }

    [Fact]
    public async Task Limits_AndOrganizationIsolation()
    {
        QuickReplyService service = await this.CreateAsync().ConfigureAwait(true);
        for (int i = 0; i < QuickReplyService.MaxPersonalQuickReplies; i++)
        {
            Assert.Equal(OpStatus.Ok, (await service.UpsertAsync(AgentCtx(s_a1), Command("p" + i, QuickReplyScope.Personal)).ConfigureAwait(true)).Status);
        }

        Assert.Equal(OpStatus.Invalid, (await service.UpsertAsync(AgentCtx(s_a1), Command("overflow", QuickReplyScope.Personal)).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, (await service.UpsertAsync(AgentCtx(s_a2), Command("p0", QuickReplyScope.Personal)).ConfigureAwait(true)).Status);

        Guid reply = (await service.UpsertAsync(AdminCtx, Command("shared", QuickReplyScope.Organization)).ConfigureAwait(true)).QuickReplyId;
        RequestContext foreign = Ctx(s_foreign, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationHandle, Permissions.OmnichannelQuickReplyManage);
        Assert.Empty((await service.ListAsync(foreign).ConfigureAwait(true)).QuickReplies);
        Assert.Equal(OpStatus.NotFound, await service.DeleteAsync(foreign, reply).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, (await service.UpsertAsync(foreign, Command("shared", QuickReplyScope.Organization)).ConfigureAwait(true)).Status);
    }

    private static UpsertQuickReplyTemplateCommand Command(string shortcut, QuickReplyScope scope)
        => new()
        {
            Scope = scope,
            Shortcut = shortcut,
            Title = "Chào khách",
            Body = "Xin chào {{contact.name}}",
        };

    private static RequestContext Ctx(MemberId member, params string[] permissions)
    {
        OrganizationId organization = member == s_foreign ? s_otherOrganization : s_organization;
        return new RequestContext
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

    [Fact]
    public async Task Attachments_OwnRoomlessUpload_IsAccepted_ForBothScopes()
    {
        QuickReplyService service = await this.CreateAsync().ConfigureAwait(true);
        Guid mine = await this.SeedUploadAsync(s_a1, StorageObjectPurpose.ChatAttachment, null).ConfigureAwait(true);
        Guid admins = await this.SeedUploadAsync(s_admin, StorageObjectPurpose.ChatAttachment, null).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, (await service.UpsertAsync(AgentCtx(s_a1), Command("p1", QuickReplyScope.Personal) with { AttachmentObjectIds = [mine] }).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, (await service.UpsertAsync(AdminCtx, Command("o1", QuickReplyScope.Organization) with { AttachmentObjectIds = [admins] }).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task Attachments_AnotherMembersRoomlessUpload_IsInvalid()
    {
        QuickReplyService service = await this.CreateAsync().ConfigureAwait(true);
        Guid theirs = await this.SeedUploadAsync(s_a1, StorageObjectPurpose.ChatAttachment, null).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, (await service.UpsertAsync(AdminCtx, Command("o1", QuickReplyScope.Organization) with { AttachmentObjectIds = [theirs] }).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await service.UpsertAsync(AgentCtx(s_a2), Command("p1", QuickReplyScope.Personal) with { AttachmentObjectIds = [theirs] }).ConfigureAwait(true)).Status);
        Assert.Empty((await service.ListAsync(AdminCtx).ConfigureAwait(true)).QuickReplies);
        Assert.Empty((await service.ListAsync(AgentCtx(s_a2)).ConfigureAwait(true)).QuickReplies);
    }

    [Fact]
    public async Task Attachments_RoomScopedChatAttachment_IsInvalid()
    {
        QuickReplyService service = await this.CreateAsync().ConfigureAwait(true);
        Guid scoped = await this.SeedUploadAsync(s_a1, StorageObjectPurpose.ChatAttachment, RoomId.NewVersion7()).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, (await service.UpsertAsync(AgentCtx(s_a1), Command("p1", QuickReplyScope.Personal) with { AttachmentObjectIds = [scoped] }).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task Attachments_NonChatAttachmentPurpose_IsInvalid()
    {
        QuickReplyService service = await this.CreateAsync().ConfigureAwait(true);
        Guid avatar = await this.SeedUploadAsync(s_a1, StorageObjectPurpose.RoomAvatar, null).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, (await service.UpsertAsync(AgentCtx(s_a1), Command("p1", QuickReplyScope.Personal) with { AttachmentObjectIds = [avatar] }).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task Attachments_StatusIsIndistinguishable()
    {
        QuickReplyService service = await this.CreateAsync().ConfigureAwait(true);
        Guid colleague = await this.SeedUploadAsync(s_a2, StorageObjectPurpose.ChatAttachment, null).ConfigureAwait(true);
        Guid foreign = await this.SeedObjectAsync(s_otherOrganization, "image/png", commit: true).ConfigureAwait(true);
        UpsertQuickReplyTemplateCommand template = Command("p1", QuickReplyScope.Personal);

        OpStatus colleagueStatus = (await service.UpsertAsync(AgentCtx(s_a1), template with { AttachmentObjectIds = [colleague] }).ConfigureAwait(true)).Status;
        OpStatus unknownStatus = (await service.UpsertAsync(AgentCtx(s_a1), template with { AttachmentObjectIds = [Guid.CreateVersion7()] }).ConfigureAwait(true)).Status;
        OpStatus foreignStatus = (await service.UpsertAsync(AgentCtx(s_a1), template with { AttachmentObjectIds = [foreign] }).ConfigureAwait(true)).Status;

        Assert.Equal(OpStatus.Invalid, colleagueStatus);
        Assert.Equal(unknownStatus, colleagueStatus);
        Assert.Equal(foreignStatus, colleagueStatus);
    }

    [Fact]
    public async Task Attachments_UpdateKeepsExistingColleagueAttachment_ButRejectsNewColleagueAttachment()
    {
        QuickReplyService service = await this.CreateAsync().ConfigureAwait(true);
        Guid adminsUpload = await this.SeedUploadAsync(s_admin, StorageObjectPurpose.ChatAttachment, null).ConfigureAwait(true);
        Guid thirdUpload = await this.SeedUploadAsync(s_a1, StorageObjectPurpose.ChatAttachment, null).ConfigureAwait(true);
        QuickReplyUpsertOutcome created = await service
            .UpsertAsync(AdminCtx, Command("o1", QuickReplyScope.Organization) with { AttachmentObjectIds = [adminsUpload] })
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, created.Status);
        RequestContext otherManager = Ctx(s_a2, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationHandle, Permissions.OmnichannelQuickReplyManage);
        UpsertQuickReplyTemplateCommand edit = Command("o1", QuickReplyScope.Organization) with { QuickReplyId = created.QuickReplyId, Title = "Tiêu đề mới" };

        Assert.Equal(OpStatus.Ok, (await service.UpsertAsync(otherManager, edit with { AttachmentObjectIds = [adminsUpload] }).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await service.UpsertAsync(otherManager, edit with { AttachmentObjectIds = [adminsUpload, thirdUpload] }).ConfigureAwait(true)).Status);

        QuickReplyRecord stored = Assert.Single((await service.ListAsync(AdminCtx).ConfigureAwait(true)).QuickReplies);
        Assert.Equal([adminsUpload], stored.AttachmentObjectIds);
    }

    private async Task<Guid> SeedUploadAsync(MemberId uploader, StorageObjectPurpose purpose, RoomId? room)
    {
        StorageObjectId id = StorageObjectId.NewVersion7();
        await _storage.CreatePendingObjectAsync(
            s_organization,
            new StorageObjectRecord
            {
                OrganizationId = s_organization,
                Id = id,
                UploaderId = uploader,
                RoomId = room,
                Purpose = purpose,
                ObjectKey = "k/" + id.Value.ToString("N"),
                OriginalFileName = "f",
                ContentType = "image/png",
                SizeBytes = 10,
                CreatedAt = _time.GetUtcNow(),
            }).ConfigureAwait(false);
        Assert.True(await _storage.CommitObjectAsync(s_organization, id, uploader, _time.GetUtcNow()).ConfigureAwait(false));
        return id.Value;
    }

    private async Task<Guid> SeedObjectAsync(OrganizationId organization, string contentType, bool commit)
    {
        StorageObjectId id = StorageObjectId.NewVersion7();
        MemberId uploader = organization == s_organization ? s_admin : s_foreign;
        await _storage.CreatePendingObjectAsync(
            organization,
            new StorageObjectRecord
            {
                OrganizationId = organization,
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
            Assert.True(await _storage.CommitObjectAsync(organization, id, uploader, _time.GetUtcNow()).ConfigureAwait(false));
        }

        return id.Value;
    }

    private async Task<QuickReplyService> CreateAsync()
    {
        if (_service is not null)
        {
            return _service;
        }

        await this.SeedMemberAsync(s_organization, s_admin).ConfigureAwait(false);
        await this.SeedMemberAsync(s_organization, s_a1).ConfigureAwait(false);
        await this.SeedMemberAsync(s_organization, s_a2).ConfigureAwait(false);
        await this.SeedMemberAsync(s_otherOrganization, s_foreign).ConfigureAwait(false);

        _service = new QuickReplyService(_store, _storage, _identity, _realtime, _time, NullLogger<QuickReplyService>.Instance);
        return _service;
    }

    private Task SeedMemberAsync(OrganizationId organization, MemberId member)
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
                Status = MemberStatus.Active,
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

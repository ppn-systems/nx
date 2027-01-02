// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel.Messaging;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Domain.Omnichannel.Routing;
using Nx.Host.Composition;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Omnichannel;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Messaging;

/// <summary>Outbound @mentions: accepted only for a known sender of the very group conversation on a channel whose capability row allows them; every other shape is Invalid before the claim.</summary>
public sealed class OmnichannelOutboundMentionServiceTests
{
    private static readonly OrganizationId s_organization = new(Guid.Parse("01930000-0000-7000-8000-00000000f001"));
    private static readonly OrganizationId s_otherOrganization = new(Guid.Parse("01930000-0000-7000-8000-00000000f002"));
    private static readonly MemberId s_agent = new(Guid.Parse("01930000-0000-7000-8000-00000000f101"));
    private static readonly Guid s_accountId = Guid.Parse("01930000-0000-7000-8000-00000000f201");
    private static readonly Guid s_groupId = Guid.Parse("01930000-0000-7000-8000-00000000f301");
    private static readonly Guid s_otherGroupId = Guid.Parse("01930000-0000-7000-8000-00000000f305");
    private static readonly Guid s_directId = Guid.Parse("01930000-0000-7000-8000-00000000f302");
    private static readonly Guid s_facebookAccountId = Guid.Parse("01930000-0000-7000-8000-00000000f202");
    private static readonly Guid s_facebookGroupId = Guid.Parse("01930000-0000-7000-8000-00000000f304");
    private static readonly Guid s_foreignGroupId = Guid.Parse("01930000-0000-7000-8000-00000000f303");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 20, 3, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryOmnichannelStore _store = new();
    private readonly RecordingOmnichannelRealtimeNotifier _realtime = new();
    private OmnichannelServices? _service;

    [Fact]
    public async Task Send_MentionOfAKnownSender_ReturnsOk_AndStoresTheMention()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);

        AppendMessageResult result = await service
            .Outbound.SendChannelMessageAsync(Handle(s_agent), Command(s_groupId, "@An xin chào", Mention("u-an", 0, 3)))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        _ = Assert.Single(_store.OutboundJobs);
        ChannelMention stored = Assert.Single(_store.MentionsOf(result.MessageId));
        Assert.Equal(new ChannelMention("u-an", 0, 3), stored);
    }

    [Fact]
    public async Task Send_MentionOfAStranger_ReturnsInvalid_NoJob_NoClaim()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);

        AppendMessageResult result = await service
            .Outbound.SendChannelMessageAsync(Handle(s_agent), Command(s_groupId, "@Lạ xin chào", Mention("u-stranger", 0, 3)))
            .ConfigureAwait(true);

        await this.AssertRefusedWithoutSideEffectsAsync(result).ConfigureAwait(true);
    }

    [Fact]
    public async Task Send_MentionOfASenderOfAnotherConversationOrOrganization_ReturnsInvalid()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);

        AppendMessageResult otherConversation = await service
            .Outbound.SendChannelMessageAsync(Handle(s_agent), Command(s_groupId, "@Bình xin chào", Mention("u-binh", 0, 6)))
            .ConfigureAwait(true);
        AppendMessageResult otherOrganization = await service
            .Outbound.SendChannelMessageAsync(Handle(s_agent), Command(s_groupId, "@Khác xin chào", Mention("u-foreign", 0, 5)))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, otherConversation.Status);
        Assert.Equal(OpStatus.Invalid, otherOrganization.Status);
        Assert.Empty(_store.OutboundJobs);
    }

    [Fact]
    public async Task Send_MentionOfAnErasedSender_ReturnsInvalid()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);

        // An erased sender keeps a pseudonymous id but no display name, so it is no longer a known sender.
        AppendMessageResult result = await service
            .Outbound.SendChannelMessageAsync(Handle(s_agent), Command(s_groupId, "@Ẩn xin chào", Mention("pseudonym-1", 0, 3)))
            .ConfigureAwait(true);

        await this.AssertRefusedWithoutSideEffectsAsync(result).ConfigureAwait(true);
    }

    [Fact]
    public async Task Send_MentionsInADirectConversation_ReturnsInvalid()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);

        AppendMessageResult result = await service
            .Outbound.SendChannelMessageAsync(Handle(s_agent), Command(s_directId, "@An xin chào", Mention("u-an", 0, 3)))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, result.Status);
        Assert.Empty(_store.OutboundJobs);
    }

    [Fact]
    public async Task Send_MentionsOnAFacebookConversation_ReturnsInvalid()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);

        AppendMessageResult result = await service
            .Outbound.SendChannelMessageAsync(Handle(s_agent), Command(s_facebookGroupId, "@An xin chào", Mention("u-an", 0, 3)))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, result.Status);
        Assert.Empty(_store.OutboundJobs);
    }

    [Fact]
    public async Task Send_MentionsWithAnAttachmentOrAQuote_ReturnsInvalid()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord inbound = _store.SeedMessage(Inbound(s_groupId, "u-an", "An"));

        AppendMessageResult withQuote = await service
            .Outbound.SendChannelMessageAsync(
                Handle(s_agent),
                new SendChannelMessageCommand(s_groupId, Guid.CreateVersion7(), "@An xin chào", Guid.Empty, inbound.Id, [new ChannelMention("u-an", 0, 3)]))
            .ConfigureAwait(true);
        AppendMessageResult withAttachment = await service
            .Outbound.SendChannelMessageAsync(
                Handle(s_agent),
                new SendChannelMessageCommand(s_groupId, Guid.CreateVersion7(), "@An xin chào", Guid.CreateVersion7(), Guid.Empty, [new ChannelMention("u-an", 0, 3)]))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, withQuote.Status);
        Assert.Equal(OpStatus.Invalid, withAttachment.Status);
        Assert.Empty(_store.OutboundJobs);
    }

    [Fact]
    public async Task Send_MentionsWithAnUntrimmedBody_ReturnsInvalid()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);

        // Offsets are only valid over the exact stored body; a trim would shift them.
        AppendMessageResult result = await service
            .Outbound.SendChannelMessageAsync(Handle(s_agent), Command(s_groupId, "  @An xin chào", Mention("u-an", 2, 3)))
            .ConfigureAwait(true);

        await this.AssertRefusedWithoutSideEffectsAsync(result).ConfigureAwait(true);
    }

    [Fact]
    public async Task Send_RetryWithTheSameClientMessageId_DoesNotDuplicateMentions()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        SendChannelMessageCommand command = Command(s_groupId, "@An xin chào", Mention("u-an", 0, 3));

        AppendMessageResult first = await service.Outbound.SendChannelMessageAsync(Handle(s_agent), command).ConfigureAwait(true);
        AppendMessageResult second = await service.Outbound.SendChannelMessageAsync(Handle(s_agent), command).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, first.Status);
        Assert.Equal(OpStatus.Ok, second.Status);
        Assert.Equal(first.MessageId, second.MessageId);
        _ = Assert.Single(_store.MentionsOf(first.MessageId));
        _ = Assert.Single(_store.OutboundJobs);
    }

    [Fact]
    public async Task Send_RepeatAfterAMentionedSenderIsNoLongerKnown_AnswersTheStoredMessage()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        Guid clientMessageId = Guid.CreateVersion7();
        AppendMessageResult first = await service
            .Outbound.SendChannelMessageAsync(Handle(s_agent), Command(s_groupId, "@An xin chào", Mention("u-an", 0, 3)) with { ClientMessageId = clientMessageId })
            .ConfigureAwait(true);

        // An erased sender reads as a stranger: the same repeat now names a person the conversation does not know.
        AppendMessageResult repeat = await service
            .Outbound.SendChannelMessageAsync(Handle(s_agent), Command(s_groupId, "@An xin chào", Mention("pseudonym-1", 0, 3)) with { ClientMessageId = clientMessageId })
            .ConfigureAwait(true);

        Assert.Equal((OpStatus.Ok, first.MessageId), (repeat.Status, repeat.MessageId));
        _ = Assert.Single(_store.OutboundJobs);
    }

    [Fact]
    public async Task Send_WithoutMentions_BehavesExactlyAsBefore()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);

        AppendMessageResult plain = await service
            .Outbound.SendChannelMessageAsync(Handle(s_agent), Command(s_groupId, "xin chào nhóm"))
            .ConfigureAwait(true);
        AppendMessageResult allText = await service
            .Outbound.SendChannelMessageAsync(Handle(s_agent), Command(s_groupId, "@all xin chào"))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, plain.Status);
        Assert.Equal(OpStatus.Ok, allText.Status);
        Assert.Empty(_store.MentionsOf(plain.MessageId));
        Assert.Empty(_store.MentionsOf(allText.MessageId));
        Assert.Equal(2, _store.OutboundJobs.Count);
    }

    private static SendChannelMessageCommand Command(Guid conversationId, string body, params ChannelMention[] mentions)
        => new(conversationId, Guid.CreateVersion7(), body, Guid.Empty, Guid.Empty, mentions);

    private static ChannelMention Mention(string providerUserId, int offset, int length) => new(providerUserId, offset, length);

    private static ChannelMessageRecord Inbound(Guid conversationId, string providerUserId, string displayName)
    {
        string id = Guid.NewGuid().ToString("N");
        return new ChannelMessageRecord
        {
            OrganizationId = s_organization,
            ConversationId = conversationId,
            Id = Guid.CreateVersion7(),
            Direction = MessageDirection.Inbound,
            Body = "nội dung",
            DeliveryState = DeliveryState.None,
            CreatedAt = new DateTimeOffset(2026, 12, 20, 3, 0, 0, TimeSpan.Zero),
            ProviderMessageId = "msg-" + id,
            ProviderCliMessageId = "cli-" + id,
            SenderProviderUserId = providerUserId,
            SenderDisplayName = displayName,
        };
    }

    private async Task AssertRefusedWithoutSideEffectsAsync(AppendMessageResult result)
    {
        Assert.Equal(OpStatus.Invalid, result.Status);
        Assert.Empty(_store.OutboundJobs);
        ConversationRecord? conversation = await _store.GetConversationAsync(s_organization, s_groupId).ConfigureAwait(true);
        Assert.Empty(conversation!.AssigneeMemberIds);
    }

    private static RequestContext Handle(MemberId member)
        => Ctx(member, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationHandle);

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

    private async Task<OmnichannelServices> CreateAsync()
    {
        if (_service is not null)
        {
            return _service;
        }

        await this.SeedMemberAsync(s_agent, s_organization).ConfigureAwait(false);
        _store.SeedAccount(new ChannelAccountRecord
        {
            OrganizationId = s_organization,
            Id = s_accountId,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Shop",
            State = ChannelAccountState.Active,
            CreatedByMemberId = s_agent,
            CreatedAt = _time.GetUtcNow(),
            UpdatedAt = _time.GetUtcNow(),
        });
        _store.SeedAccount(new ChannelAccountRecord
        {
            OrganizationId = s_organization,
            Id = s_facebookAccountId,
            Kind = ChannelKind.FacebookPage,
            DisplayName = "Page",
            State = ChannelAccountState.Active,
            CreatedByMemberId = s_agent,
            CreatedAt = _time.GetUtcNow(),
            UpdatedAt = _time.GetUtcNow(),
        });
        _store.SeedConversation(this.Conversation(s_organization, s_groupId, ChannelConversationKind.Group, [], s_accountId), "Nhóm bán hàng");
        _store.SeedConversation(this.Conversation(s_organization, s_facebookGroupId, ChannelConversationKind.Group, [], s_facebookAccountId), "Nhóm Facebook");
        _store.SeedConversation(this.Conversation(s_organization, s_directId, ChannelConversationKind.Direct, [s_agent.Value], s_accountId), "Khách");
        _store.SeedConversation(this.Conversation(s_organization, s_otherGroupId, ChannelConversationKind.Group, [], s_accountId), "Nhóm thứ hai");
        _ = _store.SeedMessage(Inbound(s_groupId, "u-an", "An"));
        _ = _store.SeedMessage(Inbound(s_groupId, "pseudonym-1", string.Empty));
        _ = _store.SeedMessage(Inbound(s_otherGroupId, "u-binh", "Bình"));
        _store.SeedConversation(this.Conversation(s_otherOrganization, s_foreignGroupId, ChannelConversationKind.Group, [], s_accountId), "Nhóm khác");
        _ = _store.SeedMessage(Inbound(s_foreignGroupId, "u-foreign", "Khác") with { OrganizationId = s_otherOrganization });
        InMemoryRoutingStore routing = new(_store, _time);
        foreach (Guid accountId in new[] { s_accountId, s_facebookAccountId })
        {
            RoutingSettings selfClaim = RoutingSettings.CreateDefault(accountId) with { Mode = RoutingMode.SelfClaim, AutoAssignFirstReplier = true };
            _ = await routing.SaveSettingsAsync(s_organization, selfClaim, [], false, s_agent).ConfigureAwait(false);
        }

        _service = OmnichannelServiceComposer.Create(_store, _identity, _realtime, _time, routing);
        return _service;
    }

    private ConversationRecord Conversation(OrganizationId organization, Guid id, ChannelConversationKind kind, System.Collections.Generic.IReadOnlyList<Guid> assignees, Guid accountId)
        => new()
        {
            OrganizationId = organization,
            Id = id,
            ChannelAccountId = accountId,
            ContactId = Guid.CreateVersion7(),
            ProviderThreadId = "thread-" + id.ToString("N"),
            State = ConversationState.Open,
            AssigneeMemberIds = assignees,
            Kind = kind,
            CreatedAt = _time.GetUtcNow(),
            UpdatedAt = _time.GetUtcNow(),
        };

    private Task SeedMemberAsync(MemberId member, OrganizationId organization)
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

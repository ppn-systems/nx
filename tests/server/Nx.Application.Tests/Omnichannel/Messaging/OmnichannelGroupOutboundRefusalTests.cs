// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel.Commands;
using Nx.Abstractions.Omnichannel.Messaging;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Domain.Omnichannel.Routing;
using Nx.Domain.Storage;
using Nx.Host.Composition;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Omnichannel;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Messaging;

/// <summary>Agent send, quote, attachment and reaction reach a group of a channel that supports groups; recall is accepted for a group of such a channel and carries the group kind; seen on a Zalo group is queued with the group kind; groups of other channels stay refused.</summary>
public sealed class OmnichannelGroupOutboundRefusalTests
{
    private static readonly OrganizationId s_organization = new(Guid.Parse("01930000-0000-7000-8000-00000000f001"));
    private static readonly OrganizationId s_otherOrganization = new(Guid.Parse("01930000-0000-7000-8000-00000000f002"));
    private static readonly MemberId s_agent = new(Guid.Parse("01930000-0000-7000-8000-00000000f101"));
    private static readonly Guid s_accountId = Guid.Parse("01930000-0000-7000-8000-00000000f201");
    private static readonly Guid s_groupId = Guid.Parse("01930000-0000-7000-8000-00000000f301");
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
    public async Task SendChannelMessage_ToAZaloGroup_ReturnsOk_QueuesOneJob_AndClaimsTheAssignee()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);

        AppendMessageResult result = await service
            .Outbound.SendChannelMessageAsync(Handle(s_agent), new SendChannelMessageCommand(s_groupId, Guid.CreateVersion7(), "xin chào nhóm", Guid.Empty, Guid.Empty, []))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        _ = Assert.Single(_store.OutboundJobs);
        ConversationRecord group = (await _store.GetConversationAsync(s_organization, s_groupId).ConfigureAwait(true))!;
        Assert.Equal([s_agent.Value], group.AssigneeMemberIds);
    }

    [Fact]
    public async Task SendChannelMessage_QuotingAGroupMessage_ReturnsOk_QueuesOneJob()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord inbound = _store.SeedMessage(Message(s_groupId, MessageDirection.Inbound, null));

        AppendMessageResult result = await service
            .Outbound.SendChannelMessageAsync(Handle(s_agent), new SendChannelMessageCommand(s_groupId, Guid.CreateVersion7(), "trả lời", Guid.Empty, inbound.Id, []))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        OutboundJobRecord job = Assert.Single(_store.OutboundJobs);
        Assert.Equal(s_groupId, job.ConversationId);
    }

    [Fact]
    public async Task SendChannelMessage_ImageToAGroup_ReturnsOk_QueuesOneJob()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        StorageObjectId media = StorageObjectId.NewVersion7();
        _store.SeedMediaObject(new StorageObjectRecord
        {
            OrganizationId = s_organization,
            Id = media,
            UploaderId = s_agent,
            RoomId = null,
            Purpose = StorageObjectPurpose.ChatAttachment,
            ObjectKey = StorageDomainPolicy.BuildObjectKey(s_organization, StorageObjectPurpose.ChatAttachment, media),
            OriginalFileName = "x.bin",
            ContentType = "image/png",
            SizeBytes = 7,
            Status = StorageObjectStatus.Committed,
            CreatedAt = _time.GetUtcNow(),
        });

        AppendMessageResult result = await service
            .Outbound.SendChannelMessageAsync(Handle(s_agent), new SendChannelMessageCommand(s_groupId, Guid.CreateVersion7(), string.Empty, media.Value, Guid.Empty, []))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        _ = Assert.Single(_store.OutboundJobs);
    }

    [Fact]
    public async Task SendChannelMessage_ToAFacebookGroup_ReturnsInvalid_AndCreatesNothing()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);

        AppendMessageResult result = await service
            .Outbound.SendChannelMessageAsync(Handle(s_agent), new SendChannelMessageCommand(s_facebookGroupId, Guid.CreateVersion7(), "xin chào nhóm", Guid.Empty, Guid.Empty, []))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, result.Status);
        Assert.Empty(_store.OutboundJobs);
        ConversationRecord group = (await _store.GetConversationAsync(s_organization, s_facebookGroupId).ConfigureAwait(true))!;
        Assert.Empty(group.AssigneeMemberIds);
        Assert.Equal(0, group.LastSeq);
    }

    [Fact]
    public async Task SendChannelMessage_ToAGroupOfAnotherOrganization_StillReturnsNotFound()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);

        AppendMessageResult result = await service
            .Outbound.SendChannelMessageAsync(Handle(s_agent), new SendChannelMessageCommand(s_foreignGroupId, Guid.CreateVersion7(), "xin chào", Guid.Empty, Guid.Empty, []))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, result.Status);
    }

    [Fact]
    public async Task AddInternalNote_OnAGroup_IsAccepted()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);

        AppendMessageResult result = await service
            .Outbound.AddInternalNoteAsync(Ctx(s_agent, Permissions.OmnichannelConversationRead, Permissions.OmnichannelNoteWrite), s_groupId, Guid.CreateVersion7(), "ghi chú nội bộ")
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        Assert.Empty(_store.OutboundJobs);
    }

    [Fact]
    public async Task SetChannelMessageReaction_OnAZaloGroupMessage_ReturnsOk_AndEnqueuesOneReactJob()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord inbound = _store.SeedMessage(Message(s_groupId, MessageDirection.Inbound, null));

        Assert.Equal(OpStatus.Ok, await service.MessageActions.SetChannelMessageReactionAsync(Assigner(s_agent), s_groupId, inbound.Id, Reaction.Heart).ConfigureAwait(true));

        OutboundJobRecord job = Assert.Single(_store.OutboundJobs);
        Assert.Equal(OutboundJobKind.React, job.Kind);
        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task SetChannelMessageReaction_OnAFacebookGroupMessage_ReturnsInvalid_AndQueuesNoJob()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord inbound = _store.SeedMessage(Message(s_facebookGroupId, MessageDirection.Inbound, null));

        Assert.Equal(OpStatus.Invalid, await service.MessageActions.SetChannelMessageReactionAsync(Assigner(s_agent), s_facebookGroupId, inbound.Id, Reaction.Heart).ConfigureAwait(true));
        Assert.Empty(_store.OutboundJobs);
    }

    [Fact]
    public async Task Recall_OnAZaloGroupMessageSentByTheCaller_ReturnsOk_AndQueuesOneRecallCommandWithGroupKind()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord sent = _store.SeedMessage(Message(s_groupId, MessageDirection.Outbound, s_agent));

        Assert.Equal(OpStatus.Ok, await service.MessageActions.RecallMessageAsync(Handle(s_agent), s_groupId, sent.Id).ConfigureAwait(true));

        ConnectorCommandRecord command = Assert.Single(_store.Commands);
        Assert.Equal(ConnectorCommandKind.Recall, command.Kind);
        ThreadActionRequest? request = JsonSerializer.Deserialize(command.PayloadJson, ConnectorCommandJsonContext.Default.ThreadActionRequest);
        Assert.NotNull(request);
        Assert.Equal(ChannelConversationKind.Group, request.Kind);
        Assert.Equal("thread-" + s_groupId.ToString("N"), request.ThreadId);
        Assert.DoesNotContain("nội dung", command.PayloadJson, StringComparison.Ordinal);
        Assert.Empty(_store.OutboundJobs);
    }

    [Fact]
    public async Task Recall_OnAGroupMessageSentByAnotherAgent_ReturnsForbidden_WithoutAssign()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        MemberId other = new(Guid.Parse("01930000-0000-7000-8000-00000000f102"));
        await this.SeedMemberAsync(other).ConfigureAwait(true);
        ChannelMessageRecord sent = _store.SeedMessage(Message(s_groupId, MessageDirection.Outbound, s_agent));

        Assert.Equal(OpStatus.Forbidden, await service.MessageActions.RecallMessageAsync(Handle(other), s_groupId, sent.Id).ConfigureAwait(true));
        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task Recall_OnAGroupMessageOlderThanTheWindow_ReturnsInvalid_AndQueuesNoCommand()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord sent = _store.SeedMessage(Message(s_groupId, MessageDirection.Outbound, s_agent));
        _time.Advance(ChannelCapabilitiesTable.For(ChannelKind.ZaloPersonal).Recall!.Window + TimeSpan.FromSeconds(1));

        Assert.Equal(OpStatus.Invalid, await service.MessageActions.RecallMessageAsync(Handle(s_agent), s_groupId, sent.Id).ConfigureAwait(true));
        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task Recall_OnAFacebookGroupMessage_ReturnsInvalid_AndQueuesNoCommand()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord sent = _store.SeedMessage(Message(s_facebookGroupId, MessageDirection.Outbound, s_agent));

        Assert.Equal(OpStatus.Invalid, await service.MessageActions.RecallMessageAsync(Handle(s_agent), s_facebookGroupId, sent.Id).ConfigureAwait(true));
        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task Recall_OnADirectMessage_QueuesCommandWithDirectKind()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord sent = _store.SeedMessage(Message(s_directId, MessageDirection.Outbound, s_agent));

        Assert.Equal(OpStatus.Ok, await service.MessageActions.RecallMessageAsync(Handle(s_agent), s_directId, sent.Id).ConfigureAwait(true));

        ConnectorCommandRecord command = Assert.Single(_store.Commands);
        ThreadActionRequest? request = JsonSerializer.Deserialize(command.PayloadJson, ConnectorCommandJsonContext.Default.ThreadActionRequest);
        Assert.Equal(ChannelConversationKind.Direct, request?.Kind);
        Assert.Contains("\"kind\":0", command.PayloadJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MarkRead_OnAZaloGroup_AdvancesReadAndQueuesOneSeenCommandWithGroupKind()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord inbound = _store.SeedMessage(Message(s_groupId, MessageDirection.Inbound, null));

        Assert.Equal(OpStatus.Ok, await service.MessageActions.MarkReadAsync(Assigner(s_agent), s_groupId, inbound.Seq).ConfigureAwait(true));

        ConnectorCommandRecord command = Assert.Single(_store.Commands);
        Assert.Equal(ConnectorCommandKind.Seen, command.Kind);
        ThreadActionRequest? request = JsonSerializer.Deserialize(command.PayloadJson, ConnectorCommandJsonContext.Default.ThreadActionRequest);
        Assert.NotNull(request);
        Assert.Equal(ChannelConversationKind.Group, request.Kind);
        Assert.Equal("thread-" + s_groupId.ToString("N"), request.ThreadId);
        Assert.Equal(inbound.ProviderMessageId, request.MsgId);
        Assert.Contains("\"kind\":1", command.PayloadJson, StringComparison.Ordinal);
        Assert.DoesNotContain("nội dung", command.PayloadJson, StringComparison.Ordinal);
        ConversationSummary? summary = await _store.GetConversationSummaryAsync(s_organization, s_agent, s_groupId).ConfigureAwait(true);
        Assert.Equal(inbound.Seq, summary!.LastReadSeq);
    }

    [Fact]
    public async Task MarkRead_OnAFacebookGroup_AdvancesReadButQueuesNoSeenCommand()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord inbound = _store.SeedMessage(Message(s_facebookGroupId, MessageDirection.Inbound, null));

        Assert.Equal(OpStatus.Ok, await service.MessageActions.MarkReadAsync(Assigner(s_agent), s_facebookGroupId, inbound.Seq).ConfigureAwait(true));

        Assert.Empty(_store.Commands);
        ConversationSummary? summary = await _store.GetConversationSummaryAsync(s_organization, s_agent, s_facebookGroupId).ConfigureAwait(true);
        Assert.Equal(inbound.Seq, summary!.LastReadSeq);
    }

    [Fact]
    public async Task MarkRead_OnADirectConversation_QueuesSeenWithDirectKind()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord inbound = _store.SeedMessage(Message(s_directId, MessageDirection.Inbound, null));

        Assert.Equal(OpStatus.Ok, await service.MessageActions.MarkReadAsync(Handle(s_agent), s_directId, inbound.Seq).ConfigureAwait(true));

        ConnectorCommandRecord command = Assert.Single(_store.Commands);
        Assert.Equal(ConnectorCommandKind.Seen, command.Kind);
        ThreadActionRequest? request = JsonSerializer.Deserialize(command.PayloadJson, ConnectorCommandJsonContext.Default.ThreadActionRequest);
        Assert.Equal(ChannelConversationKind.Direct, request?.Kind);
    }

    [Fact]
    public async Task SendChannelMessage_ToADirectConversation_StillSucceeds()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);

        AppendMessageResult result = await service
            .Outbound.SendChannelMessageAsync(Handle(s_agent), new SendChannelMessageCommand(s_directId, Guid.CreateVersion7(), "xin chào", Guid.Empty, Guid.Empty, []))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        _ = Assert.Single(_store.OutboundJobs);
    }

    private static RequestContext Handle(MemberId member)
        => Ctx(member, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationHandle);

    private static RequestContext Assigner(MemberId member)
        => Ctx(member, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationHandle, Permissions.OmnichannelConversationAssign);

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

    private static ChannelMessageRecord Message(Guid conversationId, MessageDirection direction, MemberId? sender)
    {
        string id = Guid.NewGuid().ToString("N");
        return new ChannelMessageRecord
        {
            OrganizationId = s_organization,
            ConversationId = conversationId,
            Id = Guid.CreateVersion7(),
            Direction = direction,
            SenderMemberId = sender?.Value,
            ClientMessageId = sender is null ? null : Guid.CreateVersion7(),
            Body = "nội dung",
            DeliveryState = direction == MessageDirection.Outbound ? DeliveryState.Sent : DeliveryState.None,
            CreatedAt = new DateTimeOffset(2026, 12, 20, 3, 0, 0, TimeSpan.Zero),
            ProviderMessageId = "msg-" + id,
            ProviderCliMessageId = "cli-" + id,
        };
    }

    private async Task<OmnichannelServices> CreateAsync()
    {
        if (_service is not null)
        {
            return _service;
        }

        await this.SeedMemberAsync(s_agent).ConfigureAwait(false);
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
        _store.SeedConversation(this.Conversation(s_organization, s_groupId, ChannelConversationKind.Group, []), "Nhóm bán hàng");
        _store.SeedConversation(this.Conversation(s_organization, s_facebookGroupId, ChannelConversationKind.Group, [], s_facebookAccountId), "Nhóm Facebook");
        _store.SeedConversation(this.Conversation(s_organization, s_directId, ChannelConversationKind.Direct, [s_agent.Value]), "Khách");
        _store.SeedConversation(this.Conversation(s_otherOrganization, s_foreignGroupId, ChannelConversationKind.Group, []), "Nhóm khác");
        InMemoryRoutingStore routing = new(_store, _time);
        foreach (Guid accountId in new[] { s_accountId, s_facebookAccountId })
        {
            RoutingSettings selfClaim = RoutingSettings.CreateDefault(accountId) with { Mode = RoutingMode.SelfClaim, AutoAssignFirstReplier = true };
            _ = await routing.SaveSettingsAsync(s_organization, selfClaim, [], false, s_agent).ConfigureAwait(false);
        }

        _service = OmnichannelServiceComposer.Create(_store, _identity, _realtime, _time, routing);
        return _service;
    }

    private ConversationRecord Conversation(OrganizationId organization, Guid id, ChannelConversationKind kind, System.Collections.Generic.IReadOnlyList<Guid> assignees, Guid? accountId = null)
        => new()
        {
            OrganizationId = organization,
            Id = id,
            ChannelAccountId = accountId ?? s_accountId,
            ContactId = Guid.CreateVersion7(),
            ProviderThreadId = "thread-" + id.ToString("N"),
            State = ConversationState.Open,
            AssigneeMemberIds = assignees,
            Kind = kind,
            CreatedAt = _time.GetUtcNow(),
            UpdatedAt = _time.GetUtcNow(),
        };

    private Task SeedMemberAsync(MemberId member, OrganizationId? organization = null)
        => _identity.CreateProvisionedMemberAsync(
            organization ?? s_organization,
            new MemberRecord
            {
                OrganizationId = organization ?? s_organization,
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
                OrganizationId = organization ?? s_organization,
                Id = Guid.CreateVersion7(),
                ActorMemberId = member,
                TargetMemberId = member,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = _time.GetUtcNow(),
            });
}

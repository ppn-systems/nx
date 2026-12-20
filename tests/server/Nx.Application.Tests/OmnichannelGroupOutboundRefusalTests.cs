// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Application.Omnichannel;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>Every agent outbound action on a group conversation is refused until the group reply prompt lands.</summary>
public sealed class OmnichannelGroupOutboundRefusalTests
{
    private static readonly OrganizationId s_organization = new(Guid.Parse("01930000-0000-7000-8000-00000000f001"));
    private static readonly OrganizationId s_otherOrganization = new(Guid.Parse("01930000-0000-7000-8000-00000000f002"));
    private static readonly MemberId s_agent = new(Guid.Parse("01930000-0000-7000-8000-00000000f101"));
    private static readonly Guid s_accountId = Guid.Parse("01930000-0000-7000-8000-00000000f201");
    private static readonly Guid s_groupId = Guid.Parse("01930000-0000-7000-8000-00000000f301");
    private static readonly Guid s_directId = Guid.Parse("01930000-0000-7000-8000-00000000f302");
    private static readonly Guid s_foreignGroupId = Guid.Parse("01930000-0000-7000-8000-00000000f303");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 20, 3, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryOmnichannelStore _store = new();
    private readonly RecordingOmnichannelRealtimeNotifier _realtime = new();
    private OmnichannelService? _service;

    [Fact]
    public async Task SendChannelMessage_ToAGroup_ReturnsInvalid_AndCreatesNothing()
    {
        OmnichannelService service = await this.CreateAsync().ConfigureAwait(true);

        AppendMessageResult result = await service
            .SendChannelMessageAsync(Handle(s_agent), new SendChannelMessageCommand(s_groupId, Guid.CreateVersion7(), "xin chào nhóm", Guid.Empty, Guid.Empty))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, result.Status);
        Assert.Empty(_store.OutboundJobs);
        ConversationRecord group = (await _store.GetConversationAsync(s_organization, s_groupId).ConfigureAwait(true))!;
        Assert.Empty(group.AssigneeMemberIds);
        Assert.Equal(0, group.LastSeq);
    }

    [Fact]
    public async Task SendChannelMessage_ToAGroupOfAnotherOrganization_StillReturnsNotFound()
    {
        OmnichannelService service = await this.CreateAsync().ConfigureAwait(true);

        AppendMessageResult result = await service
            .SendChannelMessageAsync(Handle(s_agent), new SendChannelMessageCommand(s_foreignGroupId, Guid.CreateVersion7(), "xin chào", Guid.Empty, Guid.Empty))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, result.Status);
    }

    [Fact]
    public async Task AddInternalNote_OnAGroup_IsAccepted()
    {
        OmnichannelService service = await this.CreateAsync().ConfigureAwait(true);

        AppendMessageResult result = await service
            .AddInternalNoteAsync(Ctx(s_agent, Permissions.OmnichannelConversationRead, Permissions.OmnichannelNoteWrite), s_groupId, Guid.CreateVersion7(), "ghi chú nội bộ")
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        Assert.Empty(_store.OutboundJobs);
    }

    [Fact]
    public async Task React_OnAGroup_ReturnsInvalid_AndQueuesNoJob()
    {
        OmnichannelService service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord inbound = _store.SeedMessage(Message(s_groupId, MessageDirection.Inbound, null));

        Assert.Equal(OpStatus.Invalid, await service.ReactMessageAsync(Handle(s_agent), s_groupId, inbound.Id, Reaction.Heart).ConfigureAwait(true));
        Assert.Empty(_store.OutboundJobs);
        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task Recall_OnAGroup_ReturnsInvalid_AndQueuesNoCommand()
    {
        OmnichannelService service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord sent = _store.SeedMessage(Message(s_groupId, MessageDirection.Outbound, s_agent));

        Assert.Equal(OpStatus.Invalid, await service.RecallMessageAsync(Handle(s_agent), s_groupId, sent.Id).ConfigureAwait(true));
        Assert.Empty(_store.Commands);
        Assert.Empty(_store.OutboundJobs);
    }

    [Fact]
    public async Task MarkRead_OnAGroup_AdvancesReadButQueuesNoSeenCommand()
    {
        OmnichannelService service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord inbound = _store.SeedMessage(Message(s_groupId, MessageDirection.Inbound, null));

        Assert.Equal(OpStatus.Ok, await service.MarkReadAsync(Handle(s_agent), s_groupId, inbound.Seq).ConfigureAwait(true));

        Assert.Empty(_store.Commands);
        ConversationSummary? summary = await _store.GetConversationSummaryAsync(s_organization, s_agent, s_groupId).ConfigureAwait(true);
        Assert.Equal(inbound.Seq, summary!.LastReadSeq);
    }

    [Fact]
    public async Task MarkRead_OnADirectConversation_StillQueuesSeen()
    {
        OmnichannelService service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord inbound = _store.SeedMessage(Message(s_directId, MessageDirection.Inbound, null));

        Assert.Equal(OpStatus.Ok, await service.MarkReadAsync(Handle(s_agent), s_directId, inbound.Seq).ConfigureAwait(true));

        _ = Assert.Single(_store.Commands);
    }

    [Fact]
    public async Task SendChannelMessage_ToADirectConversation_StillSucceeds()
    {
        OmnichannelService service = await this.CreateAsync().ConfigureAwait(true);

        AppendMessageResult result = await service
            .SendChannelMessageAsync(Handle(s_agent), new SendChannelMessageCommand(s_directId, Guid.CreateVersion7(), "xin chào", Guid.Empty, Guid.Empty))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        _ = Assert.Single(_store.OutboundJobs);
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

    private async Task<OmnichannelService> CreateAsync()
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
        _store.SeedConversation(this.Conversation(s_organization, s_groupId, ChannelConversationKind.Group, []), "Nhóm bán hàng");
        _store.SeedConversation(this.Conversation(s_organization, s_directId, ChannelConversationKind.Direct, [s_agent.Value]), "Khách");
        _store.SeedConversation(this.Conversation(s_otherOrganization, s_foreignGroupId, ChannelConversationKind.Group, []), "Nhóm khác");
        _service = OmnichannelServiceComposer.Create(_store, _identity, _realtime, _time, new InMemoryRoutingStore(_store, _time));
        return _service;
    }

    private ConversationRecord Conversation(OrganizationId organization, Guid id, ChannelConversationKind kind, System.Collections.Generic.IReadOnlyList<Guid> assignees)
        => new()
        {
            OrganizationId = organization,
            Id = id,
            ChannelAccountId = s_accountId,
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

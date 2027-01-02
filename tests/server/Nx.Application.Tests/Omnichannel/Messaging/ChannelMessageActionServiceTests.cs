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
using Nx.Application.Omnichannel.Messaging;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Host.Composition;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Omnichannel;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Messaging;

/// <summary>Quote, recall, reaction, typing and seen rules of <see cref="OmnichannelServices"/>.</summary>
public sealed class ChannelMessageActionServiceTests
{
    private static readonly OrganizationId s_organization = new(Guid.Parse("01930000-0000-7000-8000-00000000e001"));
    private static readonly MemberId s_agent = new(Guid.Parse("01930000-0000-7000-8000-00000000e101"));
    private static readonly MemberId s_otherAgent = new(Guid.Parse("01930000-0000-7000-8000-00000000e102"));
    private static readonly MemberId s_supervisor = new(Guid.Parse("01930000-0000-7000-8000-00000000e103"));
    private static readonly Guid s_accountId = Guid.Parse("01930000-0000-7000-8000-00000000e201");
    private static readonly Guid s_conversationId = Guid.Parse("01930000-0000-7000-8000-00000000e301");
    private static readonly Guid s_otherConversationId = Guid.Parse("01930000-0000-7000-8000-00000000e302");
    private static readonly Guid s_facebookAccountId = Guid.Parse("01930000-0000-7000-8000-00000000e202");
    private static readonly Guid s_facebookConversationId = Guid.Parse("01930000-0000-7000-8000-00000000e303");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 3, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryOmnichannelStore _store = new();
    private readonly RecordingOmnichannelRealtimeNotifier _realtime = new();
    private OmnichannelServices? _service;

    [Fact]
    public async Task EveryAction_WithoutHandlePermission_IsForbidden()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord sent = this.SeedSent(s_agent);
        RequestContext none = Ctx(s_agent);

        Assert.Equal(OpStatus.Forbidden, await service.MessageActions.SetChannelMessageReactionAsync(none, s_conversationId, sent.Id, Reaction.Heart).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, await service.MessageActions.RecallMessageAsync(Ctx(s_agent, Permissions.OmnichannelConversationRead), s_conversationId, sent.Id).ConfigureAwait(true));
        Assert.Empty(_store.OutboundJobs);
        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task React_QueuesJob_ForInboundAndOutbound_ButNeverForNotesNorWithoutProviderIds()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord inbound = this.SeedMessage(MessageDirection.Inbound, null, DeliveryState.None);
        ChannelMessageRecord sent = this.SeedSent(s_agent);
        ChannelMessageRecord note = this.SeedMessage(MessageDirection.InternalNote, s_agent, DeliveryState.None, providerIds: false);
        ChannelMessageRecord noCli = _store.SeedMessage(this.Message(MessageDirection.Inbound, null, DeliveryState.None) with { ProviderCliMessageId = null });

        Assert.Equal(OpStatus.Ok, await service.MessageActions.SetChannelMessageReactionAsync(Handle(s_agent), s_conversationId, inbound.Id, Reaction.Heart).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await service.MessageActions.SetChannelMessageReactionAsync(Handle(s_agent), s_conversationId, sent.Id, Reaction.Like).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await service.MessageActions.SetChannelMessageReactionAsync(Handle(s_agent), s_conversationId, note.Id, Reaction.Heart).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await service.MessageActions.SetChannelMessageReactionAsync(Handle(s_agent), s_conversationId, noCli.Id, Reaction.Heart).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await service.MessageActions.SetChannelMessageReactionAsync(Handle(s_agent), s_conversationId, inbound.Id, Reaction.None).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await service.MessageActions.SetChannelMessageReactionAsync(Handle(s_agent), s_conversationId, inbound.Id, (Reaction)99).ConfigureAwait(true));

        Assert.Equal(2, _store.OutboundJobs.Count);
        Assert.All(_store.OutboundJobs, j => Assert.Equal(OutboundJobKind.React, j.Kind));
        Assert.Contains(_store.OutboundJobs, j => j.Reaction == Reaction.Heart && j.MessageId == inbound.Id);
    }

    [Fact]
    public async Task SetChannelMessageReaction_TheLastDefinedKind_QueuesOneReactionJobWithThatKind()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord inbound = this.SeedMessage(MessageDirection.Inbound, null, DeliveryState.None);

        Assert.Equal(OpStatus.Ok, await service.MessageActions.SetChannelMessageReactionAsync(Handle(s_agent), s_conversationId, inbound.Id, Reaction.Angry).ConfigureAwait(true));

        Assert.All(_store.OutboundJobs, j => Assert.Equal((OutboundJobKind.React, Reaction.Angry), (j.Kind, j.Reaction)));
        _ = Assert.Single(_store.OutboundJobs);
    }

    [Fact]
    public async Task React_ByCallerWhoIsNeitherAssigneeNorAssigner_IsForbidden()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord inbound = this.SeedMessage(MessageDirection.Inbound, null, DeliveryState.None);

        Assert.Equal(OpStatus.Forbidden, await service.MessageActions.SetChannelMessageReactionAsync(Handle(s_otherAgent), s_conversationId, inbound.Id, Reaction.Heart).ConfigureAwait(true));
        Assert.Empty(_store.OutboundJobs);
    }

    [Fact]
    public async Task QuotedReply_RefusesNotesOtherConversationsRecalledAndUnaddressableMessages()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord note = this.SeedMessage(MessageDirection.InternalNote, s_agent, DeliveryState.None, providerIds: false);
        ChannelMessageRecord foreign = _store.SeedMessage(this.Message(MessageDirection.Inbound, null, DeliveryState.None) with { ConversationId = s_otherConversationId });
        ChannelMessageRecord recalled = _store.SeedMessage(this.Message(MessageDirection.Inbound, null, DeliveryState.None) with { RecalledAt = _time.GetUtcNow() });
        ChannelMessageRecord noCli = _store.SeedMessage(this.Message(MessageDirection.Inbound, null, DeliveryState.None) with { ProviderCliMessageId = null });

        foreach (ChannelMessageRecord target in new[] { note, foreign, recalled, noCli })
        {
            AppendMessageResult result = await service
                .Outbound.SendChannelMessageAsync(Handle(s_agent), new SendChannelMessageCommand(s_conversationId, Guid.CreateVersion7(), "trả lời", Guid.Empty, target.Id, []))
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.Invalid, result.Status);
        }

        Assert.Empty(_store.OutboundJobs);
    }

    [Fact]
    public async Task QuotedReply_ToValidMessage_StoresQuoteOnTheOutboundMessage()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord inbound = this.SeedMessage(MessageDirection.Inbound, null, DeliveryState.None);

        AppendMessageResult result = await service
            .Outbound.SendChannelMessageAsync(Handle(s_agent), new SendChannelMessageCommand(s_conversationId, Guid.CreateVersion7(), "dạ vâng", Guid.Empty, inbound.Id, []))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        ChannelMessageRecord stored = (await _store.GetMessageAsync(s_organization, result.MessageId).ConfigureAwait(true))!;
        Assert.Equal(inbound.Id, stored.QuotedMessageId);
        _ = Assert.Single(_store.OutboundJobs);
    }

    [Fact]
    public async Task Read_ByAssignee_EnqueuesSeenOncePerWindow_ForLatestInbound()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord first = this.SeedMessage(MessageDirection.Inbound, null, DeliveryState.None);
        ChannelMessageRecord second = this.SeedMessage(MessageDirection.Inbound, null, DeliveryState.None);

        Assert.Equal(OpStatus.Ok, await service.MessageActions.MarkReadAsync(Handle(s_agent), s_conversationId, first.Seq).ConfigureAwait(true));
        ConnectorCommandRecord seen = Assert.Single(_store.Commands);
        Assert.Equal(ConnectorCommandKind.Seen, seen.Kind);
        Assert.Contains(first.ProviderMessageId!, seen.PayloadJson, StringComparison.Ordinal);
        string thread = "thread-" + s_conversationId.ToString("N");
        Assert.Equal($"{{\"threadId\":\"{thread}\",\"kind\":0,\"msgId\":\"{first.ProviderMessageId}\"}}", seen.PayloadJson);
        Assert.Equal(
            new ThreadActionRequest(thread, ChannelConversationKind.Direct, first.ProviderMessageId),
            JsonSerializer.Deserialize(seen.PayloadJson, ConnectorCommandJsonContext.Default.ThreadActionRequest));

        // Within the window a further advance is throttled; after it, the next seen targets the newest inbound.
        Assert.Equal(OpStatus.Ok, await service.MessageActions.MarkReadAsync(Handle(s_agent), s_conversationId, second.Seq).ConfigureAwait(true));
        _ = Assert.Single(_store.Commands);

        ChannelMessageRecord third = this.SeedMessage(MessageDirection.Inbound, null, DeliveryState.None);
        _time.Advance(ChannelMessageActionService.SeenThrottle);
        Assert.Equal(OpStatus.Ok, await service.MessageActions.MarkReadAsync(Handle(s_agent), s_conversationId, third.Seq).ConfigureAwait(true));
        Assert.Equal(2, _store.Commands.Count);
        Assert.Contains(_store.Commands, c => c.PayloadJson.Contains(third.ProviderMessageId!, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Read_BySupervisorWhoIsNotAssigneeAndCannotAssign_NeverEnqueuesSeen()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord inbound = this.SeedMessage(MessageDirection.Inbound, null, DeliveryState.None);
        RequestContext supervisor = Ctx(s_supervisor, Permissions.OmnichannelConversationRead);

        Assert.Equal(OpStatus.Ok, await service.MessageActions.MarkReadAsync(supervisor, s_conversationId, inbound.Seq).ConfigureAwait(true));

        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task Read_WithoutNewInboundMessage_DoesNotEnqueueSeen()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        _ = this.SeedSent(s_agent);

        Assert.Equal(OpStatus.Ok, await service.MessageActions.MarkReadAsync(Handle(s_agent), s_conversationId, 5).ConfigureAwait(true));

        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task Recall_BySender_QueuesOneRecallCommand_WithProviderIdsOnly()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord sent = this.SeedSent(s_agent);

        Assert.Equal(OpStatus.Ok, await service.MessageActions.RecallMessageAsync(Handle(s_agent), s_conversationId, sent.Id).ConfigureAwait(true));

        ConnectorCommandRecord command = Assert.Single(_store.Commands);
        Assert.Equal(ConnectorCommandKind.Recall, command.Kind);
        Assert.Equal(ChannelKind.ZaloPersonal, command.ChannelKind);
        Assert.Equal(s_accountId, command.ChannelAccountId);
        Assert.Equal(_time.GetUtcNow().AddSeconds(60), command.ExpiresAt);
        Assert.Contains("thread-" + s_conversationId.ToString("N"), command.PayloadJson, StringComparison.Ordinal);
        Assert.Contains(sent.ProviderMessageId!, command.PayloadJson, StringComparison.Ordinal);
        Assert.Contains(sent.ProviderCliMessageId!, command.PayloadJson, StringComparison.Ordinal);
        Assert.DoesNotContain("nội dung", command.PayloadJson, StringComparison.Ordinal);
        string thread = "thread-" + s_conversationId.ToString("N");
        Assert.Equal($"{{\"threadId\":\"{thread}\",\"kind\":0,\"msgId\":\"{sent.ProviderMessageId}\",\"cliMsgId\":\"{sent.ProviderCliMessageId}\"}}", command.PayloadJson);
        Assert.Equal(
            new ThreadActionRequest(thread, ChannelConversationKind.Direct, sent.ProviderMessageId, sent.ProviderCliMessageId),
            JsonSerializer.Deserialize(command.PayloadJson, ConnectorCommandJsonContext.Default.ThreadActionRequest));
    }

    [Fact]
    public async Task Recall_ByOtherAgentWithoutAssign_IsForbidden()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord sent = this.SeedSent(s_agent);

        Assert.Equal(OpStatus.Forbidden, await service.MessageActions.RecallMessageAsync(Handle(s_otherAgent), s_conversationId, sent.Id).ConfigureAwait(true));

        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task Recall_ByOtherAgentWithAssign_Queues()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord sent = this.SeedSent(s_agent);
        RequestContext supervisor = Ctx(
            s_supervisor,
            Permissions.OmnichannelConversationRead,
            Permissions.OmnichannelConversationHandle,
            Permissions.OmnichannelConversationAssign);

        Assert.Equal(OpStatus.Ok, await service.MessageActions.RecallMessageAsync(supervisor, s_conversationId, sent.Id).ConfigureAwait(true));

        _ = Assert.Single(_store.Commands);
    }

    [Fact]
    public async Task Recall_OfCustomerMessageNoteAndPhoneSentMessage_IsInvalid()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord inbound = this.SeedMessage(MessageDirection.Inbound, null, DeliveryState.None);
        ChannelMessageRecord note = this.SeedMessage(MessageDirection.InternalNote, s_agent, DeliveryState.None, providerIds: false);
        ChannelMessageRecord phone = this.SeedMessage(MessageDirection.Outbound, null, DeliveryState.Sent);

        foreach (ChannelMessageRecord target in new[] { inbound, note, phone })
        {
            Assert.Equal(OpStatus.Invalid, await service.MessageActions.RecallMessageAsync(Handle(s_agent), s_conversationId, target.Id).ConfigureAwait(true));
        }

        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task Recall_AfterWindow_IsInvalid()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord sent = this.SeedSent(s_agent);
        _time.Advance(ChannelCapabilitiesTable.For(ChannelKind.ZaloPersonal).Recall!.Window + TimeSpan.FromSeconds(1));

        Assert.Equal(OpStatus.Invalid, await service.MessageActions.RecallMessageAsync(Handle(s_agent), s_conversationId, sent.Id).ConfigureAwait(true));

        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task Recall_BeforeDelivery_OrWithoutProviderIds_IsConflict()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord pending = this.SeedSent(s_agent, DeliveryState.Pending);
        ChannelMessageRecord noIds = this.SeedMessage(MessageDirection.Outbound, s_agent, DeliveryState.Sent, providerIds: false);

        Assert.Equal(OpStatus.Conflict, await service.MessageActions.RecallMessageAsync(Handle(s_agent), s_conversationId, pending.Id).ConfigureAwait(true));
        Assert.Equal(OpStatus.Conflict, await service.MessageActions.RecallMessageAsync(Handle(s_agent), s_conversationId, noIds.Id).ConfigureAwait(true));

        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task Recall_OfAlreadyRecalledMessage_IsOk_AndQueuesNothing()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord recalled = _store.SeedMessage(this.Message(MessageDirection.Outbound, s_agent, DeliveryState.Sent) with { RecalledAt = _time.GetUtcNow() });

        Assert.Equal(OpStatus.Ok, await service.MessageActions.RecallMessageAsync(Handle(s_agent), s_conversationId, recalled.Id).ConfigureAwait(true));

        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task Recall_OnAPlatformWithoutRecall_IsInvalid_AndQueuesNothing()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord sent = this.SeedOnAccount(s_facebookAccountId, s_facebookConversationId, ChannelKind.FacebookPage, ChannelAccountState.Active);

        Assert.Equal(OpStatus.Invalid, await service.MessageActions.RecallMessageAsync(Handle(s_agent), s_facebookConversationId, sent.Id).ConfigureAwait(true));

        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task Recall_WhenAccountNotActive_IsUnavailable()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord sent = this.SeedOnAccount(s_facebookAccountId, s_facebookConversationId, ChannelKind.ZaloPersonal, ChannelAccountState.Degraded);

        Assert.Equal(OpStatus.Unavailable, await service.MessageActions.RecallMessageAsync(Handle(s_agent), s_facebookConversationId, sent.Id).ConfigureAwait(true));

        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task Recall_OfMessageInAnotherConversation_IsNotFound()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord foreign = _store.SeedMessage(this.Message(MessageDirection.Outbound, s_agent, DeliveryState.Sent) with { ConversationId = s_otherConversationId });

        Assert.Equal(OpStatus.NotFound, await service.MessageActions.RecallMessageAsync(Handle(s_agent), s_conversationId, foreign.Id).ConfigureAwait(true));

        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task Recall_FromAnotherOrganization_IsNotFound()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord sent = this.SeedSent(s_agent);
        OrganizationId other = new(Guid.Parse("01930000-0000-7000-8000-00000000e00f"));
        MemberId outsider = new(Guid.Parse("01930000-0000-7000-8000-00000000e104"));
        await this.SeedMemberAsync(outsider, other).ConfigureAwait(true);
        RequestContext foreignContext = Handle(outsider) with { OrganizationId = other };

        Assert.Equal(OpStatus.NotFound, await service.MessageActions.RecallMessageAsync(foreignContext, s_conversationId, sent.Id).ConfigureAwait(true));

        Assert.Empty(_store.Commands);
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

    private ChannelMessageRecord SeedSent(MemberId sender, DeliveryState state = DeliveryState.Sent)
        => this.SeedMessage(MessageDirection.Outbound, sender, state);

    private ChannelMessageRecord SeedMessage(MessageDirection direction, MemberId? sender, DeliveryState state, bool providerIds = true)
        => _store.SeedMessage(this.Message(direction, sender, state, providerIds));

    private ChannelMessageRecord Message(MessageDirection direction, MemberId? sender, DeliveryState state, bool providerIds = true)
    {
        string id = Guid.NewGuid().ToString("N");
        return new ChannelMessageRecord
        {
            OrganizationId = s_organization,
            ConversationId = s_conversationId,
            Id = Guid.CreateVersion7(),
            Direction = direction,
            SenderMemberId = sender?.Value,
            ClientMessageId = sender is null ? null : Guid.CreateVersion7(),
            Body = "nội dung",
            DeliveryState = state,
            CreatedAt = _time.GetUtcNow(),
            ProviderMessageId = providerIds ? "msg-" + id : null,
            ProviderCliMessageId = providerIds ? "cli-" + id : null,
        };
    }

    // Seeds a second account (kind and state chosen by the test), its conversation and one sent message on it.
    private ChannelMessageRecord SeedOnAccount(Guid accountId, Guid conversationId, ChannelKind kind, ChannelAccountState state)
    {
        _store.SeedAccount(this.Account() with { Id = accountId, Kind = kind, State = state });
        _store.SeedConversation(this.Conversation(conversationId, [s_agent.Value]) with { ChannelAccountId = accountId }, "Khách");
        return _store.SeedMessage(this.Message(MessageDirection.Outbound, s_agent, DeliveryState.Sent) with { ConversationId = conversationId });
    }

    private ChannelAccountRecord Account()
        => new()
        {
            OrganizationId = s_organization,
            Id = s_accountId,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Shop",
            State = ChannelAccountState.Active,
            CreatedByMemberId = s_agent,
            CreatedAt = _time.GetUtcNow(),
            UpdatedAt = _time.GetUtcNow(),
        };

    private async Task<OmnichannelServices> CreateAsync()
    {
        if (_service is not null)
        {
            return _service;
        }

        foreach (MemberId member in new[] { s_agent, s_otherAgent, s_supervisor })
        {
            await this.SeedMemberAsync(member).ConfigureAwait(false);
        }

        _store.SeedAccount(this.Account());
        _store.SeedConversation(this.Conversation(s_conversationId, [s_agent.Value]), "Khách");
        _store.SeedConversation(this.Conversation(s_otherConversationId, [s_agent.Value]), "Khách khác");
        _service = OmnichannelServiceComposer.Create(_store, _identity, _realtime, _time, new InMemoryRoutingStore(_store, _time));
        return _service;
    }

    private ConversationRecord Conversation(Guid id, System.Collections.Generic.IReadOnlyList<Guid> assignees)
        => new()
        {
            OrganizationId = s_organization,
            Id = id,
            ChannelAccountId = s_accountId,
            ContactId = Guid.CreateVersion7(),
            ProviderThreadId = "thread-" + id.ToString("N"),
            State = ConversationState.Open,
            AssigneeMemberIds = assignees,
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

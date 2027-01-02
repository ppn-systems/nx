// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.Roles;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Omnichannel.Contacts;
using Nx.Abstractions.Omnichannel.Conversations;
using Nx.Abstractions.Omnichannel.Messaging;
using Nx.Abstractions.Omnichannel.Routing;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Conversations;
using Nx.Abstractions.Persistence.Omnichannel.Deals;
using Nx.Abstractions.Persistence.Omnichannel.Inbox;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Abstractions.Persistence.Omnichannel.Routing;
using Nx.Application.Internal;
using Nx.Application.Omnichannel;
using Nx.Application.Omnichannel.Contacts;
using Nx.Application.Omnichannel.Conversations;
using Nx.Application.Omnichannel.Deals;
using Nx.Application.Omnichannel.FollowUps;
using Nx.Application.Omnichannel.Messaging;
using Nx.Application.Omnichannel.QuickReplies;
using Nx.Application.Omnichannel.Routing;
using Nx.Application.Omnichannel.Tags;
using Nx.Application.Storage;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.FollowUps;
using Nx.Contracts.Omnichannel.QuickReplies;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Contacts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Omnichannel;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Internal;

/// <summary>A change that is stored is published, whether or not the caller still waits.</summary>
#pragma warning disable CA1001 // Owned disposables are released by IAsyncLifetime.DisposeAsync.
public sealed class PublishAfterCommitTests : IAsyncLifetime
#pragma warning restore CA1001
{
    private static readonly OrganizationId s_organization = OrganizationId.NewVersion7();
    private static readonly MemberId s_member = MemberId.NewVersion7();
    private static readonly Guid s_account = Guid.CreateVersion7();

    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryOmnichannelStore _store = new();
    private readonly InMemoryInboxStore _inbox;
    private readonly InMemoryRoutingStore _routing;
    private readonly InMemoryTagStore _tags;
    private readonly InMemoryFollowUpStore _followUps;
    private readonly RecordingOmnichannelRealtimeNotifier _realtime = new();
    private readonly LeavingCaller _caller = new();
    private readonly Guid _conversation = Guid.CreateVersion7();
    private readonly Guid _contact = Guid.CreateVersion7();

    public PublishAfterCommitTests()
    {
        _followUps = new InMemoryFollowUpStore(_store);
        _inbox = new InMemoryInboxStore(_store, _followUps);
        _routing = new InMemoryRoutingStore(_store, TimeProvider.System);
        _tags = new InMemoryTagStore(_store);
    }

    private static RequestContext Context => new()
    {
        OrganizationId = s_organization,
        MemberId = s_member,
        ConnectionKey = 1,
        Permissions = Permitted(
            Permissions.OmnichannelConversationRead,
            Permissions.OmnichannelConversationHandle,
            Permissions.OmnichannelConversationAssign,
            Permissions.OmnichannelChannelAccountManage,
            Permissions.OmnichannelQuickReplyManage),
    };

    public async Task InitializeAsync()
    {
        await _identity.CreateProvisionedMemberAsync(
            s_organization,
            new MemberRecord
            {
                OrganizationId = s_organization,
                Id = s_member,
                DisplayName = "Member",
                EmailNormalized = $"{s_member.Value:N}@example.test",
                PasswordHash = "unused",
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                CreatedAt = DateTimeOffset.UtcNow,
            },
            [],
            new AuditLogEntry
            {
                OrganizationId = s_organization,
                Id = Guid.CreateVersion7(),
                ActorMemberId = s_member,
                TargetMemberId = s_member,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = DateTimeOffset.UtcNow,
            }).ConfigureAwait(true);
        _store.SeedAccount(new ChannelAccountRecord
        {
            OrganizationId = s_organization,
            Id = s_account,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Shop",
            ExternalAccountUid = "uid-test",
            State = ChannelAccountState.Active,
            CreatedByMemberId = s_member,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        });
        _store.SeedConversation(
            new ConversationRecord
            {
                OrganizationId = s_organization,
                Id = _conversation,
                ChannelAccountId = s_account,
                ContactId = _contact,
                ProviderThreadId = "thread",
                State = ConversationState.Open,
                Kind = ChannelConversationKind.Direct,
                CreatedAt = DateTimeOffset.UtcNow,
            },
            "Khách");
        _inbox.SeedContact(s_organization, new ContactProfile { Id = _contact, DisplayName = "Khách", ConversationIds = [_conversation] });
    }

    public Task DisposeAsync()
    {
        _caller.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Assignment_PublishesTheConversation()
    {
        IConversationStore conversations = _caller.Bind<IConversationStore>(_store, "SetConversationAssigneesAsync");
        IMemberDirectoryReader members = _caller.Bind<IMemberDirectoryReader>(_identity);
        ConversationAssignmentService service = new(
            conversations,
            _caller.Bind<IChannelAccountStore>(_store),
            members,
            new CallerAccessGuard(members, conversations),
            new ConversationEventPublisher(conversations, _caller.Bind<IConversationRealtimeNotifier>(_realtime), NullLogger.Instance));

        Assert.Equal(OpStatus.Ok, await service.SetAssigneesAsync(Context, _conversation, [s_member.Value], _caller.Token).ConfigureAwait(true));

        this.AssertPublishedAfterLeaving("PublishConversationChangedAsync");
        Assert.Contains("PublishConversationRemovedAsync", _caller.Reached);
    }

    [Fact]
    public async Task RoutingSettings_PublishesTheChange()
    {
        RoutingSettingsService service = new(
            _caller.Bind<IChannelAccountStore>(_store),
            _caller.Bind<IRoutingSettingsStore>(_routing, "ResetCycleAsync"),
            _caller.Bind<IMemberDirectoryReader>(_identity),
            this.RoutingEvents());

        Assert.Equal(OpStatus.Ok, await service.ResetCycleAsync(Context, s_account, _caller.Token).ConfigureAwait(true));

        this.AssertPublishedAfterLeaving("PublishRoutingSettingsChangedAsync");
    }

    [Fact]
    public async Task Availability_PublishesTheAgent()
    {
        AgentAvailabilityService service = new(
            _caller.Bind<IChannelAccountStore>(_store),
            _caller.Bind<IRoutingSettingsStore>(_routing),
            _caller.Bind<IAgentAvailabilityStore>(_routing, "SetAvailabilityAsync"),
            _caller.Bind<IMemberDirectoryReader>(_identity),
            NSubstitute.Substitute.For<IAgentPresence>(),
            NSubstitute.Substitute.For<IRoutingEngine>(),
            this.RoutingEvents());

        Assert.Equal(OpStatus.Ok, await service.SetAvailabilityAsync(Context, Guid.Empty, AgentAvailability.Away, _caller.Token).ConfigureAwait(true));

        this.AssertPublishedAfterLeaving("PublishAgentAvailabilityChangedAsync");
    }

    [Fact]
    public async Task Availability_ComingBack_StillDrainsTheQueue()
    {
        AgentAvailabilityService service = new(
            _caller.Bind<IChannelAccountStore>(_store),
            _caller.Bind<IRoutingSettingsStore>(_routing),
            _caller.Bind<IAgentAvailabilityStore>(_routing, "SetAvailabilityAsync"),
            _caller.Bind<IMemberDirectoryReader>(_identity),
            NSubstitute.Substitute.For<IAgentPresence>(),
            _caller.Bind<IRoutingEngine>(NSubstitute.Substitute.For<IRoutingEngine>()),
            this.RoutingEvents());

        Assert.Equal(OpStatus.Ok, await service.SetAvailabilityAsync(Context, Guid.Empty, AgentAvailability.Available, _caller.Token).ConfigureAwait(true));

        this.AssertPublishedAfterLeaving("DrainQueueAsync");
    }

    [Fact]
    public async Task Reply_IsAnsweredAndPublished_AndQueuedOnce()
    {
        IConversationStore conversations = _caller.Bind<IConversationStore>(_store);
        CallerAccessGuard guard = new(_caller.Bind<IMemberDirectoryReader>(_identity), conversations);
        OutboundMessageService service = new(
            conversations,
            _caller.Bind<IChannelMessageStore>(_store),
            _caller.Bind<IOutboundMessageStore>(_store, "AppendOutboundMessageAsync"),
            _caller.Bind<IMediaObjectStore>(_store),
            _caller.Bind<IChannelAccountStore>(_store),
            _caller.Bind<IAutoAssignStore>(_routing),
            new MediaAccess(_store, _routing),
            guard,
            new ConversationEventPublisher(conversations, _caller.Bind<IConversationRealtimeNotifier>(_realtime), NullLogger.Instance),
            NullLogger.Instance,
            new InMemoryGroupParticipantStore(_store),
            TimeProvider.System);
        SendChannelMessageCommand command = new(_conversation, Guid.CreateVersion7(), "Dạ còn hàng ạ", Guid.Empty, Guid.Empty, []);

        AppendMessageResult result = await service.SendChannelMessageAsync(Context, command, _caller.Token).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        Assert.NotEqual(Guid.Empty, result.MessageId);
        _ = Assert.Single(_store.OutboundJobs);
        this.AssertPublishedAfterLeaving("PublishChannelMessageAsync");
    }

    [Fact]
    public async Task TagCatalog_IsPublished()
    {
        TagService service = this.Tags("UpsertAsync");

        Assert.Equal(OpStatus.Ok, (await service.UpsertAsync(Context, Guid.Empty, "VIP", 1, _caller.Token).ConfigureAwait(true)).Status);

        this.AssertPublishedAfterLeaving("PublishTagsChangedAsync");
    }

    [Fact]
    public async Task ConversationTags_ArePublished()
    {
        TagService setup = this.Tags(leavesAfter: null);
        Guid tag = (await setup.UpsertAsync(Context, Guid.Empty, "VIP", 1).ConfigureAwait(true)).TagId;
        TagService service = this.Tags("SetConversationTagsAsync");

        Assert.Equal(OpStatus.Ok, await service.SetConversationTagsAsync(Context, _conversation, [tag], _caller.Token).ConfigureAwait(true));

        this.AssertPublishedAfterLeaving("PublishConversationTagsChangedAsync");
    }

    [Fact]
    public async Task Contact_IsPublished()
    {
        ContactService service = new(
            _caller.Bind<IInboxStore>(_inbox, "UpdateContactAsync"),
            _caller.Bind<IMemberDirectoryReader>(_identity),
            _caller.Bind<IContactRealtimeNotifier>(_realtime),
            NSubstitute.Substitute.For<IDealRealtimeNotifier>(),
            _caller.Bind<IFollowUpRealtimeNotifier>(_realtime),
            TimeProvider.System,
            NullLogger<ContactService>.Instance);

        Assert.Equal(OpStatus.Ok, await service.UpdateContactAsync(Context, _contact, "Chị Lan", string.Empty, _caller.Token).ConfigureAwait(true));

        this.AssertPublishedAfterLeaving("PublishChannelContactChangedAsync");
    }

    [Fact]
    public async Task QuickReply_IsPublished()
    {
        QuickReplyService service = new(
            _caller.Bind<IQuickReplyStore>(new InMemoryQuickReplyStore(), "UpsertAsync"),
            new InMemoryStorageObjectStore(),
            _caller.Bind<IMemberDirectoryReader>(_identity),
            _caller.Bind<ICatalogRealtimeNotifier>(_realtime),
            TimeProvider.System,
            NullLogger<QuickReplyService>.Instance);
        UpsertQuickReplyTemplateCommand command = new()
        {
            Scope = QuickReplyScope.Personal,
            Shortcut = "hi",
            Title = "Chào khách",
            Body = "Xin chào",
        };

        Assert.Equal(OpStatus.Ok, (await service.UpsertAsync(Context, command, _caller.Token).ConfigureAwait(true)).Status);

        this.AssertPublishedAfterLeaving("PublishQuickRepliesChangedAsync");
    }

    [Fact]
    public async Task DealSteps_ArePublished()
    {
        InMemoryDealStore deals = new(_store, _inbox);
        DealPipelineService service = new(
            _caller.Bind<IDealStageStore>(deals, "UpsertAsync"),
            _caller.Bind<IDealPipelineStore>(deals),
            _caller.Bind<IMemberDirectoryReader>(_identity),
            _caller.Bind<IDealRealtimeNotifier>(NSubstitute.Substitute.For<IDealRealtimeNotifier>()),
            TimeProvider.System,
            NullLogger<DealPipelineService>.Instance);

        Assert.Equal(OpStatus.Ok, (await service.UpsertStageAsync(Context, Guid.Empty, Guid.Empty, "Chờ báo giá", 1, _caller.Token).ConfigureAwait(true)).Status);

        this.AssertPublishedAfterLeaving("PublishDealStagesChangedAsync");
    }

    [Fact]
    public async Task Deal_IsPublished()
    {
        InMemoryDealStore deals = new(_store, _inbox);
        DealService service = new(
            _caller.Bind<IDealStore>(deals, "OpenAsync"),
            _caller.Bind<IInboxStore>(_inbox),
            _caller.Bind<IMemberDirectoryReader>(_identity),
            _caller.Bind<IDealRealtimeNotifier>(NSubstitute.Substitute.For<IDealRealtimeNotifier>()),
            TimeProvider.System,
            NullLogger<DealService>.Instance);

        Assert.Equal(OpStatus.Ok, (await service.OpenAsync(Context, _contact, _conversation, Guid.Empty, _caller.Token).ConfigureAwait(true)).Status);

        this.AssertPublishedAfterLeaving("PublishDealsChangedAsync");
    }

    [Fact]
    public async Task FollowUp_IsPublished()
    {
        IMemberPermissionResolver resolver = NSubstitute.Substitute.For<IMemberPermissionResolver>();
        _ = NSubstitute.SubstituteExtensions.Returns(
            resolver.ResolveEffectivePermissionsAsync(NSubstitute.Arg.Any<MemberRecord>(), NSubstitute.Arg.Any<CancellationToken>()),
            Task.FromResult(Context.Permissions));
        FollowUpService service = new(
            _caller.Bind<IFollowUpStore>(_followUps, "SetAsync"),
            _caller.Bind<IInboxStore>(_inbox),
            _caller.Bind<IConversationStore>(_store),
            _caller.Bind<IMemberDirectoryReader>(_identity),
            resolver,
            _caller.Bind<IFollowUpRealtimeNotifier>(_realtime),
            TimeProvider.System,
            NullLogger<FollowUpService>.Instance);
        FollowUpRequest request = new(FollowUpKind.Call, "gọi lại", DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeMilliseconds(), s_member.Value);

        Assert.Equal(OpStatus.Ok, (await service.SetAsync(Context, _conversation, request, _caller.Token).ConfigureAwait(true)).Status);

        this.AssertPublishedAfterLeaving("PublishFollowUpChangedAsync");
    }

    [Fact]
    public async Task Marker_IsPublished()
    {
        IConversationStore conversations = _caller.Bind<IConversationStore>(_store);
        ConversationMarkerService service = new(
            _caller.Bind<IConversationMarkerStore>(new InMemoryConversationMarkerStore(_store, _store), "RecordMarkerIntentAsync"),
            conversations,
            _caller.Bind<IChannelAccountStore>(_store),
            new CallerAccessGuard(_caller.Bind<IMemberDirectoryReader>(_identity), conversations),
            _caller.Bind<IConversationRealtimeNotifier>(_realtime),
            NullLogger.Instance,
            TimeProvider.System);

        Assert.Equal(OpStatus.Ok, await service.SetMarkerAsync(Context, _conversation, ConversationMarkerChange.Pin(true), _caller.Token).ConfigureAwait(true));

        this.AssertPublishedAfterLeaving("PublishConversationMarkerChangedAsync");
    }

    [Fact]
    public async Task AfterCommit_HandsAFailureToTheLog_AndDoesNotThrow()
    {
        List<Exception> failures = [];
        CancellationToken seen = default;

        await AfterCommit.PublishAsync(
            token =>
            {
                seen = token;
                return Task.FromException(new OperationCanceledException());
            },
            failures.Add).ConfigureAwait(true);

        Assert.Equal(CancellationToken.None, seen);
        _ = Assert.IsType<OperationCanceledException>(Assert.Single(failures));
    }

    private static EffectivePermissionSet Permitted(params string[] permissions)
        => EffectivePermissionSet.FromDefinitions(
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
        ]);

    private void AssertPublishedAfterLeaving(string publish)
    {
        Assert.True(_caller.Left);
        Assert.Contains(publish, _caller.Reached);
    }

    private RoutingEventPublisher RoutingEvents()
        => new(
            new ConversationEventPublisher(_caller.Bind<IConversationStore>(_store), _caller.Bind<IConversationRealtimeNotifier>(_realtime), NullLogger.Instance),
            _caller.Bind<IRoutingRealtimeNotifier>(_realtime),
            NullLogger.Instance);

    private TagService Tags(string? leavesAfter)
        => new(
            _caller.Bind<ITagStore>(_tags, leavesAfter),
            _caller.Bind<IInboxStore>(_inbox),
            _caller.Bind<IMemberDirectoryReader>(_identity),
            _caller.Bind<IConversationRealtimeNotifier>(_realtime),
            _caller.Bind<ICatalogRealtimeNotifier>(_realtime),
            TimeProvider.System,
            NullLogger<TagService>.Instance);
}

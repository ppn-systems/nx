// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel.Conversations;
using Nx.Abstractions.Persistence.Omnichannel.Conversations;
using Nx.Application.Omnichannel;
using Nx.Application.Omnichannel.Conversations;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Omnichannel;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Conversations;

public sealed class ConversationMarkerServiceTests
{
    private static readonly OrganizationId s_organizationA = new(Guid.Parse("01930000-0000-7000-8000-00000000a001"));
    private static readonly OrganizationId s_organizationB = new(Guid.Parse("01930000-0000-7000-8000-00000000b001"));
    private static readonly MemberId s_assigner = new(Guid.Parse("01930000-0000-7000-8000-00000000a101"));
    private static readonly MemberId s_manager = new(Guid.Parse("01930000-0000-7000-8000-00000000a102"));
    private static readonly MemberId s_plainAgent = new(Guid.Parse("01930000-0000-7000-8000-00000000a103"));
    private static readonly MemberId s_disabled = new(Guid.Parse("01930000-0000-7000-8000-00000000a104"));
    private static readonly MemberId s_outsider = new(Guid.Parse("01930000-0000-7000-8000-00000000b101"));

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryOmnichannelStore _store = new();
    private readonly IConversationMarkerStore _markers = Substitute.For<IConversationMarkerStore>();
    private readonly RecordingOmnichannelRealtimeNotifier _realtime = new();

    public ConversationMarkerServiceTests()
        => _ = _markers
            .RecordMarkerIntentAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<ConversationMarkerChange>(), Arg.Any<MemberId>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(ConversationMarkerRecordResult.Recorded));

    [Fact]
    public async Task Pin_ByAssigner_RecordsIntentWithContextOrganization()
    {
        ConversationRecord conversation = await this.ArrangeAsync(ChannelKind.ZaloPersonal, ChannelConversationKind.Direct).ConfigureAwait(true);
        ConversationMarkerService service = this.Create();

        OpStatus status = await service.SetMarkerAsync(Assigner(), conversation.Id, ConversationMarkerChange.Pin(true)).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        _ = await _markers.Received(1).RecordMarkerIntentAsync(
            s_organizationA,
            conversation.Id,
            Arg.Is<ConversationMarkerChange>(c => c.Kind == ConversationMarkerKind.Pin && c.Enabled),
            s_assigner,
            Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Pin_ByAccountManagerWithoutAssign_Allowed()
    {
        ConversationRecord conversation = await this.ArrangeAsync(ChannelKind.ZaloPersonal, ChannelConversationKind.Direct, s_manager).ConfigureAwait(true);
        ConversationMarkerService service = this.Create();

        OpStatus status = await service.SetMarkerAsync(ReadOnly(s_manager), conversation.Id, ConversationMarkerChange.Pin(true)).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        _ = await _markers.Received(1).RecordMarkerIntentAsync(s_organizationA, conversation.Id, Arg.Any<ConversationMarkerChange>(), s_manager, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Pin_ByPlainAgentWithoutAssign_Forbidden_NoStoreCall()
    {
        ConversationRecord conversation = await this.ArrangeAsync(ChannelKind.ZaloPersonal, ChannelConversationKind.Direct, s_manager).ConfigureAwait(true);
        ConversationMarkerService service = this.Create();

        OpStatus status = await service.SetMarkerAsync(ReadOnly(s_plainAgent), conversation.Id, ConversationMarkerChange.Pin(true)).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, status);
        this.AssertNoStoreCall();
    }

    [Fact]
    public async Task Pin_ByInactiveMember_Forbidden()
    {
        ConversationRecord conversation = await this.ArrangeAsync(ChannelKind.ZaloPersonal, ChannelConversationKind.Direct).ConfigureAwait(true);
        ConversationMarkerService service = this.Create();

        OpStatus status = await service.SetMarkerAsync(Assigner(s_disabled), conversation.Id, ConversationMarkerChange.Pin(true)).ConfigureAwait(true);

        // The shared caller gate answers Unauthorized for a disabled member, exactly as it does for SetAssigneesAsync.
        Assert.Equal(OpStatus.Unauthorized, status);
        this.AssertNoStoreCall();
    }

    [Fact]
    public async Task Pin_UnknownConversation_NotFound()
    {
        _ = await this.ArrangeAsync(ChannelKind.ZaloPersonal, ChannelConversationKind.Direct).ConfigureAwait(true);
        ConversationMarkerService service = this.Create();

        OpStatus status = await service.SetMarkerAsync(Assigner(), Guid.CreateVersion7(), ConversationMarkerChange.Pin(true)).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, status);
        this.AssertNoStoreCall();
    }

    [Fact]
    public async Task Pin_GroupConversationOnZalo_Recorded()
    {
        ConversationRecord conversation = await this.ArrangeAsync(ChannelKind.ZaloPersonal, ChannelConversationKind.Group).ConfigureAwait(true);
        ConversationMarkerService service = this.Create();

        OpStatus status = await service.SetMarkerAsync(Assigner(), conversation.Id, ConversationMarkerChange.Pin(true)).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        _ = await _markers.Received(1).RecordMarkerIntentAsync(s_organizationA, conversation.Id, Arg.Any<ConversationMarkerChange>(), s_assigner, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Pin_GroupConversationWithoutGroupsCapability_Invalid_NoStoreCall()
    {
        // The Facebook row has neither Groups nor ThreadMarkers; the row-level Groups rule is covered by ConversationMarkerPolicyTests.
        ConversationRecord conversation = await this.ArrangeAsync(ChannelKind.FacebookPage, ChannelConversationKind.Group).ConfigureAwait(true);
        ConversationMarkerService service = this.Create();

        OpStatus status = await service.SetMarkerAsync(Assigner(), conversation.Id, ConversationMarkerChange.Pin(true)).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, status);
        this.AssertNoStoreCall();
    }

    [Fact]
    public async Task Pin_OnFacebookAccount_Invalid_NoStoreCall()
    {
        ConversationRecord conversation = await this.ArrangeAsync(ChannelKind.FacebookPage, ChannelConversationKind.Direct).ConfigureAwait(true);
        ConversationMarkerService service = this.Create();

        OpStatus status = await service.SetMarkerAsync(Assigner(), conversation.Id, ConversationMarkerChange.Pin(true)).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, status);
        this.AssertNoStoreCall();
    }

    [Fact]
    public async Task Pin_OnDisabledAccount_Conflict()
    {
        ConversationRecord conversation = await this.ArrangeAsync(ChannelKind.ZaloPersonal, ChannelConversationKind.Direct, state: ChannelAccountState.Disabled).ConfigureAwait(true);
        ConversationMarkerService service = this.Create();

        OpStatus status = await service.SetMarkerAsync(Assigner(), conversation.Id, ConversationMarkerChange.Pin(true)).ConfigureAwait(true);

        Assert.Equal(OpStatus.Conflict, status);
        this.AssertNoStoreCall();
    }

    [Fact]
    public async Task Mute_WithPastEnd_Invalid()
    {
        ConversationRecord conversation = await this.ArrangeAsync(ChannelKind.ZaloPersonal, ChannelConversationKind.Direct).ConfigureAwait(true);
        ConversationMarkerService service = this.Create();

        OpStatus status = await service.SetMarkerAsync(Assigner(), conversation.Id, ConversationMarkerChange.Mute(_time.GetUtcNow().AddMinutes(-1))).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, status);
        this.AssertNoStoreCall();
    }

    [Fact]
    public async Task Mute_Forever_Recorded()
    {
        ConversationRecord conversation = await this.ArrangeAsync(ChannelKind.ZaloPersonal, ChannelConversationKind.Direct).ConfigureAwait(true);
        ConversationMarkerService service = this.Create();

        OpStatus status = await service.SetMarkerAsync(Assigner(), conversation.Id, ConversationMarkerChange.MuteForever()).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        _ = await _markers.Received(1).RecordMarkerIntentAsync(
            s_organizationA,
            conversation.Id,
            Arg.Is<ConversationMarkerChange>(c => c.Kind == ConversationMarkerKind.Mute && c.MuteUntil == ConversationMarkerPolicy.MuteForever),
            s_assigner,
            Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Pin_AccountWithoutUid_Conflict()
    {
        ConversationRecord conversation = await this.ArrangeAsync(ChannelKind.ZaloPersonal, ChannelConversationKind.Direct).ConfigureAwait(true);
        _ = _markers
            .RecordMarkerIntentAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<ConversationMarkerChange>(), Arg.Any<MemberId>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(ConversationMarkerRecordResult.AccountNotLinked));
        ConversationMarkerService service = this.Create();

        OpStatus status = await service.SetMarkerAsync(Assigner(), conversation.Id, ConversationMarkerChange.Pin(true)).ConfigureAwait(true);

        Assert.Equal(OpStatus.Conflict, status);
        Assert.Empty(_realtime.MarkerChanges);
    }

    [Fact]
    public async Task Pin_OrganizationBConversation_NotFound_ForOrganizationACaller()
    {
        _ = await this.ArrangeAsync(ChannelKind.ZaloPersonal, ChannelConversationKind.Direct).ConfigureAwait(true);
        ConversationRecord foreign = this.SeedConversation(s_organizationB, ChannelKind.ZaloPersonal, ChannelConversationKind.Direct, null, ChannelAccountState.Active);
        ConversationMarkerService service = this.Create();

        OpStatus status = await service.SetMarkerAsync(Assigner(), foreign.Id, ConversationMarkerChange.Pin(true)).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, status);
        this.AssertNoStoreCall();
    }

    [Fact]
    public async Task Pin_Recorded_PublishesMarkerChangedWithNewStateToContextOrganization()
    {
        ConversationRecord conversation = await this.ArrangeAsync(ChannelKind.ZaloPersonal, ChannelConversationKind.Direct).ConfigureAwait(true);
        ConversationMarkerState state = new() { Pinned = true, ManualUnread = true };
        _ = _markers.GetMarkerStateAsync(s_organizationA, conversation.Id, Arg.Any<CancellationToken>()).Returns(Task.FromResult<ConversationMarkerState?>(state));
        ConversationMarkerService service = this.Create();

        OpStatus status = await service.SetMarkerAsync(Assigner(), conversation.Id, ConversationMarkerChange.Pin(true)).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        (OrganizationId organizationId, Guid conversationId, ConversationMarkerState published) = Assert.Single(_realtime.MarkerChanges);
        Assert.Equal(s_organizationA, organizationId);
        Assert.Equal(conversation.Id, conversationId);
        Assert.Equal(state, published);
    }

    [Fact]
    public async Task Pin_Refused_PublishesNothing()
    {
        ConversationRecord conversation = await this.ArrangeAsync(ChannelKind.FacebookPage, ChannelConversationKind.Direct).ConfigureAwait(true);
        ConversationMarkerService service = this.Create();

        OpStatus refused = await service.SetMarkerAsync(Assigner(), conversation.Id, ConversationMarkerChange.Pin(true)).ConfigureAwait(true);
        OpStatus forbidden = await service.SetMarkerAsync(ReadOnly(s_plainAgent), conversation.Id, ConversationMarkerChange.Pin(true)).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, refused);
        Assert.Equal(OpStatus.Forbidden, forbidden);
        Assert.Empty(_realtime.MarkerChanges);
    }

    [Fact]
    public async Task Pin_NotifierThrows_StillReturnsOk()
    {
        ConversationRecord conversation = await this.ArrangeAsync(ChannelKind.ZaloPersonal, ChannelConversationKind.Direct).ConfigureAwait(true);
        _ = _markers.GetMarkerStateAsync(s_organizationA, conversation.Id, Arg.Any<CancellationToken>()).Returns(Task.FromResult<ConversationMarkerState?>(new ConversationMarkerState { Pinned = true }));
        IConversationRealtimeNotifier throwing = Substitute.For<IConversationRealtimeNotifier>();
        _ = throwing
            .PublishConversationMarkerChangedAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<ConversationMarkerState>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("push down"));
        ConversationMarkerService service = this.Create(throwing);

        OpStatus status = await service.SetMarkerAsync(Assigner(), conversation.Id, ConversationMarkerChange.Pin(true)).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
    }

    private static RequestContext Assigner(MemberId? member = null)
        => Ctx(member ?? s_assigner, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationAssign);

    private static RequestContext ReadOnly(MemberId member) => Ctx(member, Permissions.OmnichannelConversationRead);

    private static RequestContext Ctx(MemberId member, params string[] permissions)
        => new()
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

    private ConversationMarkerService Create(IConversationRealtimeNotifier? realtime = null)
    {
        CallerAccessGuard guard = new(_identity, _store);
        return new ConversationMarkerService(_markers, _store, _store, guard, realtime ?? _realtime, NullLogger.Instance, _time);
    }

    private void AssertNoStoreCall()
        => _ = _markers.DidNotReceiveWithAnyArgs().RecordMarkerIntentAsync(default, default, default!, default, default);

    private async Task<ConversationRecord> ArrangeAsync(
        ChannelKind kind,
        ChannelConversationKind conversationKind,
        MemberId? manager = null,
        ChannelAccountState state = ChannelAccountState.Active)
    {
        foreach (MemberId member in new[] { s_assigner, s_manager, s_plainAgent })
        {
            await this.SeedMemberAsync(s_organizationA, member, MemberStatus.Active).ConfigureAwait(false);
        }

        await this.SeedMemberAsync(s_organizationA, s_disabled, MemberStatus.Disabled).ConfigureAwait(false);
        await this.SeedMemberAsync(s_organizationB, s_outsider, MemberStatus.Active).ConfigureAwait(false);
        return this.SeedConversation(s_organizationA, kind, conversationKind, manager, state);
    }

    private ConversationRecord SeedConversation(OrganizationId organization, ChannelKind kind, ChannelConversationKind conversationKind, MemberId? manager, ChannelAccountState state)
    {
        Guid accountId = Guid.CreateVersion7();
        _store.SeedAccount(new ChannelAccountRecord
        {
            OrganizationId = organization,
            Id = accountId,
            Kind = kind,
            DisplayName = "Shop",
            ExternalAccountUid = "uid-test",
            State = state,
            CreatedByMemberId = organization == s_organizationA ? s_assigner : s_outsider,
            ManagerMemberId = manager,
            CreatedAt = _time.GetUtcNow(),
            UpdatedAt = _time.GetUtcNow(),
        });
        ConversationRecord conversation = new()
        {
            OrganizationId = organization,
            Id = Guid.CreateVersion7(),
            ChannelAccountId = accountId,
            ContactId = Guid.CreateVersion7(),
            ProviderThreadId = "thread-test",
            State = ConversationState.Open,
            Kind = conversationKind,
            CreatedAt = _time.GetUtcNow(),
            UpdatedAt = _time.GetUtcNow(),
        };
        _store.SeedConversation(conversation, "Khách");
        return conversation;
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

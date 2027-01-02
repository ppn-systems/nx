// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Chat.Rooms;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel.Routing;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Abstractions.Realtime;
using Nx.Application.Omnichannel.Routing;
using Nx.Application.Tests.Chat;
using Nx.Application.Tests.Omnichannel;
using Nx.Application.Tests.Omnichannel.Routing;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Chat.Board;
using Nx.Domain.Chat.Contacts;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Routing;
using Nx.Host.Composition;
using Nx.Server.TestDoubles.Chat;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Omnichannel;
using Xunit;

namespace Nx.Application.Tests.Identity.Members;

/// <summary>
/// Characterization of the target-member validation shared by open channel, add members, routing agents,
/// conversation assignees and the channel account manager. Written against the one-session-per-candidate
/// implementation and kept unchanged across the batch-read change.
/// </summary>
public sealed class MemberTargetValidationCharacterizationTests
{
    private static readonly OrganizationId s_organization = new(Guid.Parse("01930000-0000-7000-8000-00000000a001"));
    private static readonly OrganizationId s_otherOrganization = new(Guid.Parse("01930000-0000-7000-8000-00000000b001"));
    private static readonly MemberId s_caller = new(Guid.Parse("01930000-0000-7000-8000-00000000a100"));
    private static readonly MemberId s_a = new(Guid.Parse("01930000-0000-7000-8000-00000000a101"));
    private static readonly MemberId s_b = new(Guid.Parse("01930000-0000-7000-8000-00000000a102"));
    private static readonly MemberId s_disabled = new(Guid.Parse("01930000-0000-7000-8000-00000000a103"));
    private static readonly MemberId s_unknown = new(Guid.Parse("01930000-0000-7000-8000-00000000a1ff"));
    private static readonly MemberId s_foreign = new(Guid.Parse("01930000-0000-7000-8000-00000000b101"));
    private static readonly Guid s_account = Guid.Parse("01930000-0000-7000-8000-00000000a201");
    private static readonly Guid s_conversation = Guid.Parse("01930000-0000-7000-8000-00000000a301");

    public enum Target
    {
        ChatOpenChannel,
        ChatAddMembers,
        RoutingAgents,
        ConversationAssignees,
    }

    public static TheoryData<Target> AllTargets => new() { Target.ChatOpenChannel, Target.ChatAddMembers, Target.RoutingAgents, Target.ConversationAssignees };

    public static TheoryData<Target> TargetsAcceptingDuplicatesAndEmpty => new() { Target.ChatOpenChannel, Target.ChatAddMembers, Target.ConversationAssignees };

    [Theory]
    [MemberData(nameof(TargetsAcceptingDuplicatesAndEmpty))]
    public async Task Candidates_AllActive_AreAcceptedInOrderWithoutDuplicates(Target target)
    {
        Env env = await Env.CreateAsync().ConfigureAwait(true);

        OpStatus status = await env.RunAsync(target, [s_a, s_a, s_b]).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal([s_a.Value, s_b.Value], await env.AcceptedAsync(target).ConfigureAwait(true));
    }

    [Fact]
    public async Task Candidates_RoutingAgents_AllActive_AreAccepted()
    {
        Env env = await Env.CreateAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, await env.RunAsync(Target.RoutingAgents, [s_a, s_b]).ConfigureAwait(true));
        Assert.Equal([s_a.Value, s_b.Value], await env.AcceptedAsync(Target.RoutingAgents).ConfigureAwait(true));
    }

    [Theory]
    [MemberData(nameof(AllTargets))]
    public async Task FirstFailingCandidateInListOrderWins(Target target)
    {
        Env env = await Env.CreateAsync().ConfigureAwait(true);
        OpStatus inactiveStatus = target == Target.ChatOpenChannel || target == Target.ChatAddMembers ? OpStatus.Forbidden : OpStatus.Invalid;

        Assert.Equal(OpStatus.NotFound, await env.RunAsync(target, [s_a, s_unknown, s_disabled]).ConfigureAwait(true));
        Assert.Equal(inactiveStatus, await env.RunAsync(target, [s_a, s_disabled, s_unknown]).ConfigureAwait(true));
    }

    [Theory]
    [MemberData(nameof(TargetsAcceptingDuplicatesAndEmpty))]
    public async Task EmptyIdVersusUnknown_DependsOnOrder(Target target)
    {
        Env env = await Env.CreateAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, await env.RunAsync(target, [s_unknown, MemberId.Empty]).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await env.RunAsync(target, [MemberId.Empty, s_unknown]).ConfigureAwait(true));
    }

    [Theory]
    [MemberData(nameof(AllTargets))]
    public async Task OtherOrganizationMember_IsNotFound(Target target)
    {
        Env env = await Env.CreateAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, await env.RunAsync(target, [s_a, s_foreign]).ConfigureAwait(true));
    }

    [Theory]
    [InlineData(Target.ChatOpenChannel)]
    [InlineData(Target.ChatAddMembers)]
    [InlineData(Target.RoutingAgents)]
    public async Task TwoHundredCandidates_Pass_TwoHundredAndOne_AreInvalid(Target target)
    {
        Env env = await Env.CreateAsync().ConfigureAwait(true);
        List<MemberId> crowd = await env.SeedCrowdAsync(201).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, await env.RunAsync(target, crowd.GetRange(0, 200)).ConfigureAwait(true));
        Assert.Equal(200, (await env.AcceptedAsync(target).ConfigureAwait(true)).Count);

        Env fresh = await Env.CreateAsync().ConfigureAwait(true);
        List<MemberId> tooMany = await fresh.SeedCrowdAsync(201).ConfigureAwait(true);
        Assert.Equal(OpStatus.Invalid, await fresh.RunAsync(target, tooMany).ConfigureAwait(true));
        Assert.Empty(await fresh.AcceptedAsync(target).ConfigureAwait(true));
    }

    [Fact]
    public async Task TwentyAssignees_Pass_TwentyOne_AreInvalid()
    {
        Env env = await Env.CreateAsync().ConfigureAwait(true);
        List<MemberId> crowd = await env.SeedCrowdAsync(21).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, await env.RunAsync(Target.ConversationAssignees, crowd).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await env.RunAsync(Target.ConversationAssignees, crowd.GetRange(0, 20)).ConfigureAwait(true));
        Assert.Equal(20, (await env.AcceptedAsync(Target.ConversationAssignees).ConfigureAwait(true)).Count);
    }

    [Theory]
    [InlineData(Target.ChatOpenChannel, 1)]
    [InlineData(Target.ChatAddMembers, 1)]
    [InlineData(Target.RoutingAgents, 1)]
    [InlineData(Target.ConversationAssignees, 1)]
    public async Task ZeroCandidates_ReadsOnlyTheCallerGate(Target target, int expectedGetMemberCalls)
    {
        Env env = await Env.CreateAsync().ConfigureAwait(true);
        env.ResetCounts();

        OpStatus status = await env.RunAsync(target, []).ConfigureAwait(true);

        // Add members rejects an empty list before the gate; the others validate nothing and read only the caller.
        Assert.Equal(target == Target.ChatAddMembers ? OpStatus.Invalid : OpStatus.Ok, status);
        Assert.Equal(target == Target.ChatAddMembers ? 0 : expectedGetMemberCalls, env.GetMemberCalls);
    }

    [Fact]
    public async Task ChannelAccountManager_ActiveUnknownDisabledAndForeign_KeepTheirStatuses()
    {
        Env env = await Env.CreateAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, await env.SetManagerAsync(s_unknown).ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, await env.SetManagerAsync(s_foreign).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await env.SetManagerAsync(s_disabled).ConfigureAwait(true));
        Assert.Null(await env.ManagerAsync().ConfigureAwait(true));
        Assert.Empty(env.Omni.Conversations);

        Assert.Equal(OpStatus.Ok, await env.SetManagerAsync(s_a).ConfigureAwait(true));
        Assert.Equal(s_a, await env.ManagerAsync().ConfigureAwait(true));
    }

    [Theory]
    [MemberData(nameof(AllTargets))]
    public async Task FailedValidation_WritesNothing_AndPublishesNothing(Target target)
    {
        Env env = await Env.CreateAsync().ConfigureAwait(true);

        Assert.NotEqual(OpStatus.Ok, await env.RunAsync(target, [s_a, s_unknown]).ConfigureAwait(true));

        Assert.Empty(await env.AcceptedAsync(target).ConfigureAwait(true));
        Assert.Empty(env.Chat.ListEvents);
        Assert.Empty(env.Chat.PublishedMessages);
        Assert.Empty(env.Omni.Conversations);
        Assert.Empty(env.Omni.RoutingSettingsChanges);
        Assert.Equal(0, (await env.Routing.GetSettingsAsync(s_organization, s_account).ConfigureAwait(true)).Version);
    }

    private sealed class Env
    {
        private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 3, 0, 0, TimeSpan.Zero));
        private readonly InMemoryIdentityStore _identity = new();
        private readonly InMemoryChatStore _chatStore;
        private readonly InMemoryOmnichannelStore _omniStore = new();
        private readonly CountingProxy _counting;
        private RoomId _room;
        private ChatTestServices? _chat;
        private RoutingService? _routing;
        private OmnichannelServices? _omnichannel;

        private Env()
        {
            _chatStore = new InMemoryChatStore(_time, _identity);
            this.Routing = new InMemoryRoutingStore(_omniStore, _time);
            this.Chat = new RecordingRealtimePublisher();
            this.Omni = new RecordingOmnichannelRealtimeNotifier();
            _counting = CountingProxy.Wrap(_identity);
        }

        public InMemoryRoutingStore Routing { get; }

        public RecordingRealtimePublisher Chat { get; }

        public RecordingOmnichannelRealtimeNotifier Omni { get; }

        public int GetMemberCalls => _counting.Count("GetMemberAsync");

        public static async Task<Env> CreateAsync()
        {
            Env env = new();
            await env.InitializeAsync().ConfigureAwait(false);
            return env;
        }

        public void ResetCounts() => _counting.Reset();

        public async Task<List<MemberId>> SeedCrowdAsync(int count)
        {
            List<MemberId> ids = [];
            for (int i = 0; i < count; i++)
            {
                MemberId id = MemberId.NewVersion7();
                await this.SeedMemberAsync(s_organization, id, MemberStatus.Active).ConfigureAwait(false);
                ids.Add(id);
            }

            return ids;
        }

        public async Task<OpStatus> RunAsync(Target target, IReadOnlyList<MemberId> ids)
        {
            switch (target)
            {
                case Target.ChatOpenChannel:
                    OpenRoomResult created = await _chat!
                        .CreateChannelAsync(ChatCtx(), new CreateChannelCommand { Kind = RoomKind.PrivateChannel, Name = "chars", InitialMemberIds = ids })
                        .ConfigureAwait(false);
                    if (created.Status == OpStatus.Ok)
                    {
                        _room = created.RoomId;
                    }

                    return created.Status;
                case Target.ChatAddMembers:
                    return await _chat!.AddRoomMembersAsync(ChatCtx(), _room, ids).ConfigureAwait(false);
                case Target.RoutingAgents:
                    List<RoutingAgent> pool = [];
                    for (int i = 0; i < ids.Count; i++)
                    {
                        pool.Add(new RoutingAgent(ids[i].Value, 1, i));
                    }

                    return await _routing!
                        .SetSettingsAsync(OmniCtx(Permissions.OmnichannelChannelAccountManage), new SetRoutingSettingsCommand(new RoutingSettings { ChannelAccountId = s_account, Mode = RoutingMode.RoundRobin }, pool, false))
                        .ConfigureAwait(false);
                case Target.ConversationAssignees:
                    List<Guid> assignees = [.. ids.Select(static i => i.Value)];
                    return await _omnichannel!
                        .Assignment.SetAssigneesAsync(OmniCtx(Permissions.OmnichannelConversationAssign), s_conversation, assignees)
                        .ConfigureAwait(false);
                default:
                    throw new ArgumentOutOfRangeException(nameof(target));
            }
        }

        public Task<OpStatus> SetManagerAsync(MemberId manager)
            => _omnichannel!.AccountManager.SetChannelAccountManagerAsync(OmniCtx(Permissions.OmnichannelChannelAccountManage), s_account, manager.Value);

        public async Task<MemberId?> ManagerAsync()
            => (await _omniStore.GetChannelAccountAsync(s_organization, s_account).ConfigureAwait(false))!.ManagerMemberId;

        public async Task<List<Guid>> AcceptedAsync(Target target)
        {
            switch (target)
            {
                case Target.ChatOpenChannel:
                case Target.ChatAddMembers:
                    IReadOnlyList<RoomMemberRecord> members = await _chatStore.ListRoomMembersAsync(s_organization, _room).ConfigureAwait(false);
                    return [.. members.Where(static m => m.MemberId != s_caller).Select(static m => m.MemberId.Value).OrderBy(static g => g)];
                case Target.RoutingAgents:
                    IReadOnlyList<RoutingAgent> agents = await this.Routing.GetAgentsAsync(s_organization, s_account).ConfigureAwait(false);
                    return [.. agents.Select(static a => a.MemberId)];
                case Target.ConversationAssignees:
                    return [.. (await _omniStore.GetConversationAsync(s_organization, s_conversation).ConfigureAwait(false))!.AssigneeMemberIds];
                default:
                    throw new ArgumentOutOfRangeException(nameof(target));
            }
        }

        private static RequestContext ChatCtx()
        {
            IReadOnlyList<OrganizationRoleDefinition> roles = SystemRoleCatalog.CreateSystemRoles(s_organization, DateTimeOffset.UtcNow);
            OrganizationRoleDefinition[] member = [.. roles.Where(static r => string.Equals(r.Slug, SystemRoleCatalog.MemberSlug, StringComparison.Ordinal))];
            return new RequestContext(
                s_organization,
                s_caller,
                DeviceSessionId.NewVersion7(),
                Guid.NewGuid(),
                OrganizationRole.Member,
                OrganizationCapabilities.None,
                EffectivePermissionSet.FromDefinitions(member),
                1,
                77,
                System.Threading.CancellationToken.None);
        }

        private static RequestContext OmniCtx(params string[] permissions)
            => new()
            {
                OrganizationId = s_organization,
                MemberId = s_caller,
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

        private async Task InitializeAsync()
        {
            await this.SeedMemberAsync(s_organization, s_caller, MemberStatus.Active).ConfigureAwait(false);
            await this.SeedMemberAsync(s_organization, s_a, MemberStatus.Active).ConfigureAwait(false);
            await this.SeedMemberAsync(s_organization, s_b, MemberStatus.Active).ConfigureAwait(false);
            await this.SeedMemberAsync(s_organization, s_disabled, MemberStatus.Disabled).ConfigureAwait(false);
            await this.SeedMemberAsync(s_otherOrganization, s_foreign, MemberStatus.Active).ConfigureAwait(false);

            _omniStore.SeedAccount(new ChannelAccountRecord
            {
                OrganizationId = s_organization,
                Id = s_account,
                Kind = ChannelKind.ZaloPersonal,
                DisplayName = "Shop",
                State = ChannelAccountState.Active,
                CreatedByMemberId = s_caller,
                CreatedAt = _time.GetUtcNow(),
                UpdatedAt = _time.GetUtcNow(),
            });
            _omniStore.SeedConversation(
                new ConversationRecord
                {
                    OrganizationId = s_organization,
                    Id = s_conversation,
                    ChannelAccountId = s_account,
                    ContactId = Guid.CreateVersion7(),
                    ProviderThreadId = "thread-chars",
                    State = ConversationState.Open,
                    AssigneeMemberIds = [],
                    PreviousAssigneeMemberIds = [],
                    WaitingSince = _time.GetUtcNow(),
                    CreatedAt = _time.GetUtcNow(),
                    UpdatedAt = _time.GetUtcNow(),
                },
                "Khách");

            _chat = ChatTestServicesFactory.Create(_chatStore, _counting.Reader, this.Chat, _time);
            _routing = RoutingServiceComposer.Create(_omniStore, this.Routing, _counting.Reader, this.Omni, new NobodyOnline(), _time);
            _omnichannel = OmnichannelServiceComposer.Create(_omniStore, _counting.Reader, this.Omni, _time, this.Routing);

            // A base room so add-members has a target (created through the real service, then the recorders are cleared).
            OpenRoomResult room = await _chat
                .CreateChannelAsync(ChatCtx(), new CreateChannelCommand { Kind = RoomKind.PrivateChannel, Name = "base" })
                .ConfigureAwait(false);
            Assert.Equal(OpStatus.Ok, room.Status);
            _room = room.RoomId;
            this.Chat.ListEvents.Clear();
            this.Chat.PublishedMessages.Clear();
            _counting.Reset();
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

    private sealed class NobodyOnline : Nx.Abstractions.Omnichannel.Routing.IAgentPresence
    {
        public bool IsOnline(OrganizationId organizationId, MemberId memberId) => false;
    }

    /// <summary>Forwards every call to the real directory and counts calls per method name (survives port growth).</summary>
    public class CountingProxy : DispatchProxy
    {
        private readonly Dictionary<string, int> _calls = [];
        private IMemberDirectoryReader? _inner;

        public IMemberDirectoryReader Reader => (IMemberDirectoryReader)(object)this;

        public static CountingProxy Wrap(IMemberDirectoryReader inner)
        {
            IMemberDirectoryReader proxy = Create<IMemberDirectoryReader, CountingProxy>();
            CountingProxy typed = (CountingProxy)(object)proxy;
            typed._inner = inner;
            return typed;
        }

        public int Count(string method) => _calls.GetValueOrDefault(method);

        public void Reset() => _calls.Clear();

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            ArgumentNullException.ThrowIfNull(targetMethod);
            _calls[targetMethod.Name] = _calls.GetValueOrDefault(targetMethod.Name) + 1;
            try
            {
                return targetMethod.Invoke(_inner, args);
            }
            catch (TargetInvocationException ex) when (ex.InnerException is not null)
            {
                throw ex.InnerException;
            }
        }
    }

    public sealed class RecordingRealtimePublisher : IRealtimePublisher
    {
        public Task PublishRoomMembersChangedAsync(OrganizationId organizationId, RoomId roomId, ulong? excludeConnectionKey = null, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishPollChangedAsync(OrganizationId organizationId, RoomId roomId, MessageId messageId, PollRecord poll, MessageHiddenMembers hiddenFrom, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishOwnPollVoteAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, MessageId messageId, PollRecord poll, ulong excludeConnectionKey, CancellationToken ct = default)
            => Task.CompletedTask;

        public IRoomGroupWatch WatchMemberRooms(OrganizationId organizationId, MemberId memberId) => NoRoomGroupWatch.Instance;

        public List<(OrganizationId OrganizationId, MessageRecord Message, ulong? ExcludeConnectionKey)> PublishedMessages { get; } = [];

        public List<(OrganizationId OrganizationId, MemberId MemberId, RoomId RoomId, RoomListChangeKind Kind, long LastReadSeq, int MentionCount)> ListEvents { get; } = [];

        public System.Threading.Tasks.Task JoinAuthenticatedGroupsAsync(ulong connectionKey, OrganizationId organizationId, MemberId memberId, System.Threading.CancellationToken ct = default)
            => System.Threading.Tasks.Task.CompletedTask;

        public System.Threading.Tasks.Task JoinRoomGroupsAsync(ulong connectionKey, OrganizationId organizationId, IReadOnlyList<RoomId> roomIds, System.Threading.CancellationToken ct = default)
            => System.Threading.Tasks.Task.CompletedTask;

        public System.Threading.Tasks.Task AddMemberToRoomGroupAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, System.Threading.CancellationToken ct = default)
            => System.Threading.Tasks.Task.CompletedTask;

        public System.Threading.Tasks.Task RemoveMemberFromRoomGroupAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, System.Threading.CancellationToken ct = default)
            => System.Threading.Tasks.Task.CompletedTask;

        public System.Threading.Tasks.Task PublishRoomMessageChangedAsync(OrganizationId organizationId, MessageRecord message, MessageHiddenMembers hiddenFrom, Nx.Contracts.Chat.Messages.RoomTimelineEventKind kind, ulong? excludeConnectionKey = null, System.Threading.CancellationToken ct = default) => System.Threading.Tasks.Task.CompletedTask;

        public System.Threading.Tasks.Task PublishRoomMessageCreatedAsync(OrganizationId organizationId, MessageRecord message, ulong? excludeConnectionKey = null, System.Threading.CancellationToken ct = default)
        {
            this.PublishedMessages.Add((organizationId, message, excludeConnectionKey));
            return System.Threading.Tasks.Task.CompletedTask;
        }

        public System.Threading.Tasks.Task PublishRoomListChangedAsync(
            OrganizationId organizationId,
            MemberId memberId,
            RoomId roomId,
            RoomListChangeKind changeKind,
            long lastReadSeq = 0,
            int mentionCount = 0,
            System.Threading.CancellationToken ct = default)
        {
            this.ListEvents.Add((organizationId, memberId, roomId, changeKind, lastReadSeq, mentionCount));
            return System.Threading.Tasks.Task.CompletedTask;
        }

        public System.Threading.Tasks.Task PublishConversationLabelsChangedAsync(
            OrganizationId organizationId,
            MemberId memberId,
            IReadOnlyList<ConversationLabelRecord> labels,
            ulong? excludeConnectionKey = null,
            System.Threading.CancellationToken ct = default)
            => System.Threading.Tasks.Task.CompletedTask;

        public System.Threading.Tasks.Task PublishContactsChangedAsync(
            OrganizationId organizationId,
            MemberId memberId,
            System.Threading.CancellationToken ct = default)
            => System.Threading.Tasks.Task.CompletedTask;

        public System.Threading.Tasks.Task DisconnectDeviceSessionAsync(OrganizationId organizationId, MemberId memberId, DeviceSessionId sessionId, SessionRevokeReason reason, System.Threading.CancellationToken ct = default)
            => System.Threading.Tasks.Task.CompletedTask;

        public System.Threading.Tasks.Task DisconnectMemberAsync(OrganizationId organizationId, MemberId memberId, SessionRevokeReason reason, System.Threading.CancellationToken ct = default)
            => System.Threading.Tasks.Task.CompletedTask;

        public System.Threading.Tasks.Task NotifyMemberPermissionsChangedAsync(
            OrganizationId organizationId,
            MemberId memberId,
            EffectivePermissionSet permissions,
            int permissionEpoch,
            System.Threading.CancellationToken ct = default)
            => System.Threading.Tasks.Task.CompletedTask;
    }
}

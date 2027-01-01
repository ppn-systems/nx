// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Chat.Board;
using Nx.Abstractions.Chat.Messages;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Abstractions.Realtime;
using Nx.Application.Chat.Board;
using Nx.Application.Chat.Messages;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Chat.Board;
using Nx.Domain.Chat.Contacts;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Server.TestDoubles.Chat;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Chat.Board;

public sealed class RoomPollServiceTests
{
    private readonly InMemoryIdentityStore _identity = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero));
    private readonly InMemoryChatStore _chat;
    private readonly RecordingNotifier _notifier = new();
    private readonly RoomPollService _service;
    private readonly RoomMessagingService _messaging;

    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly MemberId _author = MemberId.NewVersion7();
    private readonly MemberId _moderator = MemberId.NewVersion7();
    private readonly MemberId _member = MemberId.NewVersion7();
    private readonly MemberId _admin = MemberId.NewVersion7();
    private readonly MemberId _outsider = MemberId.NewVersion7();
    private readonly RoomId _room = RoomId.NewVersion7();
    private readonly RoomId _direct = RoomId.NewVersion7();

    public RoomPollServiceTests()
    {
        _chat = new InMemoryChatStore(_time, _identity);
        _messaging = new RoomMessagingService(
            _chat,
            _chat,
            _notifier,
            _time,
            NullLogger.Instance,
            new InMemoryStorageObjectStore(),
            new InMemorySendPrecheckStore(_chat, _chat, _identity),
            new SilentPresenceNotifier());
        _service = new RoomPollService(_messaging, _chat, _chat, _notifier, _notifier, _time, NullLogger.Instance);

        this.SeedMember(_author, OrganizationRole.Member);
        this.SeedMember(_moderator, OrganizationRole.Member);
        this.SeedMember(_member, OrganizationRole.Member);
        this.SeedMember(_admin, OrganizationRole.Admin);
        this.SeedMember(_outsider, OrganizationRole.Member);
        this.SeedRoom(_room, RoomKind.PrivateChannel, (_author, RoomMemberRole.Member), (_moderator, RoomMemberRole.Moderator), (_member, RoomMemberRole.Member), (_admin, RoomMemberRole.Member));
        this.SeedRoom(_direct, RoomKind.Direct, (_author, RoomMemberRole.Member), (_admin, RoomMemberRole.Owner));
    }

    [Theory]
    [InlineData("", 2)]
    [InlineData("   ", 2)]
    [InlineData("q", 1)]
    [InlineData("q", 11)]
    public async Task Create_OutsideTheLimits_IsInvalid(string question, int options)
    {
        SendMessageResult result = await this.CreateAsync(question: question, options: [.. Enumerable.Range(0, options).Select(i => $"o{i}")]);

        Assert.Equal(OpStatus.Invalid, result.Status);
        Assert.Empty(_notifier.Created);
    }

    [Fact]
    public async Task Create_LengthsAndDuplicatesAndEndTime_AreBounded()
    {
        long now = _time.GetUtcNow().ToUnixTimeMilliseconds();
        long year = (long)TimeSpan.FromDays(365).TotalMilliseconds;

        Assert.Equal(OpStatus.Invalid, (await this.CreateAsync(question: new string('q', 301))).Status);
        Assert.Equal(OpStatus.Invalid, (await this.CreateAsync(options: ["a", new string('o', 121)])).Status);
        Assert.Equal(OpStatus.Invalid, (await this.CreateAsync(options: ["a", " "])).Status);
        Assert.Equal(OpStatus.Invalid, (await this.CreateAsync(options: ["Trà", " trà "])).Status);
        Assert.Equal(OpStatus.Invalid, (await this.CreateAsync(closesAt: now + year + 1000)).Status);
        Assert.Equal(OpStatus.Invalid, (await this.CreateAsync(closesAt: now - 1000)).Status);
        Assert.Equal(OpStatus.Invalid, (await this.CreateAsync(closesAt: -1)).Status);
        Assert.Empty(_notifier.Created);

        SendMessageResult widest = await this.CreateAsync(
            question: " " + new string('q', 300) + " ",
            options: [.. Enumerable.Range(0, 10).Select(i => i + new string('o', 119))],
            closesAt: now + year);
        Assert.Equal(OpStatus.Ok, widest.Status);
        Assert.Equal(300, widest.Message!.Body!.Length);
    }

    [Fact]
    public async Task Create_Retried_MakesOneMessageAndOnePoll()
    {
        Guid clientMessageId = Guid.CreateVersion7();

        SendMessageResult first = await this.CreateAsync(clientMessageId: clientMessageId);
        SendMessageResult second = await this.CreateAsync(clientMessageId: clientMessageId);

        Assert.Equal(OpStatus.Ok, second.Status);
        Assert.Equal(first.Message!.Id, second.Message!.Id);
        Assert.NotNull(second.Message.Poll);
        _ = Assert.Single(_notifier.Created);
        Assert.Equal(1L, _chat.GetRoomLastSeq(_organization, _room));
    }

    [Fact]
    public async Task Vote_ChangeAndWithdraw_MoveTheCountsAndTheVersion_WithoutARoomSequence()
    {
        MessageId id = await this.PollAsync(multiple: false);
        long lastSeq = _chat.GetRoomLastSeq(_organization, _room);

        PollResult first = await this.VoteAsync(_member, id, 1);
        PollResult same = await this.VoteAsync(_member, id, 1);
        PollResult changed = await this.VoteAsync(_member, id, 2);
        PollResult withdrawn = await this.VoteAsync(_member, id, 0);

        Assert.Equal([1, 0], first.Poll!.Counts);
        Assert.Equal((OpStatus.Ok, first.Poll.Version), (same.Status, same.Poll!.Version));
        Assert.Equal([0, 1], changed.Poll!.Counts);
        Assert.Equal((1, 2), (changed.Poll.VoterCount, changed.Poll.ViewerMask));
        Assert.Equal([0, 0], withdrawn.Poll!.Counts);
        Assert.Equal(0, withdrawn.Poll.VoterCount);
        Assert.Equal(first.Poll.Version + 2, withdrawn.Poll.Version);
        Assert.Equal(lastSeq, _chat.GetRoomLastSeq(_organization, _room));
        Assert.Empty(_notifier.Changed);
        Assert.Equal(3, _notifier.OwnVotes.Count);
    }

    [Fact]
    public async Task Vote_TwoOptionsOfASingleChoice_IsInvalid_AndAllowedOnAMultipleChoice()
    {
        MessageId single = await this.PollAsync(multiple: false);
        MessageId multiple = await this.PollAsync(multiple: true);

        Assert.Equal(OpStatus.Invalid, (await this.VoteAsync(_member, single, 3)).Status);
        Assert.Equal(OpStatus.Invalid, (await this.VoteAsync(_member, multiple, 4)).Status);
        Assert.Equal(OpStatus.Invalid, (await this.VoteAsync(_member, multiple, -1)).Status);
        PollResult both = await this.VoteAsync(_member, multiple, 3);
        Assert.Equal([1, 1], both.Poll!.Counts);
        Assert.Equal(1, both.Poll.VoterCount);
    }

    [Theory]
    [InlineData("ended")]
    [InlineData("closed")]
    [InlineData("closedRoom")]
    public async Task Vote_AfterTheEnd_IsAConflict(string how)
    {
        MessageId id = await this.PollAsync(closesIn: TimeSpan.FromHours(1));
        switch (how)
        {
            case "ended":
                _time.Advance(TimeSpan.FromHours(1));
                break;
            case "closed":
                Assert.Equal(OpStatus.Ok, await this.CloseAsync(_author, id));
                break;
            default:
                this.SeedRoom(_room, RoomKind.PrivateChannel, closed: true, (_author, RoomMemberRole.Member), (_member, RoomMemberRole.Member));
                break;
        }

        Assert.Equal(OpStatus.Conflict, (await this.VoteAsync(_member, id, 1)).Status);
        Assert.Empty(_notifier.OwnVotes);
    }

    [Fact]
    public async Task Vote_ByANonMember_GetsTheStatusOfAReaction()
    {
        MessageId id = await this.PollAsync();
        RoomReactionService reactions = new(_chat, _chat, _notifier, _time, NullLogger.Instance);

        OpStatus reaction = await reactions.SetReactionAsync(this.Context(_outsider), _room, id, "\U0001F44D");

        Assert.NotEqual(OpStatus.Ok, reaction);
        Assert.Equal(reaction, (await this.VoteAsync(_outsider, id, 1)).Status);
        Assert.Equal(reaction, await this.CloseAsync(_outsider, id));
    }

    [Theory]
    [InlineData("author", OpStatus.Ok)]
    [InlineData("moderator", OpStatus.Ok)]
    [InlineData("admin", OpStatus.Ok)]
    [InlineData("member", OpStatus.Forbidden)]
    public async Task Close_IsForTheAuthorAModeratorOrAnAdmin(string who, OpStatus expected)
    {
        MessageId id = await this.PollAsync();
        MemberId caller = who switch { "author" => _author, "moderator" => _moderator, "admin" => _admin, _ => _member };
        long lastSeq = _chat.GetRoomLastSeq(_organization, _room);

        Assert.Equal(expected, await this.CloseAsync(caller, id));

        bool closed = expected == OpStatus.Ok;
        Assert.Equal(closed ? lastSeq + 1 : lastSeq, _chat.GetRoomLastSeq(_organization, _room));
        Assert.Equal(closed ? [RoomTimelineEventKind.PollClosed] : [], _notifier.Changed.Select(c => c.Kind));
    }

    [Fact]
    public async Task Close_InADirectRoom_IsForTheAuthorOnly()
    {
        MessageId id = (await this.CreateAsync(room: _direct)).Message!.Id;

        Assert.Equal(OpStatus.Forbidden, await _service.ClosePollAsync(this.Context(_admin, OrganizationRole.Admin), _direct, id));
        Assert.Equal(OpStatus.Ok, await _service.ClosePollAsync(this.Context(_author), _direct, id));
    }

    [Fact]
    public async Task Edit_OfAPoll_IsRefused()
    {
        MessageId id = await this.PollAsync();
        RoomMessageActionService actions = new(_chat, _chat, _notifier, _time, NullLogger.Instance);

        Assert.Equal(OpStatus.Conflict, await actions.EditMessageAsync(this.Context(_author), _room, id, "other"));
    }

    [Fact]
    public async Task ListVoters_NamesThemOnlyWhenThePollIsNotAnonymous()
    {
        MessageId named = await this.PollAsync();
        MessageId anonymous = await this.PollAsync(anonymous: true);
        _ = await this.VoteAsync(_member, named, 1);
        _ = await this.VoteAsync(_member, anonymous, 1);

        PollVoterListResult voters = await _service.ListVotersAsync(this.Context(_author), _room, named, 0, Guid.Empty, 50);

        Assert.Equal(_member.Value, Assert.Single(voters.Voters).MemberId.Value);
        foreach (MemberId caller in new[] { _author, _member, _admin, _moderator })
        {
            PollVoterListResult hidden = await _service.ListVotersAsync(this.Context(caller), _room, anonymous, 0, Guid.Empty, 50);
            Assert.Equal(OpStatus.Forbidden, hidden.Status);
            Assert.Empty(hidden.Voters);
        }

        Assert.Equal(OpStatus.Invalid, (await _service.ListVotersAsync(this.Context(_author), _room, named, 0, Guid.Empty, 51)).Status);
    }

    [Fact]
    public async Task AHundredVotesInOneInterval_PushTheCountsOnce_FromOneRead()
    {
        MessageId id = await this.PollAsync();

        for (int i = 0; i < 100; i++)
        {
            _ = await this.VoteAsync(_member, id, (i % 2) + 1);
        }

        Assert.Empty(_notifier.Pushed);
        _time.Advance(TimeSpan.FromSeconds(2));

        PollRecord pushed = Assert.Single(_notifier.Pushed);
        Assert.Equal([0, 1], pushed.Counts);
        Assert.Equal(1, _chat.PollSnapshotReads);

        _time.Advance(TimeSpan.FromSeconds(10));
        _ = Assert.Single(_notifier.Pushed);
    }

    [Fact]
    public async Task AVoteCastWhileTheCountsAreRead_GetsAPushOfItsOwn()
    {
        MessageId id = await this.PollAsync();
        _ = await this.VoteAsync(_member, id, 1);

        // The second vote lands while the first push is being published.
        Task<PollResult>? second = null;
        _notifier.OnPush = () => second ??= this.VoteAsync(_moderator, id, 1);
        _time.Advance(TimeSpan.FromSeconds(2));
        Assert.NotNull(second);
        _ = await second.ConfigureAwait(true);
        _time.Advance(TimeSpan.FromSeconds(2));

        Assert.Equal(2, _notifier.Pushed.Count);
        Assert.Equal([2, 0], _notifier.Pushed[^1].Counts);
    }

    [Fact]
    public async Task AVoteAndItsPush_LogNoOptionAndNoMember()
    {
        CapturingLogger log = new();
        RoomPollService service = new(_messaging, _chat, _chat, _notifier, _notifier, _time, log);
        MessageId id = await this.PollAsync();
        _notifier.OnPush = static () => throw new InvalidOperationException("Phở");

        Assert.Equal(OpStatus.Ok, (await service.VoteAsync(this.Context(_member), _room, id, 1)).Status);
        _time.Advance(TimeSpan.FromSeconds(2));

        Assert.True(log.Messages.Count >= 2);
        Assert.All(log.Messages, message =>
        {
            Assert.DoesNotContain("Phở", message, StringComparison.Ordinal);
            Assert.DoesNotContain("Lunch", message, StringComparison.Ordinal);
            Assert.DoesNotContain(_member.Value.ToString(), message, StringComparison.OrdinalIgnoreCase);
        });
    }

    private async Task<MessageId> PollAsync(bool multiple = false, bool anonymous = false, TimeSpan? closesIn = null)
    {
        SendMessageResult result = await this.CreateAsync(
            multiple: multiple,
            anonymous: anonymous,
            closesAt: closesIn is { } span ? (_time.GetUtcNow() + span).ToUnixTimeMilliseconds() : 0).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, result.Status);
        return result.Message!.Id;
    }

    private Task<SendMessageResult> CreateAsync(
        string question = "Lunch?",
        string[]? options = null,
        bool multiple = false,
        bool anonymous = false,
        long closesAt = 0,
        Guid? clientMessageId = null,
        RoomId? room = null)
        => _service.CreatePollAsync(this.Context(_author), new CreatePollCommand
        {
            RoomId = room ?? _room,
            ClientMessageId = clientMessageId ?? Guid.CreateVersion7(),
            Question = question,
            Options = options ?? ["Phở", "Cơm"],
            Multiple = multiple,
            Anonymous = anonymous,
            ClosesAtUnixMs = closesAt,
        });

    private Task<PollResult> VoteAsync(MemberId member, MessageId id, int mask)
        => _service.VoteAsync(this.Context(member), _room, id, mask);

    private Task<OpStatus> CloseAsync(MemberId member, MessageId id)
        => _service.ClosePollAsync(this.Context(member, member == _admin ? OrganizationRole.Admin : OrganizationRole.Member), _room, id);

    private void SeedRoom(RoomId roomId, RoomKind kind, params (MemberId Member, RoomMemberRole Role)[] members)
        => this.SeedRoom(roomId, kind, closed: false, members);

    private void SeedRoom(RoomId roomId, RoomKind kind, bool closed, params (MemberId Member, RoomMemberRole Role)[] members)
        => _chat.SeedRoom(
            new RoomRecord
            {
                OrganizationId = _organization,
                Id = roomId,
                Kind = kind,
                Name = "room",
                MemberCount = members.Length,
                CreatedBy = _author,
                CreatedAt = _time.GetUtcNow(),
                ClosedAt = closed ? _time.GetUtcNow() : null,
                LastSeq = closed ? _chat.GetRoomLastSeq(_organization, roomId) : 0,
            },
            [.. members.Select(m => new RoomMemberRecord { OrganizationId = _organization, RoomId = roomId, MemberId = m.Member, Role = m.Role, JoinedAt = _time.GetUtcNow() })]);

    private void SeedMember(MemberId memberId, OrganizationRole role)
    {
        DateTimeOffset now = _time.GetUtcNow();
        _identity.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = _organization,
            Slug = $"slug-{_organization.Value:N}",
            Name = "Test Organization",
            Status = OrganizationStatus.Active,
            CreatedAt = now,
        }).GetAwaiter().GetResult();
        _identity.EnsureSystemRolesSeededAsync(_organization, SystemRoleCatalog.CreateSystemRoles(_organization, now)).GetAwaiter().GetResult();

        string slug = role == OrganizationRole.Admin ? SystemRoleCatalog.AdminSlug : SystemRoleCatalog.MemberSlug;
        IReadOnlyList<OrganizationRoleDefinition> roles = _identity.ListOrganizationRolesAsync(_organization).GetAwaiter().GetResult();
        RoleId roleId = roles.First(r => string.Equals(r.Slug, slug, StringComparison.Ordinal)).Id;
        _identity.CreateProvisionedMemberAsync(
            _organization,
            new MemberRecord
            {
                OrganizationId = _organization,
                Id = memberId,
                DisplayName = "member",
                EmailNormalized = $"{memberId.Value:N}@nx.vn",
                Role = role,
                Status = MemberStatus.Active,
                PasswordHash = "test-hash",
                CreatedAt = now,
            },
            [new MemberRoleAssignment(roleId, null)],
            new AuditLogEntry
            {
                OrganizationId = _organization,
                Id = Guid.CreateVersion7(),
                ActorMemberId = memberId,
                TargetMemberId = memberId,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = now,
            }).GetAwaiter().GetResult();
    }

    private RequestContext Context(MemberId memberId, OrganizationRole role = OrganizationRole.Member)
    {
        OrganizationRoleDefinition definition = SystemRoleCatalog.CreateSystemRoles(_organization, _time.GetUtcNow()).First(r => string.Equals(r.Slug, SystemRoleCatalog.MemberSlug, StringComparison.Ordinal));
        return new RequestContext(
            _organization,
            memberId,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            role,
            OrganizationCapabilities.None,
            EffectivePermissionSet.FromDefinitions([definition]),
            1,
            101,
            CancellationToken.None);
    }

    private sealed class RecordingNotifier : IChatRealtimeNotifier, IPollRealtimeNotifier
    {
        public Task PublishRoomMembersChangedAsync(OrganizationId organizationId, RoomId roomId, ulong? excludeConnectionKey = null, CancellationToken ct = default)
            => Task.CompletedTask;

        public List<MessageRecord> Created { get; } = [];

        public List<(RoomTimelineEventKind Kind, MessageRecord Message)> Changed { get; } = [];

        public List<PollRecord> Pushed { get; } = [];

        public List<PollRecord> OwnVotes { get; } = [];

        public Action? OnPush { get; set; }

        public Task PublishRoomMessageCreatedAsync(OrganizationId organizationId, MessageRecord message, ulong? excludeConnectionKey = null, CancellationToken ct = default)
        {
            this.Created.Add(message);
            return Task.CompletedTask;
        }

        public Task PublishRoomMessageChangedAsync(OrganizationId organizationId, MessageRecord message, MessageHiddenMembers hiddenFrom, RoomTimelineEventKind kind, ulong? excludeConnectionKey = null, CancellationToken ct = default)
        {
            this.Changed.Add((kind, message));
            return Task.CompletedTask;
        }

        public Task PublishPollChangedAsync(OrganizationId organizationId, RoomId roomId, MessageId messageId, PollRecord poll, MessageHiddenMembers hiddenFrom, CancellationToken ct = default)
        {
            this.Pushed.Add(poll);
            this.OnPush?.Invoke();
            return Task.CompletedTask;
        }

        public Task PublishOwnPollVoteAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, MessageId messageId, PollRecord poll, ulong excludeConnectionKey, CancellationToken ct = default)
        {
            this.OwnVotes.Add(poll);
            return Task.CompletedTask;
        }

        public Task PublishRoomListChangedAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, RoomListChangeKind changeKind, long lastReadSeq = 0, int mentionCount = 0, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishConversationLabelsChangedAsync(OrganizationId organizationId, MemberId memberId, IReadOnlyList<ConversationLabelRecord> labels, ulong? excludeConnectionKey = null, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishContactsChangedAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
            => Task.CompletedTask;
    }

    // Everything a log sink could be given: the formatted line, every argument and the exception.
    private sealed class CapturingLogger : ILogger<RoomPollService>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            this.Messages.Add(formatter(state, exception));
            this.Messages.Add(exception?.ToString() ?? string.Empty);
            if (state is IEnumerable<KeyValuePair<string, object?>> arguments)
            {
                this.Messages.AddRange(arguments.Select(static a => a.Value?.ToString() ?? string.Empty));
            }
        }
    }
}

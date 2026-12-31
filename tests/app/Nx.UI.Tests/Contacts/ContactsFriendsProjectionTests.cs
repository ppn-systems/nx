// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;
using Nx.UI.ViewModels.Workspace.Contacts;
using Xunit;

namespace Nx.UI.Tests.Contacts;

/// <summary>
/// Characterization and behaviour tests for the Contacts Friends projection (grouping, order, search).
/// </summary>
public sealed class ContactsFriendsProjectionTests
{
    private const string DangVanAn = "Đặng Văn An";
    private const string An = "Ân";
    private const string Bao = "Bảo";
    private const string Binh = "bình";
    private const string Minh123 = "123 Minh";
    private const string Zoe = "Zoe";
    private const string Bracket = "[Bracket]";

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 3, 0, 0, TimeSpan.Zero));
    private readonly LocalizationService _loc = new();

    [Fact]
    public async Task Friends_Ascending_GroupsAndOrder_AreStable()
    {
        ContactsViewModel vm = await this.CreateAsync(MixedFriends()).ConfigureAwait(true);

        Assert.Equal(["#", "A", "B", "D", "Z", "#"], [.. vm.Friends.FriendGroups.Select(g => g.Letter)]);
        Assert.Equal([Minh123], Names(vm.Friends.FriendGroups[0]));
        Assert.Equal([An], Names(vm.Friends.FriendGroups[1]));
        Assert.Equal([Bao, Binh], Names(vm.Friends.FriendGroups[2]));
        Assert.Equal([DangVanAn], Names(vm.Friends.FriendGroups[3]));
        Assert.Equal([Zoe], Names(vm.Friends.FriendGroups[4]));
        Assert.Equal([Bracket], Names(vm.Friends.FriendGroups[5]));
        Assert.Equal([.. vm.Friends.FriendGroups.Select(g => g.Letter)], [.. vm.Friends.AlphabetIndexLetters]);
        Assert.False(vm.Friends.HasNoFilteredFriends);
    }

    [Theory]
    [InlineData(29, false)]
    [InlineData(30, true)]
    public async Task TheLetterIndex_ComesWithAboutThirtyFriends(int count, bool shown)
    {
        ContactsViewModel vm = await this.CreateAsync([.. Enumerable.Range(0, count).Select(i => Friend(i, $"Bạn {i:D2}"))]).ConfigureAwait(true);

        Assert.Equal(shown, vm.Friends.ShowsAlphabetIndex);
    }

    [Fact]
    public async Task AnEmptyList_AndASearchThatFindsNobody_AreToldApart()
    {
        ContactsViewModel none = await this.CreateAsync([]).ConfigureAwait(true);
        ContactsViewModel some = await this.CreateAsync(MixedFriends()).ConfigureAwait(true);
        await this.ApplyQueryAsync(some, "khong co ai").ConfigureAwait(true);

        Assert.Equal((true, false), (none.Friends.HasNoFriends, none.Friends.IsNothingFound));
        Assert.Equal((false, true), (some.Friends.HasNoFriends, some.Friends.IsNothingFound));
    }

    [Fact]
    public async Task Friends_Descending_ReversesOrder()
    {
        ContactsViewModel vm = await this.CreateAsync(MixedFriends()).ConfigureAwait(true);

        vm.Friends.ToggleFriendsSortCommand.Execute(null);

        Assert.Equal(["#", "Z", "D", "B", "A", "#"], [.. vm.Friends.FriendGroups.Select(g => g.Letter)]);
        Assert.Equal([Bracket], Names(vm.Friends.FriendGroups[0]));
        Assert.Equal([Zoe], Names(vm.Friends.FriendGroups[1]));
        Assert.Equal([DangVanAn], Names(vm.Friends.FriendGroups[2]));
        Assert.Equal([Binh, Bao], Names(vm.Friends.FriendGroups[3]));
        Assert.Equal([An], Names(vm.Friends.FriendGroups[4]));
        Assert.Equal([Minh123], Names(vm.Friends.FriendGroups[5]));
        Assert.Equal([.. vm.Friends.FriendGroups.Select(g => g.Letter)], [.. vm.Friends.AlphabetIndexLetters]);
    }

    [Theory]
    [InlineData("dang", new[] { DangVanAn })]
    [InlineData("DANG", new[] { DangVanAn })]
    [InlineData("đặng", new[] { DangVanAn })]
    [InlineData("Dang Van", new[] { DangVanAn })]
    [InlineData("an", new[] { An, DangVanAn })]
    [InlineData("example", new[] { Minh123, An, Bao, Binh, DangVanAn, Zoe, Bracket })]
    [InlineData("zoe@", new[] { Zoe })]
    [InlineData("   ", new[] { Minh123, An, Bao, Binh, DangVanAn, Zoe, Bracket })]
    [InlineData("khong co ai", new string[0])]
    public async Task Search_Unaccented_AccentedAndCase_MatchSameFriends(string query, string[] expected)
    {
        ContactsViewModel vm = await this.CreateAsync(MixedFriends(emailFor: (name, i) => $"{(i == 5 ? "zoe" : "u" + i)}@example.test")).ConfigureAwait(true);

        await this.ApplyQueryAsync(vm, query).ConfigureAwait(true);

        ArgumentNullException.ThrowIfNull(expected);
        string[] actual = [.. vm.Friends.FriendGroups.SelectMany(g => g.Items).Select(i => i.DisplayName).OrderBy(n => n, StringComparer.Ordinal)];
        string[] want = [.. expected.OrderBy(n => n, StringComparer.Ordinal)];
        Assert.Equal(want, actual);
        Assert.Equal(expected.Length == 0, vm.Friends.HasNoFilteredFriends);
        if (expected.Length == 0)
        {
            Assert.Empty(vm.Friends.FriendGroups);
            Assert.Empty(vm.Friends.AlphabetIndexLetters);
        }
    }

    [Fact]
    public async Task Search_SeparatorNames_MatchSpaceQuery()
    {
        ContactsViewModel vm = await this.CreateAsync(
        [
            Friend(1, "Anh-Tuan_Le"),
            Friend(2, "Binh Minh"),
        ]).ConfigureAwait(true);

        await this.ApplyQueryAsync(vm, "anh tuan le").ConfigureAwait(true);
        Assert.Equal(["Anh-Tuan_Le"], [.. vm.Friends.FriendGroups.SelectMany(g => g.Items).Select(i => i.DisplayName)]);

        await this.ApplyQueryAsync(vm, "-").ConfigureAwait(true);
        Assert.Equal(2, vm.Friends.FriendGroups.SelectMany(g => g.Items).Count());
    }

    [Theory]
    [InlineData("Đặng Văn An", "dang", "u@example.test")]
    [InlineData("Đặng Văn An", "ĐẶNG VĂN", "u@example.test")]
    [InlineData("Anh-Tuan_Le", "anh tuan", "u@example.test")]
    [InlineData("Anh-Tuan_Le", "-", "u@example.test")]
    [InlineData("Anh Tuan", "   ", "u@example.test")]
    [InlineData("Anh Tuan", "", "u@example.test")]
    [InlineData("", "anh", "anh@example.test")]
    [InlineData("   ", "anh", "anh@example.test")]
    [InlineData("   ", "zzz", "anh@example.test")]
    [InlineData("Anh Tuan", "example", "anh@example.test")]
    [InlineData("Anh Tuan", "ANH@", "anh@example.test")]
    [InlineData("Anh Tuan", "zzz", "")]
    [InlineData("", "zzz", "")]
    [InlineData("", "", "")]
    [InlineData("Lê Đình", "dinh", "")]
    [InlineData("Lê Đình", "dình", "")]
    public async Task Search_Matcher_ParityTable(string name, string needle, string email)
    {
        ContactsViewModel vm = await this.CreateAsync(
        [
            new FriendContactItem { MemberId = Id(1), DisplayName = name, Email = email },
        ]).ConfigureAwait(true);

        await this.ApplyQueryAsync(vm, needle).ConfigureAwait(true);

        bool expected = VietnameseTextFolder.ContainsFolded(name, needle) || VietnameseTextFolder.ContainsFolded(email, needle);
        int count = vm.Friends.FriendGroups.SelectMany(g => g.Items).Count();
        Assert.Equal(expected ? 1 : 0, count);
        Assert.Equal(!expected, vm.Friends.HasNoFilteredFriends);
    }

    [Fact]
    public async Task LabelFilter_RestrictsToFriendsWithDirectRoomInLabel()
    {
        Guid labelId = Id(900);
        Guid roomId = Id(901);
        List<FriendContactItem> friends = MixedFriends();
        Guid peer = friends[2].MemberId;
        ConversationRoomItem room = new()
        {
            RoomId = roomId,
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.Direct,
            Title = "Direct",
            PeerMemberId = peer,
        };
        ConversationLabelItem label = new() { LabelId = labelId, Name = "Team", RoomIds = [roomId] };
        ContactsViewModel vm = await this.CreateAsync(friends, rooms: [room], labels: [label]).ConfigureAwait(true);

        vm.Friends.SelectFriendsLabelFilterCommand.Execute(labelId);
        FriendContactItemViewModel only = Assert.Single(vm.Friends.FriendGroups.SelectMany(g => g.Items));
        Assert.Equal(peer, only.MemberId);

        vm.Friends.SelectFriendsLabelFilterCommand.Execute(null);
        Assert.Equal(friends.Count, vm.Friends.FriendGroups.SelectMany(g => g.Items).Count());
    }

    [Fact]
    public async Task Groups_SortByName_OrdersByFoldedTitle()
    {
        DateTimeOffset baseTime = new(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);
        string[] titles = ["Zeta", "Đội kế hoạch", "beta", "ánh sáng", "Alpha"];
        int[] activityHours = [4, 0, 3, 1, 2];
        List<ConversationRoomItem> rooms = [];
        for (int i = 0; i < titles.Length; i++)
        {
            rooms.Add(new ConversationRoomItem
            {
                RoomId = Id(920 + i),
                Section = WorkspaceSection.InternalChat,
                Kind = ConversationKind.PublicChannel,
                Title = titles[i],
                LastActivityAtUtc = baseTime.AddHours(activityHours[i]),
            });
        }

        ContactsViewModel vm = await this.CreateAsync(MixedFriends(), rooms: rooms).ConfigureAwait(true);

        vm.Groups.ToggleGroupsSortCommand.Execute(null);
        Assert.Equal(["Alpha", "ánh sáng", "beta", "Đội kế hoạch", "Zeta"], [.. vm.Groups.JoinedGroups.Select(g => g.Title)]);

        vm.Groups.ToggleGroupsSortCommand.Execute(null);
        Assert.Equal(["Zeta", "beta", "Alpha", "ánh sáng", "Đội kế hoạch"], [.. vm.Groups.JoinedGroups.Select(g => g.Title)]);
    }

    [Fact]
    public async Task Groups_SearchQuery_MatchesUnaccentedVietnameseTitle()
    {
        ConversationRoomItem match = new()
        {
            RoomId = Id(910),
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.PublicChannel,
            Title = "Đội kế hoạch",
        };
        ConversationRoomItem other = new()
        {
            RoomId = Id(911),
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.PrivateChannel,
            Title = "Marketing",
        };
        ContactsViewModel vm = await this.CreateAsync(MixedFriends(), rooms: [match, other]).ConfigureAwait(true);

        vm.Groups.GroupsSearchQuery = "doi ke hoach";

        JoinedGroupContactItemViewModel only = Assert.Single(vm.Groups.JoinedGroups);
        Assert.Equal(match.RoomId, only.RoomId);
        Assert.Equal(2, vm.Groups.TotalGroupsCount);
    }

    [Fact]
    public async Task Relationship_FriendWinsOverPendingRequestFromSamePeer()
    {
        List<FriendContactItem> friends = MixedFriends();
        Guid peer = friends[0].MemberId;
        ContactsSnapshot snapshot = new()
        {
            Friends = friends,
            IncomingRequests = [new FriendRequestItem { RequestId = Id(720), PeerMemberId = peer, PeerDisplayName = "Dup" }],
        };
        ContactsViewModel vm = await this.CreateCoreAsync(snapshot, [], []).ConfigureAwait(true);

        (ContactRelationshipKind kind, Guid? requestId) = vm.GetRelationship(peer);

        Assert.Equal(ContactRelationshipKind.Friend, kind);
        Assert.Null(requestId);
    }

    [Fact]
    public async Task RefreshAsync_SetsCountsAndRaisesSnapshotApplied()
    {
        List<FriendContactItem> friends = MixedFriends();
        Guid incoming = Id(700);
        Guid outgoing = Id(701);
        ContactsSnapshot snapshot = new()
        {
            Friends = friends,
            IncomingRequests = [new FriendRequestItem { RequestId = Id(710), PeerMemberId = incoming, PeerDisplayName = "In" }],
            OutgoingRequests = [new FriendRequestItem { RequestId = Id(711), PeerMemberId = outgoing, PeerDisplayName = "Out" }],
        };
        int applied = 0;
        ContactsViewModel vm = this.CreateViewModel(snapshot, () => applied++, null, null, [], []);

        await vm.RefreshAsync().ConfigureAwait(true);

        Assert.Equal(1, applied);
        Assert.Equal(friends.Count, vm.Friends.TotalFriendsCount);
        Assert.Equal(1, vm.Requests.IncomingRequestsCount);
        Assert.Equal(1, vm.Requests.OutgoingRequestsCount);
        Assert.True(vm.IsFriend(friends[0].MemberId));
        Assert.False(vm.IsFriend(incoming));
        Assert.Equal(ContactRelationshipKind.Friend, vm.GetRelationship(friends[0].MemberId).Kind);
        Assert.Equal(ContactRelationshipKind.PendingIncoming, vm.GetRelationship(incoming).Kind);
        Assert.Equal(Id(710), vm.GetRelationship(incoming).RequestId);
        Assert.Equal(ContactRelationshipKind.PendingOutgoing, vm.GetRelationship(outgoing).Kind);
        Assert.Equal(ContactRelationshipKind.None, vm.GetRelationship(Id(799)).Kind);
    }

    [Fact]
    public async Task Search_IsDebounced_NoRebuildBefore150ms()
    {
        ContactsViewModel vm = await this.CreateAsync(MixedFriends()).ConfigureAwait(true);
        int changes = 0;
        vm.Friends.FriendRows.CollectionChanged += (_, _) => changes++;
        int before = vm.Friends.FriendRows.Count;

        Assert.Equal(TimeSpan.FromMilliseconds(150), FriendsListViewModel.FriendsSearchDebounce);
        vm.Friends.FriendsSearchQuery = "bao";
        _time.Advance(TimeSpan.FromMilliseconds(149));

        Assert.Equal(0, changes);
        Assert.Equal(before, vm.Friends.FriendRows.Count);

        _time.Advance(TimeSpan.FromMilliseconds(1));
        await vm.Friends.FriendsSearchSettled.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        Assert.Equal(1, changes);
        Assert.Equal([Bao], [.. vm.Friends.FriendRows.OfType<FriendContactItemViewModel>().Select(f => f.DisplayName)]);
    }

    [Fact]
    public async Task Search_RapidTyping_RunsOneRebuild()
    {
        ContactsViewModel vm = await this.CreateAsync(MixedFriends()).ConfigureAwait(true);
        int resets = 0;
        vm.Friends.FriendRows.CollectionChanged += (_, _) => resets++;

        vm.Friends.FriendsSearchQuery = "b";
        _time.Advance(TimeSpan.FromMilliseconds(100));
        vm.Friends.FriendsSearchQuery = "ba";
        _time.Advance(TimeSpan.FromMilliseconds(100));
        vm.Friends.FriendsSearchQuery = "bao";
        _time.Advance(TimeSpan.FromMilliseconds(150));
        await vm.Friends.FriendsSearchSettled.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        Assert.Equal(1, resets);
        Assert.Equal([Bao], [.. vm.Friends.FriendRows.OfType<FriendContactItemViewModel>().Select(f => f.DisplayName)]);
    }

    [Fact]
    public async Task Search_Cleared_AppliesImmediately()
    {
        ContactsViewModel vm = await this.CreateAsync(MixedFriends()).ConfigureAwait(true);
        await this.ApplyQueryAsync(vm, "bao").ConfigureAwait(true);
        _ = Assert.Single(vm.Friends.FriendRows.OfType<FriendContactItemViewModel>());

        vm.Friends.FriendsSearchQuery = string.Empty;

        Assert.Equal(MixedFriends().Count, vm.Friends.FriendRows.OfType<FriendContactItemViewModel>().Count());
        Assert.True(vm.Friends.FriendsSearchSettled.IsCompleted);
    }

    [Fact]
    public async Task Search_PendingDebounce_FlushedByRebuildViews()
    {
        ContactsViewModel vm = await this.CreateAsync(MixedFriends()).ConfigureAwait(true);
        vm.Friends.FriendsSearchQuery = "bao";

        vm.RebuildViews();

        Assert.Equal([Bao], [.. vm.Friends.FriendRows.OfType<FriendContactItemViewModel>().Select(f => f.DisplayName)]);
        int changes = 0;
        vm.Friends.FriendRows.CollectionChanged += (_, _) => changes++;
        _time.Advance(TimeSpan.FromMilliseconds(150));
        await vm.Friends.FriendsSearchSettled.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        Assert.Equal(0, changes);
    }

    [Fact]
    public async Task FriendItems_SameMember_SameInstance_AcrossRebuildAndRefresh()
    {
        List<FriendContactItem> friends = MixedFriends();
        FriendsHolder holder = new(friends);
        ContactsViewModel vm = this.CreateViewModel(holder, () => { }, null, null, [], []);
        await vm.RefreshAsync().ConfigureAwait(true);
        Dictionary<Guid, FriendContactItemViewModel> first = Snapshot(vm);

        vm.RebuildViews();
        vm.RebuildViews();
        await vm.RefreshAsync().ConfigureAwait(true);
        foreach (KeyValuePair<Guid, FriendContactItemViewModel> kv in first)
        {
            Assert.Same(kv.Value, Snapshot(vm)[kv.Key]);
        }

        List<FriendContactItem> renamed = [.. friends];
        renamed[0] = renamed[0] with { DisplayName = "Đặng Văn An Khang" };
        holder.Friends = renamed;
        await vm.RefreshAsync().ConfigureAwait(true);
        Dictionary<Guid, FriendContactItemViewModel> second = Snapshot(vm);
        Assert.NotSame(first[friends[0].MemberId], second[friends[0].MemberId]);
        Assert.Equal("Đặng Văn An Khang", second[friends[0].MemberId].DisplayName);
        for (int i = 1; i < friends.Count; i++)
        {
            Assert.Same(first[friends[i].MemberId], second[friends[i].MemberId]);
        }

        holder.Friends = [.. friends.Skip(1)];
        await vm.RefreshAsync().ConfigureAwait(true);
        holder.Friends = friends;
        await vm.RefreshAsync().ConfigureAwait(true);
        Dictionary<Guid, FriendContactItemViewModel> third = Snapshot(vm);
        Assert.NotSame(first[friends[0].MemberId], third[friends[0].MemberId]);
        Assert.Same(first[friends[1].MemberId], third[friends[1].MemberId]);
    }

    [Fact]
    public async Task RebuildViews_Unchanged_RaisesNoCollectionReset()
    {
        ContactsViewModel vm = await this.CreateAsync(MixedFriends()).ConfigureAwait(true);
        int changes = 0;
        vm.Friends.FriendRows.CollectionChanged += (_, _) => changes++;
        vm.Friends.FriendGroups.CollectionChanged += (_, _) => changes++;
        vm.Friends.AlphabetIndexLetters.CollectionChanged += (_, _) => changes++;

        vm.RebuildViews();

        Assert.Equal(0, changes);
    }

    [Fact]
    public async Task AvatarRequests_OncePerInstance_AndOncePerRefresh()
    {
        List<FriendContactItem> friends = [];
        for (int i = 1; i <= 500; i++)
        {
            friends.Add(new FriendContactItem
            {
                MemberId = Id(i),
                DisplayName = $"Friend {i:D3}",
                Email = $"f{i}@example.test",
                AvatarObjectId = Id(10_000 + i),
            });
        }

        int requests = 0;
        List<Action<byte[]>> callbacks = [];
        void Capture(Guid objectId, Action<byte[]> cb)
        {
            _ = objectId;
            requests++;
            callbacks.Add(cb);
        }

        ContactsViewModel vm = this.CreateViewModel(new ContactsSnapshot { Friends = friends }, () => { }, Capture, null, [], []);
        await vm.RefreshAsync().ConfigureAwait(true);
        Assert.Equal(500, requests);

        vm.RebuildViews();
        vm.RebuildViews();
        vm.RebuildViews();
        await this.ApplyQueryAsync(vm, "friend 00").ConfigureAwait(true);
        Assert.Equal(500, requests);

        vm.Friends.FriendsSearchQuery = string.Empty;
        Assert.Equal(500, requests);

        // A refresh is the retry trigger for rows that still have no avatar.
        await vm.RefreshAsync().ConfigureAwait(true);
        Assert.Equal(1000, requests);

        // A friend whose bytes arrived must not be requested again on the next refresh.
        callbacks[0]([1, 2, 3]);
        await vm.RefreshAsync().ConfigureAwait(true);
        Assert.Equal(1000 + 499, requests);
    }

    [Fact]
    public async Task Sort_EqualFoldedNames_BreakTieByMemberId_BothDirections()
    {
        ContactsViewModel vm = await this.CreateAsync(
        [
            Friend(3, "Bảo"),
            Friend(1, "Bao"),
            Friend(2, "bao"),
        ]).ConfigureAwait(true);

        Assert.Equal([Id(1), Id(2), Id(3)], [.. vm.Friends.FriendRows.OfType<FriendContactItemViewModel>().Select(f => f.MemberId)]);

        vm.Friends.ToggleFriendsSortCommand.Execute(null);

        Assert.Equal([Id(1), Id(2), Id(3)], [.. vm.Friends.FriendRows.OfType<FriendContactItemViewModel>().Select(f => f.MemberId)]);
    }

    [Fact]
    public async Task FriendRows_FlatListIsHeaderThenItems()
    {
        ContactsViewModel vm = await this.CreateAsync(MixedFriends()).ConfigureAwait(true);

        string[] shape = [.. vm.Friends.FriendRows.Select(r => r is ContactAlphaHeaderRowViewModel h ? "H:" + h.Letter : "F:" + ((FriendContactItemViewModel)r).DisplayName)];

        Assert.Equal(
            ["H:#", "F:" + Minh123, "H:A", "F:" + An, "H:B", "F:" + Bao, "F:" + Binh, "H:D", "F:" + DangVanAn, "H:Z", "F:" + Zoe, "H:#", "F:" + Bracket],
            shape);
    }

    private static Dictionary<Guid, FriendContactItemViewModel> Snapshot(ContactsViewModel vm)
        => vm.Friends.FriendRows.OfType<FriendContactItemViewModel>().ToDictionary(f => f.MemberId);

    private sealed class FriendsHolder(List<FriendContactItem> friends)
    {
        public List<FriendContactItem> Friends { get; set; } = friends;
    }

    // ---- helpers ----------------------------------------------------------------------------

    private static Guid Id(int n) => new($"00000000-0000-0000-0000-{n:D12}");

    private static string[] Names(ContactAlphaGroupViewModel g) => [.. g.Items.Select(i => i.DisplayName)];

    private static FriendContactItem Friend(int n, string name, string? email = null)
        => new() { MemberId = Id(n), DisplayName = name, Email = email ?? $"u{n}@example.test" };

    private static List<FriendContactItem> MixedFriends(Func<string, int, string>? emailFor = null)
    {
        string[] names = [DangVanAn, An, Bao, Binh, Minh123, Zoe, Bracket];
        List<FriendContactItem> list = [];
        for (int i = 0; i < names.Length; i++)
        {
            list.Add(Friend(i + 1, names[i], emailFor?.Invoke(names[i], i)));
        }

        return list;
    }

    private Task<ContactsViewModel> CreateAsync(
        IReadOnlyList<FriendContactItem> friends,
        IReadOnlyList<ConversationRoomItem>? rooms = null,
        IReadOnlyList<ConversationLabelItem>? labels = null)
        => this.CreateCoreAsync(new ContactsSnapshot { Friends = friends }, rooms ?? [], labels ?? []);

    private async Task<ContactsViewModel> CreateCoreAsync(
        ContactsSnapshot snapshot,
        IReadOnlyList<ConversationRoomItem> rooms,
        IReadOnlyList<ConversationLabelItem> labels)
    {
        ContactsViewModel vm = this.CreateViewModel(snapshot, () => { }, null, null, rooms, labels);
        await vm.RefreshAsync().ConfigureAwait(true);
        return vm;
    }

    private ContactsViewModel CreateViewModel(
        FriendsHolder holder,
        Action onSnapshotApplied,
        Action<Guid, Action<byte[]>>? requestAvatar,
        Func<Guid, byte[]?>? tryGetAvatar,
        IReadOnlyList<ConversationRoomItem> rooms,
        IReadOnlyList<ConversationLabelItem> labels)
    {
        IContactWorkspaceSession session = Substitute.For<IContactWorkspaceSession>();
        _ = session.LoadContactsAsync(Arg.Any<System.Threading.CancellationToken>())
            .Returns(_ => Task.FromResult(new ContactsSnapshot { Friends = holder.Friends }));
        return this.Build(session, onSnapshotApplied, requestAvatar, tryGetAvatar, rooms, labels);
    }

    private ContactsViewModel CreateViewModel(
        ContactsSnapshot snapshot,
        Action onSnapshotApplied,
        Action<Guid, Action<byte[]>>? requestAvatar,
        Func<Guid, byte[]?>? tryGetAvatar,
        IReadOnlyList<ConversationRoomItem> rooms,
        IReadOnlyList<ConversationLabelItem> labels)
    {
        IContactWorkspaceSession session = Substitute.For<IContactWorkspaceSession>();
        _ = session.LoadContactsAsync(Arg.Any<System.Threading.CancellationToken>()).Returns(Task.FromResult(snapshot));
        return this.Build(session, onSnapshotApplied, requestAvatar, tryGetAvatar, rooms, labels);
    }

    private ContactsViewModel Build(
        IContactWorkspaceSession session,
        Action onSnapshotApplied,
        Action<Guid, Action<byte[]>>? requestAvatar,
        Func<Guid, byte[]?>? tryGetAvatar,
        IReadOnlyList<ConversationRoomItem> rooms,
        IReadOnlyList<ConversationLabelItem> labels)
    {
        return new ContactsViewModel(
            session,
            _loc,
            _time,
            () => rooms,
            () => labels,
            _ => Task.CompletedTask,
            _ => Task.CompletedTask,
            _ => Task.CompletedTask,
            _ => Task.CompletedTask,
            onSnapshotApplied,
            requestAvatar,
            tryGetAvatar);
    }

    private async Task ApplyQueryAsync(ContactsViewModel vm, string query)
    {
        vm.Friends.FriendsSearchQuery = query;
        _time.Advance(FriendsListViewModel.FriendsSearchDebounce);
        await vm.Friends.FriendsSearchSettled.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
    }
}

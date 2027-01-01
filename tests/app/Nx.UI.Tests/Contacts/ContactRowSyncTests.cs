// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Contacts.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.ViewModels.Workspace.Contacts;
using Xunit;

namespace Nx.UI.Tests.Contacts;

/// <summary>A refresh of the friends and the groups changes only the rows of what changed.</summary>
public sealed class ContactRowSyncTests
{
    private readonly List<FriendContactItem> _friends = [.. Enumerable.Range(1, 60).Select(static i => Friend(i, $"{(char)('A' + (i / 10))} Bạn {i:D2}"))];

    private readonly List<ConversationRoomItem> _rooms = [.. Enumerable.Range(1, 60).Select(static i => Room(i, $"Nhóm {i:D2}", 100 - i))];

    [Theory]
    [InlineData("nothing", 0)]
    [InlineData("renamed", 1)]
    [InlineData("added", 1)]
    [InlineData("removed", 1)]
    public async Task OneChangedFriend_ChangesOneRow(string what, int expected)
    {
        ContactsViewModel vm = await this.CreateAsync().ConfigureAwait(true);
        object[] before = [.. vm.Friends.FriendRows];
        List<NotifyCollectionChangedEventArgs> changes = [];
        vm.Friends.FriendRows.CollectionChanged += (_, e) => changes.Add(e);

        switch (what)
        {
            case "renamed":
                this._friends[14] = Friend(15, "B Bạn 15 mới");
                break;
            case "added":
                this._friends.Add(Friend(99, "C Bạn 99"));
                break;
            case "removed":
                this._friends.RemoveAt(14);
                break;
            default:
                break;
        }

        await vm.RefreshAsync().ConfigureAwait(true);

        Assert.DoesNotContain(changes, static e => e.Action == NotifyCollectionChangedAction.Reset);
        Assert.Equal(expected, changes.Sum(static e => Math.Max(e.NewItems?.Count ?? 0, e.OldItems?.Count ?? 0)));

        // Every other row is the object it was.
        Assert.Equal(expected == 0 || what == "added" ? before.Length : before.Length - 1, vm.Friends.FriendRows.Intersect(before).Count());
    }

    [Fact]
    public async Task AGroupThatChanges_KeepsItsItem_AndItsRowIsNotReplaced()
    {
        ContactsViewModel vm = await this.CreateAsync().ConfigureAwait(true);
        JoinedGroupContactItemViewModel[] before = [.. vm.Groups.JoinedGroups];
        int changes = 0;
        List<string?> told = [];
        vm.Groups.JoinedGroups.CollectionChanged += (_, _) => changes++;
        before[5].PropertyChanged += (_, e) => told.Add(e.PropertyName);

        this._rooms[5] = this._rooms[5] with { Title = "Nhóm đổi tên", MemberCount = 9 };
        await vm.RefreshAsync().ConfigureAwait(true);

        Assert.Equal(0, changes);
        Assert.Equal(before, vm.Groups.JoinedGroups);
        Assert.Equal("Nhóm đổi tên", before[5].Title);
        Assert.Contains(nameof(JoinedGroupContactItemViewModel.Title), told);
        Assert.Contains(nameof(JoinedGroupContactItemViewModel.MemberCountText), told);
    }

    [Fact]
    public async Task AGroupThatIsActive_MovesAlone()
    {
        ContactsViewModel vm = await this.CreateAsync().ConfigureAwait(true);
        JoinedGroupContactItemViewModel[] before = [.. vm.Groups.JoinedGroups];
        List<NotifyCollectionChangedEventArgs> changes = [];
        vm.Groups.JoinedGroups.CollectionChanged += (_, e) => changes.Add(e);

        this._rooms[40] = this._rooms[40] with { LastActivityAtUtc = Room(0, string.Empty, 200).LastActivityAtUtc };
        await vm.RefreshAsync().ConfigureAwait(true);

        Assert.Equal([before[40], .. before.Where((_, i) => i != 40)], vm.Groups.JoinedGroups);
        Assert.Equal([NotifyCollectionChangedAction.Remove, NotifyCollectionChangedAction.Add], [.. changes.Select(static e => e.Action)]);
        Assert.All(changes, e => Assert.Same(before[40], Assert.Single((e.NewItems ?? e.OldItems)!.Cast<object>())));
    }

    [Fact]
    public async Task ASearchThatChangesMostRows_ReplacesThem_AndKeepsTheItems()
    {
        ContactsViewModel vm = await this.CreateAsync().ConfigureAwait(true);
        JoinedGroupContactItemViewModel kept = vm.Groups.JoinedGroups.Single(static g => g.Title == "Nhóm 07");
        List<NotifyCollectionChangedAction> changes = [];
        vm.Groups.JoinedGroups.CollectionChanged += (_, e) => changes.Add(e.Action);

        vm.Groups.GroupsSearchQuery = "nhom 07";

        Assert.Same(kept, Assert.Single(vm.Groups.JoinedGroups));
        vm.Groups.GroupsSearchQuery = string.Empty;
        Assert.Equal(60, vm.Groups.JoinedGroups.Count);
        Assert.Contains(kept, vm.Groups.JoinedGroups);
        Assert.Contains(NotifyCollectionChangedAction.Reset, changes);
    }

    private static FriendContactItem Friend(int number, string name)
        => new() { MemberId = new Guid(number, 0, 0, new byte[8]), DisplayName = name, Email = $"u{number}@example.test" };

    private static ConversationRoomItem Room(int number, string title, int hour)
        => new()
        {
            RoomId = new Guid(number, 1, 0, new byte[8]),
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.PublicChannel,
            Title = title,
            MemberCount = 3,
            LastActivityAtUtc = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero).AddHours(hour),
        };

    private async Task<ContactsViewModel> CreateAsync()
    {
        IContactWorkspaceSession session = Substitute.For<IContactWorkspaceSession>();
        _ = session.LoadContactsAsync(Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(new ContactsSnapshot { Friends = [.. this._friends] }));
        ContactsViewModel vm = new(
            session,
            new LocalizationService(),
            new FakeTimeProvider(),
            static action => action(),
            () => this._rooms,
            static () => [],
            static _ => Task.CompletedTask,
            static _ => Task.CompletedTask,
            static _ => Task.CompletedTask,
            static _ => Task.CompletedTask,
            static () => { });
        await vm.RefreshAsync().ConfigureAwait(true);
        return vm;
    }
}

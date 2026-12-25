// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.UI.Core.Models;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Workspace;
using Nx.UI.ViewModels.Workspace.Contacts;
using Xunit;

namespace Nx.UI.Tests.Contacts;

/// <summary>Contacts projections rebuild only when an input they read changed, not on every conversation-list refresh.</summary>
[Collection("Headless")]
public sealed class ContactsRebuildGateTests
{
    private static readonly Guid s_dm = Guid.Parse("01930000-0000-7000-8000-00000000c001");
    private static readonly Guid s_newest = Guid.Parse("01930000-0000-7000-8000-00000000c002");
    private static readonly Guid s_older = Guid.Parse("01930000-0000-7000-8000-00000000c003");

    [Fact]
    public Task IncomingMessage_InDirectRoom_DoesNotRebuildContacts()
        => RunAsync(async (h, counter) =>
        {
            h.Push(NotifyLevelWorkspaceHarness.Incoming(s_dm, 2));
            Assert.Equal(0, counter.Count);
            await Task.CompletedTask.ConfigureAwait(true);
        });

    [Fact]
    public Task IncomingMessage_InNewestChannel_DoesNotRebuildContacts()
        => RunAsync(async (h, counter) =>
        {
            h.Push(NotifyLevelWorkspaceHarness.Incoming(s_newest, 2));
            Assert.Equal(0, counter.Count);
            await Task.CompletedTask.ConfigureAwait(true);
        });

    [Fact]
    public Task IncomingMessage_ThatReordersChannels_RebuildsContactsOnce()
        => RunAsync(async (h, counter) =>
        {
            ChatMessageItemFactory.PushAt(h, s_older, 2, NotifyLevelWorkspaceHarness.Now.AddMinutes(30));
            Assert.Equal(1, counter.Count);
            Assert.Equal(s_older, h.Vm.Contacts.Groups.JoinedGroups[0].RoomId);
            await Task.CompletedTask.ConfigureAwait(true);
        });

    [Fact]
    public Task UnreadAndMentionChange_DoesNotRebuildContacts()
        => RunAsync(async (h, counter) =>
        {
            h.Push(NotifyLevelWorkspaceHarness.Incoming(s_dm, 2, mentionsMe: true, direct: true));
            Assert.Equal(0, counter.Count);
            await Task.CompletedTask.ConfigureAwait(true);
        });

    [Fact]
    public Task LabelsChanged_RebuildsContacts()
        => RunAsync(async (h, counter) =>
        {
            ConversationLabelItem label = new()
            {
                LabelId = Guid.NewGuid(),
                Name = "Quan trong",
                ColorIndex = 2,
                SortOrder = 0,
                RoomIds = [s_newest],
            };
            RaiseLabels(h, label);
            Assert.True(counter.Count >= 1);
            _ = Assert.Single(h.Vm.Contacts.AvailableLabels);
            await Task.CompletedTask.ConfigureAwait(true);
        });

    [Fact]
    public Task DirectRoomCreated_RebuildsContacts()
        => RunAsync(async (h, counter) =>
        {
            Guid peer = Guid.NewGuid();
            ConversationRoomItem created = NotifyLevelWorkspaceHarness.Room(Guid.NewGuid(), ConversationKind.Direct, NotifyLevel.Default) with
            {
                PeerMemberId = peer,
            };
            _ = h.Session.OpenDirectConversationAsync(peer, Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<ConversationRoomItem?>(created));
            await h.Vm.OpenDirectConversationWithMemberAsync(peer).ConfigureAwait(true);
            Assert.True(counter.Count >= 1);
        });

    [Fact]
    public Task GroupLeft_RebuildsContactsExactlyOnce()
        => RunAsync(async (h, counter) =>
        {
            _ = h.Session.LeaveRoomAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
            int before = h.Vm.Contacts.Groups.JoinedGroups.Count;
            JoinedGroupContactItemViewModel first = h.Vm.Contacts.Groups.JoinedGroups[0];
            await first.LeaveGroupCommand.ThenConfirmAsync(h.Vm.Room.RoomActions.Confirmation).ConfigureAwait(true);
            Assert.Equal(1, counter.Count);
            Assert.Equal(before - 1, h.Vm.Contacts.Groups.JoinedGroups.Count);
        });

    [Fact]
    public Task ChannelRenamedOrMemberCountChanged_RebuildsContacts()
        => RunAsync(async (h, counter) =>
        {
            _ = h.Session.UpdateRoomProfileAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(OpStatus.Ok));
            Guid active = h.Vm.Room.ActiveRoomId;
            Assert.Contains(h.Vm.Contacts.Groups.JoinedGroups, g => g.RoomId == active);
            await h.Vm.HeaderEditOrProfileCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.True(h.Vm.Room.EditRoomProfileModal.IsOpen);
            h.Vm.Room.EditRoomProfileModal.Name = "Ten moi rat dac biet";
            await h.Vm.Room.EditRoomProfileModal.SaveCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.True(counter.Count >= 1);
            bool found = false;
            for (int i = 0; i < h.Vm.Contacts.Groups.JoinedGroups.Count; i++)
            {
                found |= h.Vm.Contacts.Groups.JoinedGroups[i].RoomId == active
                    && h.Vm.Contacts.Groups.JoinedGroups[i].Title == "Ten moi rat dac biet";
            }

            Assert.True(found);
        });

    [Fact]
    public Task ContactsChanged_RebuildsContactsExactlyOnce()
        => RunAsync(async (h, counter) =>
        {
            Guid friendId = Guid.NewGuid();
            ContactsSnapshot snapshot = new()
            {
                Friends = [new FriendContactItem { MemberId = friendId, DisplayName = "Ban be" }],
            };
            _ = h.Session.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(snapshot));
            h.Session.ContactsChanged += Raise.Event<Action>();
            Assert.Equal(1, counter.Count);
            Assert.True(h.Vm.Contacts.IsFriend(friendId));
            await Task.CompletedTask.ConfigureAwait(true);
        });

    [Fact]
    public Task MinuteBoundary_RebuildsContactsOnce()
        => RunAsync(async (h, counter) =>
        {
            h.Time.Advance(TimeSpan.FromSeconds(61));
            h.Push(NotifyLevelWorkspaceHarness.Incoming(s_dm, 2));
            Assert.Equal(1, counter.Count);
            h.Push(NotifyLevelWorkspaceHarness.Incoming(s_dm, 3));
            Assert.Equal(1, counter.Count);
            await Task.CompletedTask.ConfigureAwait(true);
        });

    private static void RaiseLabels(NotifyLevelWorkspaceHarness h, ConversationLabelItem label)
    {
        IReadOnlyList<ConversationLabelItem> labels = [label];
        h.Session.LabelsChanged += Raise.Event<Action<IReadOnlyList<ConversationLabelItem>>>(labels);
    }

    private static async Task RunAsync(Func<NotifyLevelWorkspaceHarness, RebuildCounter, Task> body)
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                ConversationRoomItem newest = NotifyLevelWorkspaceHarness.Room(s_newest, ConversationKind.PublicChannel, NotifyLevel.Default);
                ConversationRoomItem older = NotifyLevelWorkspaceHarness.Room(s_older, ConversationKind.PrivateChannel, NotifyLevel.Default) with
                {
                    LastActivityAtUtc = NotifyLevelWorkspaceHarness.Now.AddHours(-2),
                };
                ConversationRoomItem dm = NotifyLevelWorkspaceHarness.Room(s_dm, ConversationKind.Direct, NotifyLevel.Default) with
                {
                    PeerMemberId = Guid.Parse("01930000-0000-7000-8000-00000000c0aa"),
                };
                NotifyLevelWorkspaceHarness h = new([newest, older, dm]);
                await using (h.Vm.ConfigureAwait(true))
                {
                    await h.Vm.InitializeAsync().ConfigureAwait(true);
                    RebuildCounter counter = new(h.Vm.Contacts);
                    await body(h, counter).ConfigureAwait(true);
                    counter.Dispose();
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    private sealed class RebuildCounter : IDisposable
    {
        private readonly ContactsViewModel _contacts;

        public RebuildCounter(ContactsViewModel contacts)
        {
            _contacts = contacts;
            _contacts.PropertyChanged += this.OnChanged;
        }

        public int Count { get; private set; }

        public void Dispose() => _contacts.PropertyChanged -= this.OnChanged;

        private void OnChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(ContactsViewModel.ActiveTabTitle))
            {
                this.Count++;
            }
        }
    }

    private static class ChatMessageItemFactory
    {
        public static void PushAt(NotifyLevelWorkspaceHarness h, Guid roomId, long seq, DateTimeOffset createdAt)
            => h.Push(NotifyLevelWorkspaceHarness.Incoming(roomId, seq) with { CreatedAtUtc = createdAt });
    }
}

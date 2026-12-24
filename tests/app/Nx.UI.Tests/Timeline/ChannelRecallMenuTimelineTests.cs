// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Omnichannel;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase.Fakes;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests.Timeline;

/// <summary>Which messages offer "Thu hồi" in omnichannel rooms, driven through the real projector.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources; the view model is disposed via await using.")]
public sealed class ChannelRecallMenuTimelineTests
{
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000f501");
    private static readonly Guid s_me = Guid.Parse("01930000-0000-7000-8000-00000000f510");
    private static readonly Guid s_peer = Guid.Parse("01930000-0000-7000-8000-00000000f511");
    private static readonly Guid s_message = Guid.Parse("01930000-0000-7000-8000-00000000f5a1");
    private static readonly DateTimeOffset s_now = new(2026, 12, 19, 13, 30, 0, TimeSpan.Zero);

    public static TheoryData<string, ChannelKind?, bool, bool> Cases => new()
    {
        { "own sent zalo within window", ChannelKind.ZaloPersonal, true, true },
        { "facebook messenger", ChannelKind.FacebookPage, true, false },
        { "no handle permission", ChannelKind.ZaloPersonal, false, false },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Offered_OnlyForZaloWithHandle(string name, ChannelKind? kind, bool handle, bool expected)
    {
        Harness h = await Harness.CreateAsync(Own(), kind, handle: handle).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Assert.True(expected == h.Entry().CanRecallMessage, name);
            Assert.Equal(expected, h.Entry().RecallMessageCommand is not null);
        }
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(24 * 60 * 60 * 1000, true)]
    [InlineData((24 * 60 * 60 * 1000) + 1, false)]
    public async Task Window_IsInclusiveAtTwentyFourHours(long ageMs, bool expected)
    {
        Harness h = await Harness.CreateAsync(Own() with { CreatedAtUtc = s_now.AddMilliseconds(-ageMs) }).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Assert.Equal(expected, h.Entry().CanRecallMessage);
        }
    }

    [Fact]
    public async Task CustomerMessage_IsNotOffered()
    {
        Harness h = await Harness.CreateAsync(Own() with { IsMine = false, SenderId = s_peer }).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Assert.False(h.Entry().CanRecallMessage);
        }
    }

    [Fact]
    public async Task InternalNote_IsNotOffered()
    {
        Harness h = await Harness.CreateAsync(Own() with { IsInternalNote = true }).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Assert.False(h.Entry().CanRecallMessage);
        }
    }

    [Fact]
    public async Task AlreadyRecalled_IsNotOffered()
    {
        Harness h = await Harness.CreateAsync(Own() with { IsRecalled = true, Body = string.Empty }).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Assert.False(h.Entry().CanRecallMessage);
        }
    }

    [Theory]
    [InlineData(MessageDeliveryState.Failed)]
    [InlineData(MessageDeliveryState.PartiallySent)]
    public async Task UnsentDeliveryStates_AreNotOffered(MessageDeliveryState state)
    {
        Harness h = await Harness.CreateAsync(Own() with { DeliveryState = state }).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Assert.False(h.Entry().CanRecallMessage);
        }
    }

    [Fact]
    public async Task OverseeRoom_IsNotOffered()
    {
        Harness h = await Harness.CreateAsync(Own(), oversee: true).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Assert.False(h.Entry().CanRecallMessage);
        }
    }

    [Fact]
    public async Task GrantingHandle_FlipsTheSameEntryWithoutReselecting()
    {
        Harness h = await Harness.CreateAsync(Own(), handle: false).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Assert.False(h.Entry().CanRecallMessage);

            h.GrantHandle();

            Assert.True(h.Entry().CanRecallMessage);
            Assert.NotNull(h.Entry().RecallMessageCommand);
        }
    }

    [Fact]
    public async Task RecalledPush_ConvergesToTombstoneAndHidesTheItem()
    {
        Harness h = await Harness.CreateAsync(Own()).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Assert.True(h.Entry().CanRecallMessage);

            h.Raise(Own() with { Body = string.Empty, IsRecalled = true, ModSeq = 5 });

            MessageEntryViewModel entry = h.Entry();
            Assert.True(entry.IsRecalled);
            Assert.Equal(h.Loc.Get("MessageRecalledTombstone"), entry.RecalledText);
            Assert.False(entry.CanRecallMessage);
        }
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, false, false)]
    public async Task InternalChat_KeepsTodaysRules(bool mine, bool moderator, bool expected)
    {
        ChatMessageItem msg = Own() with { IsMine = mine, SenderId = mine ? s_me : s_peer };
        Harness h = await Harness.CreateAsync(msg, null, role: moderator ? RoomMemberRole.Moderator : RoomMemberRole.Member).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Assert.Equal(expected, h.Entry().CanRecallMessage);
        }
    }

    [Fact]
    public async Task InternalChat_ModeratorMayRecallOthers()
    {
        Harness h = await Harness.CreateAsync(Own() with { IsMine = false, SenderId = s_peer }, null, role: RoomMemberRole.Moderator).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Assert.True(h.Entry().CanRecallMessage);
        }
    }

    internal static ChatMessageItem Own()
        => new()
        {
            MessageId = s_message,
            RoomId = s_room,
            RoomSeq = 1,
            SenderId = s_me,
            SenderName = "Tôi",
            IsMine = true,
            Body = "xin chào",
            DeliveryState = MessageDeliveryState.Sent,
            CreatedAtUtc = s_now.AddMinutes(-5),
        };

    internal sealed class Harness
    {
        private readonly Action<ChatMessageItem> _raise;
        private readonly Action<OmnichannelPermissionSet> _raisePermissions;

        private Harness(IWorkspaceSession session, WorkspaceViewModel vm, LocalizationService loc, Action<ChatMessageItem> raise, Action<OmnichannelPermissionSet> raisePermissions)
        {
            this.Session = session;
            this.Vm = vm;
            this.Loc = loc;
            _raise = raise;
            _raisePermissions = raisePermissions;
        }

        public IWorkspaceSession Session { get; }

        public WorkspaceViewModel Vm { get; }

        public LocalizationService Loc { get; }

        public void Raise(ChatMessageItem message) => _raise(message);

        public void GrantHandle() => _raisePermissions(OmnichannelPermissionSet.Create([OmnichannelPermissions.Read, OmnichannelPermissions.Handle]));

        public MessageEntryViewModel Entry()
            => this.Vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single(m => m.MessageId == s_message);

        public static async Task<Harness> CreateAsync(
            ChatMessageItem message,
            ChannelKind? kind = ChannelKind.ZaloPersonal,
            bool handle = true,
            bool oversee = false,
            bool assign = false,
            RoomMemberRole role = RoomMemberRole.Member,
            bool group = false,
            int groupMemberCount = 5,
            string contactName = "",
            Guid secondRoomId = default)
        {
            IWorkspaceSession session = Substitute.For<IWorkspaceSession>();
            _ = session.Account.Returns(new ServerAccountDescriptor
            {
                ScopeKey = "0123456789abcdef",
                Server = new PinnedServerEndpoint
                {
                    HostKey = "chat.example.test:443",
                    WebSocketUrl = "wss://chat.example.test/ws/",
                    ServerPublicKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
                },
                OrganizationId = Guid.Parse("01930000-0000-7000-8000-000000000001"),
                OrganizationName = "Organization",
                OrganizationSlug = "organization",
                MemberId = s_me,
                DisplayName = "Tôi",
            });
            List<string> perms = [OmnichannelPermissions.Read];
            if (handle)
            {
                perms.Add(OmnichannelPermissions.Handle);
            }

            if (assign)
            {
                perms.Add(OmnichannelPermissions.Assign);
            }

            _ = session.OmnichannelPermissions.Returns(OmnichannelPermissionSet.Create(perms));
            bool external = kind != null;
            ConversationRoomItem room = new()
            {
                RoomId = s_room,
                Section = external ? WorkspaceSection.Omnichannel : WorkspaceSection.InternalChat,
                Kind = group ? ConversationKind.ExternalCustomer : external ? ConversationKind.Direct : ConversationKind.PublicChannel,
                ExternalChannel = kind,
                IsOverseeReadOnly = oversee,
                IsGroup = group,
                GroupMemberCount = group ? groupMemberCount : 0,
                Title = "Khách",
                ContactName = contactName,
                MyRole = role,
                LastSeq = 1,
                LastReadSeq = 1,
                LastActivityAtUtc = s_now,
            };
            _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([]));
            _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>(
                secondRoomId == Guid.Empty ? [room] : [room, room with { RoomId = secondRoomId, Title = "Phòng hai" }]));
            _ = session.LoadMessagesAsync(s_room, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([message]));
            _ = session.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(ContactsSnapshot.Empty));
            LocalizationService loc = new();
            WorkspaceViewModel vm = new(session, new SynchronousUIDispatcher(), loc, new InMemoryFilePickerService(), new FakeTimeProvider(s_now));
            await vm.InitializeAsync().ConfigureAwait(true);
            vm.MessageTimeline.UpdateScrollAtBottom(false);
            if (external)
            {
                vm.Navigation.ActiveSection = WorkspaceSection.Omnichannel;
            }

            await vm.SelectRoomAsync(s_room).ConfigureAwait(true);

            return new Harness(
                session,
                vm,
                loc,
                m => session.MessageReceived += NSubstitute.Raise.Event<Action<ChatMessageItem>>(m),
                p => session.OmnichannelPermissionsChanged += NSubstitute.Raise.Event<Action<OmnichannelPermissionSet>>(p));
        }
    }
}

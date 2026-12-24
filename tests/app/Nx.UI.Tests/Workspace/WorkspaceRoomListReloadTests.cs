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
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Shell.Services.Session;
using Nx.Socket.Chat;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Platform;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests.Workspace;

/// <summary>A room list asked for before something arrived does not take it back; what only the server knows still wins.</summary>
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class WorkspaceRoomListReloadTests
{
    private static readonly Guid s_first = Guid.Parse("01930000-0000-7000-8000-00000000e001");
    private static readonly Guid s_second = Guid.Parse("01930000-0000-7000-8000-00000000e002");
    private static readonly Guid s_peer = Guid.Parse("01930000-0000-7000-8000-00000000e003");
    private static readonly DateTimeOffset s_now = new(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _time = new(s_now);
    private readonly Dictionary<Guid, List<ChatMessageItem>> _messages = new()
    {
        [s_first] = [Message(s_first, 1), Message(s_first, 2)],
        [s_second] = [Message(s_second, 1)],
    };

    private List<ConversationRoomItem> _rooms = [First(), Second()];
    private TaskCompletionSource<IReadOnlyList<ConversationRoomItem>>? _held;
    private readonly IWorkspaceSession _session;
    private int _listRequests;

    public WorkspaceRoomListReloadTests() => _session = this.CreateSession();

    [SingleThreadFact]
    public async Task ANewMessageDuringTheLoad_KeepsItsBadgePreviewAndPlace()
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            this.BeginReload();
            this.Push(Message(s_second, 2));
            this.EndReload(First(), Second());

            ConversationListItemViewModel room = Shown(vm, s_second);
            Assert.Equal((1, 0, "m2"), (room.UnreadCount, room.MentionCount, room.PreviewText));
            Assert.Equal(s_second, vm.ConversationList.Conversations[0].RoomId);
        }
    }

    [SingleThreadFact]
    public async Task AMentionDuringTheLoad_KeepsItsBadge()
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            this.BeginReload();
            this.Push(Message(s_second, 2) with { MentionsMe = true });
            this.EndReload(First(), Second());

            Assert.Equal((1, 1), (Shown(vm, s_second).UnreadCount, Shown(vm, s_second).MentionCount));
        }
    }

    [SingleThreadFact]
    public async Task AMessageReadAtOnceInTheOpenRoom_StaysRead()
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            this.BeginReload();
            this.Push(Message(s_first, 3));
            this.EndReload(First(), Second());

            ConversationListItemViewModel room = Shown(vm, s_first);
            Assert.Equal((0, "m3"), (room.UnreadCount, room.PreviewText));
        }
    }

    [SingleThreadTheory]
    [InlineData(3L, 0, 0)]
    [InlineData(2L, 1, 0)]
    public async Task AReadOnAnotherDeviceDuringTheLoad_IsNotUndone(long readSeq, int unread, int mentions)
    {
        ConversationRoomItem unreadRoom = Second() with { LastSeq = 3, LastReadSeq = 1, UnreadCount = 2, MentionCount = 1 };
        _rooms = [First(), unreadRoom];
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            this.BeginReload();
            _session.RoomReadStateUpdated += Raise.Event<Action<Guid, long, int>>(s_second, readSeq, mentions);
            this.EndReload(First(), unreadRoom);

            Assert.Equal((unread, mentions), (Shown(vm, s_second).UnreadCount, Shown(vm, s_second).MentionCount));
        }
    }

    [SingleThreadFact]
    public async Task AMuteAndAPinDuringTheLoad_AreKept()
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            this.BeginReload();
            _session.RoomPreferencesChanged += Raise.Event<Action<IReadOnlyList<ConversationRoomItem>>>(
                new List<ConversationRoomItem> { Second() with { IsPinned = true, IsMuted = true, MutedUntilUtc = DateTimeOffset.MaxValue } });
            this.EndReload(First(), Second());

            Assert.True(Shown(vm, s_second).IsPinned);
            Assert.True(Shown(vm, s_second).IsMuted);
        }
    }

    [SingleThreadFact]
    public async Task ACustomerPushDuringTheLoad_IsKept()
    {
        ConversationRoomItem customer = Second() with { Section = WorkspaceSection.Omnichannel, LastSeq = 1 };
        _rooms = [First(), customer];
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            this.BeginReload();
            _session.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(customer with
            {
                Title = "Khách mới",
                LastSeq = 2,
                UnreadCount = 2,
                LastMessagePreview = "xin chào",
                LastActivityAtUtc = s_now.AddMinutes(1),
            });
            this.EndReload(First(), customer);
            // On a phone, changing section shows the list and reads nothing.
            vm.SetCompactLayout(true);
            vm.BackToConversationListCommand.Execute(null);
            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);

            ConversationListItemViewModel room = Shown(vm, s_second);
            Assert.Equal(("Khách mới", 2, "xin chào"), (room.Title, room.UnreadCount, room.PreviewText));
        }
    }

    [SingleThreadTheory]
    [InlineData(true, false, false, 1)]
    [InlineData(false, false, false, 0)]
    [InlineData(false, true, false, 0)]
    [InlineData(false, false, true, 0)]
    public async Task InACustomerConversation_OnlyTheCustomersMessageCounts_AlsoDuringALoad(bool fromCustomer, bool colleague, bool note, int expected)
    {
        ConversationRoomItem customer = Second() with { Section = WorkspaceSection.Omnichannel, LastSeq = 1 };
        _rooms = [First(), customer];
        foreach (bool duringLoad in new[] { false, true })
        {
            WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
            await using (vm.ConfigureAwait(true))
            {
                // On a phone, the list reads nothing.
                vm.SetCompactLayout(true);
                vm.BackToConversationListCommand.Execute(null);
                await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
                if (duringLoad)
                {
                    this.BeginReload();
                }

                // Neither a reply typed in the provider app nor a customer of a group has to carry a name or a member.
                this.Push(Message(s_second, 2) with
                {
                    IsFromCustomer = fromCustomer,
                    IsAgentSent = colleague,
                    IsInternalNote = note,
                    SenderId = colleague || note ? Guid.NewGuid() : Guid.Empty,
                    SenderName = string.Empty,
                });
                if (duringLoad)
                {
                    this.EndReload(First(), customer);
                }

                ConversationListItemViewModel room = Shown(vm, s_second);
                Assert.Equal(expected, room.UnreadCount);
                Assert.Contains("m2", room.PreviewText, StringComparison.Ordinal);
            }
        }
    }

    [SingleThreadFact]
    public async Task ACustomersMessageAfterItsConversationPush_DuringALoad_IsCounted()
    {
        ConversationRoomItem customer = Second() with { Section = WorkspaceSection.Omnichannel, LastSeq = 1 };
        _rooms = [First(), customer];
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            vm.SetCompactLayout(true);
            vm.BackToConversationListCommand.Execute(null);
            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
            this.BeginReload();
            // The conversation arrives first: its head is ahead of what its count covers.
            _session.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(customer with { LastSeq = 2 });
            this.Push(Message(s_second, 2) with { IsFromCustomer = true });
            this.EndReload(First(), customer);

            Assert.Equal(1, Shown(vm, s_second).UnreadCount);
        }
    }

    [SingleThreadFact]
    public async Task MessagesMissedOffline_AndOneArrivingDuringTheLoad_AreCountedOnceEach()
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            this.BeginReload();
            // The list was computed up to sequence 6; 6 is pushed as well, 7 came after the list.
            this.Push(Message(s_second, 6));
            this.Push(Message(s_second, 7) with { MentionsMe = true });
            this.EndReload(First(), Second() with { LastSeq = 6, UnreadCount = 5, MentionCount = 1 });

            Assert.Equal((6, 2), (Shown(vm, s_second).UnreadCount, Shown(vm, s_second).MentionCount));
        }
    }

    [SingleThreadFact]
    public async Task AMessageAlreadyInTheList_AndPushedAfterTheLoad_IsCountedOnce()
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            this.BeginReload();
            this.EndReload(First(), Second() with { LastSeq = 2, UnreadCount = 1 });
            this.Push(Message(s_second, 2));

            Assert.Equal(1, Shown(vm, s_second).UnreadCount);
        }
    }

    [SingleThreadFact]
    public async Task TheNewestMessageOfARoomFirstListed_AndPushedAfterTheLoad_IsCountedOnce()
    {
        _rooms = [First()];
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            this.BeginReload();
            this.EndReload(First(), Second() with { LastSeq = 2, UnreadCount = 1 });
            this.Push(Message(s_second, 2));

            Assert.Equal(1, Shown(vm, s_second).UnreadCount);
        }
    }

    [SingleThreadFact]
    public async Task WhatOnlyTheServerKnows_StillWins()
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            this.BeginReload();
            this.EndReload(Second() with { LastSeq = 4, UnreadCount = 3, IsMuted = true, Title = "tên mới" });

            ConversationListItemViewModel room = Assert.Single(vm.ConversationList.Conversations);
            Assert.Equal((s_second, 3, true, "tên mới"), (room.RoomId, room.UnreadCount, room.IsMuted, room.Title));
        }
    }

    [SingleThreadFact]
    public async Task AListOlderThanWhatIsKnown_TakesNoBadgeBack()
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            this.Push(Message(s_second, 2));

            // The server cannot be asked, so the list stored at an earlier load comes back.
            this.BeginReload();
            this.EndReload(First(), Second());

            Assert.Equal((1, "m2"), (Shown(vm, s_second).UnreadCount, Shown(vm, s_second).PreviewText));
        }
    }

    [SingleThreadFact]
    public async Task ALaterLoadThatOnlyHasTheStoredList_DoesNotLoseTheServersList()
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            this.BeginReload();
            TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> server = _held!;
            // Whatever is asked for after the held request fails and gets the stored list.
            _held = null;
            _session.ContactsChanged += Raise.Event<Action>();

            server.SetResult([First(), Second() with { LastSeq = 6, UnreadCount = 5 }]);

            await UntilAsync(() => Shown(vm, s_second).UnreadCount == 5 && _listRequests == 3).ConfigureAwait(true);
            Assert.Equal(5, Shown(vm, s_second).UnreadCount);
        }
    }

    [SingleThreadTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALoadOnADroppedConnection_DoesNotHoldUpTheOneAfterTheReconnect(bool wasResync)
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            // Never answered.
            _held = new TaskCompletionSource<IReadOnlyList<ConversationRoomItem>>();
            if (wasResync)
            {
                this.Connect(WorkspaceConnectionState.Connected);
            }
            else
            {
                _session.ContactsChanged += Raise.Event<Action>();
            }

            _held = null;
            _rooms = [First(), Second() with { LastSeq = 3, UnreadCount = 2 }];
            this.Connect(WorkspaceConnectionState.Reconnecting);
            this.Connect(WorkspaceConnectionState.Connected);

            await UntilAsync(() => Shown(vm, s_second).UnreadCount == 2).ConfigureAwait(true);
            Assert.Equal(2, Shown(vm, s_second).UnreadCount);
        }
    }

    [SingleThreadFact]
    public async Task ALoadOfAClosedWorkspace_AppliesNothing()
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        this.BeginReload();
        TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> server = _held!;

        await vm.DisposeAsync().ConfigureAwait(true);
        server.SetResult([First(), Second() with { UnreadCount = 9, LastSeq = 9 }]);

        Assert.Equal(0, Shown(vm, s_second).UnreadCount);
    }

    [SingleThreadTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ANewMessageTheListAlreadyHolds_KeepsItsPlaceOnTop(bool mine)
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            this.BeginReload();
            this.Push(Message(s_second, 2) with { IsMine = mine });
            this.EndReload(First(), Second() with
            {
                LastSeq = 2,
                UnreadCount = mine ? 0 : 1,
                LastMessageSeq = 2,
                LastActivityAtUtc = SentAt(s_second, 2),
            });

            Assert.Equal(s_second, vm.ConversationList.Conversations[0].RoomId);
        }
    }

    [SingleThreadFact]
    public async Task AListWithANewerLastMessageThanThePushedOne_KeepsItsOwnAndItsOrder()
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            this.BeginReload();
            this.Push(Message(s_second, 2));
            this.EndReload(First(), Second() with
            {
                LastSeq = 3,
                UnreadCount = 2,
                LastMessageSeq = 3,
                LastMessagePreview = "m3",
                LastActivityAtUtc = SentAt(s_second, 3),
            });

            Assert.Equal("m3", Shown(vm, s_second).PreviewText);
            Assert.Equal(s_second, vm.ConversationList.Conversations[0].RoomId);
        }
    }

    [SingleThreadTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARecallOfTheLastMessageAfterAReaction_ReplacesTheListsPreview(bool duringTheLoad)
    {
        // The head is past the last message, as after a reaction.
        ConversationRoomItem listed = Second() with { LastSeq = 3, LastReadSeq = 3, LastMessagePreview = "m1" };
        _rooms = [First(), listed];
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            ChatMessageItem recalled = Message(s_second, 1) with { IsRecalled = true, Body = string.Empty, ModSeq = 4 };
            if (duringTheLoad)
            {
                this.BeginReload();
                this.Push(recalled);
                this.EndReload(First(), listed);
            }
            else
            {
                this.Push(recalled);
            }

            Assert.Equal(new LocalizationService().Get("MessageRecalledShort"), Shown(vm, s_second).PreviewText);
            Assert.Equal(s_first, vm.ConversationList.Conversations[0].RoomId);
        }
    }

    [SingleThreadTheory]
    [InlineData(-5)]
    [InlineData(5)]
    public async Task AMessageTheServerHasNotNumbered_DoesNotMoveItsRoomByThisClock(int clockOffsetHours)
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            this.Push(Message(s_second, 0) with { IsMine = true, CreatedAtUtc = s_now.AddHours(clockOffsetHours) });
            this.Push(Message(s_first, 0) with { IsMine = true, CreatedAtUtc = s_now.AddHours(-clockOffsetHours) });

            Assert.Equal([s_first, s_second], vm.ConversationList.Conversations.Select(c => c.RoomId));
        }
    }

    [SingleThreadTheory]
    [InlineData(-48)]
    [InlineData(48)]
    public async Task AChatOpenedHere_IsOrderedByTheServersTimes_NotThisClock(int clockOffsetHours)
    {
        Guid opened = Guid.Parse("01930000-0000-7000-8000-00000000e004");
        _ = _session.OpenDirectConversationAsync(s_peer, Arg.Any<CancellationToken>()).Returns(Task.FromResult<ConversationRoomItem?>(
            Room(opened, "trò chuyện", s_now.AddHours(clockOffsetHours)) with { Kind = ConversationKind.Direct, PeerMemberId = s_peer }));
        _messages[opened] = [];
        _ = _session.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new ContactsSnapshot
        {
            Friends = [new FriendContactItem { MemberId = s_peer, DisplayName = "Đồng nghiệp", Email = "a@example.test" }],
        }));
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            await vm.OpenDirectConversationWithMemberAsync(s_peer).ConfigureAwait(true);
            this.Push(Message(s_second, 2));

            Assert.Equal([s_second, opened, s_first], vm.ConversationList.Conversations.Select(c => c.RoomId));
        }
    }

    [SingleThreadTheory]
    [InlineData(AppLocale.Vietnamese, "text")]
    [InlineData(AppLocale.English, "text")]
    [InlineData(AppLocale.Vietnamese, "long")]
    [InlineData(AppLocale.English, "long")]
    [InlineData(AppLocale.Vietnamese, "image")]
    [InlineData(AppLocale.English, "image")]
    [InlineData(AppLocale.Vietnamese, "video")]
    [InlineData(AppLocale.English, "video")]
    [InlineData(AppLocale.Vietnamese, "file")]
    [InlineData(AppLocale.English, "file")]
    [InlineData(AppLocale.Vietnamese, "recalled")]
    [InlineData(AppLocale.English, "recalled")]
    [InlineData(AppLocale.Vietnamese, "erased")]
    [InlineData(AppLocale.English, "erased")]
    [InlineData(AppLocale.Vietnamese, "mine")]
    [InlineData(AppLocale.English, "mine")]
    public async Task APushedMessage_ShowsWhatTheListWouldShow(AppLocale locale, string kind)
    {
        LocalizationService loc = new() { Locale = locale };
        Guid me = Guid.Parse("01930000-0000-7000-8000-000000000002");
        Guid sender = kind == "mine" ? me : s_peer;
        bool isAttachment = kind is "image" or "video" or "file";
        string body = kind switch
        {
            "long" => new string('ậ', 300),
            "recalled" => "bí mật",
            _ => isAttachment ? string.Empty : "xin chào",
        };
        (string fileName, string contentType, LastMessageAttachmentKind attachment) = kind switch
        {
            "image" => ("a.png", "image/png", LastMessageAttachmentKind.Image),
            "video" => ("a.mp4", "video/mp4", LastMessageAttachmentKind.Video),
            "file" => ("a.pdf", "application/pdf", LastMessageAttachmentKind.File),
            _ => (string.Empty, string.Empty, LastMessageAttachmentKind.None),
        };
        long at = SentAt(s_second, 2).ToUnixTimeMilliseconds();
        bool recalled = kind == "recalled";
        ChatMessageSnapshot pushed = new(
            Guid.CreateVersion7(), s_second, 2, 2, sender, Guid.CreateVersion7(), MessageKind.User, Guid.Empty, body, [], false, at, 0, recalled,
            AttachmentObjectId: isAttachment ? Guid.CreateVersion7() : Guid.Empty,
            AttachmentFileName: fileName,
            AttachmentContentType: contentType,
            SenderErased: kind == "erased");
        // As the server sends it: the body cut, nothing of a recalled message.
        ChatRoomSummarySnapshot listed = new(s_second, RoomKind.PublicChannel, "kênh hai", string.Empty, Guid.Empty, 2, 1, RoomMemberRole.Member, 2, 0, 0, 0)
        {
            LastMessageSeq = 2,
            LastMessageSenderId = sender,
            IsLastMessageSenderErased = kind == "erased",
            LastMessagePreview = recalled ? string.Empty : RoomPreviewRules.Cut(body),
            LastMessageAttachment = attachment,
            IsLastMessageRecalled = recalled,
            LastActivityAtUnixMs = at,
        };
        WorkspaceViewModel vm = await this.StartAsync(loc).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            this.Push(WorkspaceModelMapper.MapMessage(pushed, me, "Tôi", loc));
            string afterPush = Shown(vm, s_second).PreviewText;

            this.BeginReload();
            this.EndReload(First(), WorkspaceModelMapper.MapRoomSummary(listed, me, loc, s_now));

            Assert.NotEmpty(afterPush);
            Assert.Equal(Shown(vm, s_second).PreviewText, afterPush);
        }
    }

    [SingleThreadTheory]
    [InlineData("listed")]
    [InlineData("pushed")]
    [InlineData("sent here")]
    public async Task ADisappearingMessage_LeavesTheListWhenItsTimePasses(string from)
    {
        ConversationRoomItem second = Second() with { DisappearingSeconds = 60 };
        _rooms = [First(), second with { LastMessagePreview = "sắp mất", LastMessageExpiresAtUtc = from == "listed" ? s_now.AddMinutes(1) : null }];
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            if (from == "pushed")
            {
                this.Push(Message(s_second, 2) with { Body = "sắp mất", CreatedAtUtc = s_now, ExpiresAtUtc = s_now.AddMinutes(1) });
            }
            else if (from == "sent here")
            {
                this.Push(Message(s_second, 2) with { Body = "sắp mất", CreatedAtUtc = s_now, IsMine = true, DeliveryState = MessageDeliveryState.Sent });
            }

            Assert.Equal("sắp mất", Shown(vm, s_second).PreviewText.Split(": ")[^1]);

            _time.Advance(TimeSpan.FromMinutes(1));

            await UntilAsync(() => !Shown(vm, s_second).PreviewText.Contains("sắp mất", StringComparison.Ordinal)).ConfigureAwait(true);
            Assert.DoesNotContain("sắp mất", Shown(vm, s_second).PreviewText, StringComparison.Ordinal);
        }
    }

    [SingleThreadFact]
    public async Task AReactionDuringTheLoad_MovesNoRoom()
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            this.BeginReload();
            this.Push(Message(s_second, 1) with { ModSeq = 4 });
            this.EndReload(First(), Second());

            Assert.Equal(s_first, vm.ConversationList.Conversations[0].RoomId);
        }
    }

    [SingleThreadFact]
    public async Task RemovingAnOlderRowDuringTheLoad_LeavesTheNewerPreviewOfTheList()
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            this.BeginReload();
            vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().First().DeleteForMeCommand.Execute(null);
            this.EndReload(First() with { LastSeq = 6, LastMessagePreview = "m6" }, Second());

            await UntilAsync(() => Shown(vm, s_first).PreviewText == "m6").ConfigureAwait(true);
            Assert.Equal("m6", Shown(vm, s_first).PreviewText);
        }
    }

    [SingleThreadFact]
    public async Task AStoredList_BringsBackNoBadgeOfARoomReadHere()
    {
        ConversationRoomItem unread = Second() with { LastSeq = 3, LastReadSeq = 1, UnreadCount = 2 };
        _rooms = [First(), unread];
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            _session.RoomReadStateUpdated += Raise.Event<Action<Guid, long, int>>(s_second, 3L, 0);

            this.BeginReload();
            this.EndReload(First(), unread);

            Assert.Equal(0, Shown(vm, s_second).UnreadCount);
        }
    }

    private static async Task UntilAsync(Func<bool> done)
    {
        for (int i = 0; i < 200 && !done(); i++)
        {
            await Task.Delay(10).ConfigureAwait(true);
        }
    }

    private void Connect(WorkspaceConnectionState state)
    {
        ISessionConnectionWorkspaceSession connection = (ISessionConnectionWorkspaceSession)_session;
        _ = connection.ConnectionState.Returns(state);
        connection.ConnectionStateChanged += Raise.Event<Action<WorkspaceConnectionState>>(state);
    }

    private static ConversationListItemViewModel Shown(WorkspaceViewModel vm, Guid roomId)
        => Assert.Single(vm.ConversationList.Conversations, c => c.RoomId == roomId);

    private void Push(ChatMessageItem message) => _session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(message);

    private void BeginReload()
    {
        _held = new TaskCompletionSource<IReadOnlyList<ConversationRoomItem>>();
        ((ISessionConnectionWorkspaceSession)_session).ConnectionStateChanged += Raise.Event<Action<WorkspaceConnectionState>>(WorkspaceConnectionState.Connected);
    }

    // Each listed room keeps the server's time of its own last message.
    private void EndReload(params ConversationRoomItem[] rooms)
    {
        TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> held = _held!;
        _held = null;
        held.SetResult(rooms);
    }

    private WorkspaceViewModel Create(LocalizationService? loc = null)
        => new(_session, new SingleThreadUIDispatcher(), loc ?? new LocalizationService(), new InMemoryFilePickerService(), _time);

    private async Task<WorkspaceViewModel> StartAsync(LocalizationService? loc = null)
    {
        WorkspaceViewModel vm = this.Create(loc);
        await vm.InitializeAsync().ConfigureAwait(true);
        Assert.Equal(s_first, vm.Room.ActiveRoomId);
        return vm;
    }

    private static ConversationRoomItem First() => Room(s_first, "kênh một", SentAt(s_first, 2)) with { LastSeq = 2, LastReadSeq = 2, LastMessageSeq = 2 };

    private static ConversationRoomItem Second() => Room(s_second, "kênh hai", SentAt(s_second, 1)) with { LastReadSeq = 1, LastMessageSeq = 1 };

    // One minute apart per message; the second room's come half a minute before the first room's of the same number.
    private static DateTimeOffset SentAt(Guid roomId, long seq)
        => s_now.AddMinutes(-10 + seq).AddSeconds(roomId == s_second ? 30 : 0);

    private static ConversationRoomItem Room(Guid id, string title, DateTimeOffset activity)
        => new()
        {
            RoomId = id,
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.PublicChannel,
            Title = title,
            LastSeq = 1,
            LastActivityAtUtc = activity,
        };

    private static ChatMessageItem Message(Guid roomId, long seq)
        => new()
        {
            MessageId = new Guid((int)seq, 0, 0, roomId.ToByteArray()[8..]),
            RoomId = roomId,
            RoomSeq = seq,
            ModSeq = seq,
            SenderId = s_peer,
            SenderName = "Đồng nghiệp",
            Body = $"m{seq}",
            CreatedAtUtc = SentAt(roomId, seq),
        };

    private IWorkspaceSession CreateSession()
    {
        IWorkspaceSession session = Substitute.For<IWorkspaceSession, ISessionConnectionWorkspaceSession>();
        _ = ((ISessionConnectionWorkspaceSession)session).ConnectionState.Returns(WorkspaceConnectionState.Connected);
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
            MemberId = Guid.Parse("01930000-0000-7000-8000-000000000002"),
            DisplayName = "Tôi",
        });
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([]));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(call =>
        {
            _listRequests++;
            return _held?.Task.WaitAsync(call.Arg<CancellationToken>()) ?? Task.FromResult<IReadOnlyList<ConversationRoomItem>>(_rooms);
        });
        _ = session.LoadDraftsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyDictionary<Guid, RoomDraftState>>(new Dictionary<Guid, RoomDraftState>()));
        _ = session.LoadSavedAttachmentPathsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyDictionary<Guid, string>>(new Dictionary<Guid, string>()));
        _ = session.LoadCachedLabelsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        _ = session.LoadCachedMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([]));
        _ = session.LoadCachedMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>([]));
        _ = session.LoadMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyList<ChatMessageItem>>([.. _messages[call.Arg<Guid>()]]));
        _ = session.LoadMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>([]));
        _ = session.LoadQuickRepliesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new LoadQuickRepliesResult(OpStatus.Ok, [])));
        _ = session.LoadLabelsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        _ = session.LoadOmnichannelLabelsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        _ = session.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(ContactsSnapshot.Empty));
        return session;
    }
}

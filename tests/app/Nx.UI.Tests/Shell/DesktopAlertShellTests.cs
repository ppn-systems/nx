// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.SignIn.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.Scenes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Shell;

[Collection("Headless")]
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class DesktopAlertShellTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero));
    private readonly DesktopAccount _first = new("scope-first", Guid.Parse("01930000-0000-7000-8000-000000000001"));
    private readonly DesktopAccount _second = new("scope-second", Guid.Parse("01930000-0000-7000-8000-000000000002"));
    private readonly FakeDesktopNotifier _notifier = new();
    private readonly INotificationSoundPlayer _sound = Substitute.For<INotificationSoundPlayer>();

    [Theory]
    [InlineData(ConversationKind.Direct, "Phòng Kín")]
    [InlineData(ConversationKind.PrivateChannel, "Người Gửi Kín · Phòng Kín")]
    [InlineData(ConversationKind.ExternalCustomer, "Người Gửi Kín · Phòng Kín")]
    public async Task NotInFront_OneNotificationWithTheSenderAndTheText_AndNoToastOrSound(ConversationKind kind, string title)
    {
        ConversationRoomItem room = _first.AddRoom("Phòng Kín", kind == ConversationKind.ExternalCustomer, kind: kind);
        AppShellViewModel shell = this.CreateShell(_notifier);
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_first.Session).ConfigureAwait(true);
            shell.SetAppInFront(false);

            _first.Receive(room, _time.GetUtcNow());

            FakeDesktopNotification notification = Assert.Single(_notifier.Created);
            Assert.Equal((title, "nội dung kín"), Assert.Single(notification.Shown));
            Assert.False(shell.Toast.IsVisible);
            _sound.DidNotReceive().PlayNotificationSound();
        }
    }

    [Theory]
    [InlineData(false, false, 0, false, "Bạn có tin nhắn mới")]
    [InlineData(false, false, 0, true, "Khách hàng vừa gửi tin nhắn mới")]
    [InlineData(true, true, 0, false, "Bạn có tin nhắn mới")]
    [InlineData(true, false, 60, false, "Bạn có tin nhắn mới")]
    public async Task TurnedOff_Locked_OrDisappearing_NamesTheSenderWithoutTheText(bool showsText, bool locked, int disappearingSeconds, bool customer, string text)
    {
        ConversationRoomItem room = _first.AddRoom("Người Gửi Kín", customer, disappearingSeconds: disappearingSeconds);
        AppShellViewModel shell = this.CreateShell(_notifier);
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_first.Session).ConfigureAwait(true);
            shell.Settings.ShowMessageInNotification = showsText;
            shell.IsWorkspaceLocked = locked;
            shell.SetAppInFront(false);

            _first.Receive(room, _time.GetUtcNow());

            Assert.Equal(("Người Gửi Kín", text), Assert.Single(Assert.Single(_notifier.Created).Shown));
        }
    }

    // A received friend request is never called a new message, and its greeting stays in the app when text is hidden.
    [Theory]
    [InlineData(true, "Chào shop", "Chào shop")]
    [InlineData(true, "[friend.request]", "Đã gửi lời mời kết bạn")]
    [InlineData(false, "Chào shop", "Mở Nx để xem")]
    public async Task AFriendRequest_NotifiesOnce_WithItsGreetingOnlyWhereTextMayBeShown(bool showsText, string body, string text)
    {
        ConversationRoomItem room = _first.AddRoom("Bích Ngọc", customer: true) with { ExternalChannel = Nx.Contracts.Omnichannel.ChannelKind.ZaloPersonal };
        _first.Rooms[^1] = room;
        AppShellViewModel shell = this.CreateShell(_notifier);
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_first.Session).ConfigureAwait(true);
            shell.Settings.ShowMessageInNotification = showsText;
            shell.SetAppInFront(false);

            _first.Receive(room, _time.GetUtcNow(), body: body, invite: new ChannelFriendInviteItem(ChannelFriendInviteState.Waiting, ChannelFriendInviteNote.None, _time.GetUtcNow()));

            (string _, string shown) = Assert.Single(Assert.Single(_notifier.Created).Shown);
            Assert.Equal(text, shown);
        }
    }

    [Fact]
    public async Task ARecalledMessage_TakesItsNotificationAway_AndOnlyItsOwn()
    {
        ConversationRoomItem room = _first.AddRoom("một");
        AppShellViewModel shell = this.CreateShell(_notifier);
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_first.Session).ConfigureAwait(true);
            shell.SetAppInFront(false);
            Guid older = Guid.CreateVersion7();
            Guid shown = Guid.CreateVersion7();
            _first.Receive(room, _time.GetUtcNow(), seq: 6, messageId: older);
            _first.Receive(room, _time.GetUtcNow(), seq: 7, messageId: shown);
            FakeDesktopNotification notification = Assert.Single(_notifier.Created);

            _first.Recall(room, older, _time.GetUtcNow());
            Assert.Equal(0, notification.Closed);

            _first.Recall(room, shown, _time.GetUtcNow());
            Assert.Equal(1, notification.Closed);
        }
    }

    [Fact]
    public async Task Locking_TakesWhatWasShownAway()
    {
        ConversationRoomItem room = _first.AddRoom("một");
        AppShellViewModel shell = this.CreateShell(_notifier);
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_first.Session).ConfigureAwait(true);
            shell.SetAppInFront(false);
            _first.Receive(room, _time.GetUtcNow());

            shell.IsWorkspaceLocked = true;

            Assert.Equal(1, Assert.Single(_notifier.Created).Closed);
        }
    }

    [Theory]
    [InlineData(true, "Nội dung tin nhắn hiện ở đây")]
    [InlineData(false, "Bạn có tin nhắn mới")]
    public async Task TheSampleOfSettings_IsTheOperatingSystemsNotification(bool showsText, string text)
    {
        AppShellViewModel shell = this.CreateShell(_notifier);
        await using (shell.ConfigureAwait(true))
        {
            shell.Settings.ShowMessageInNotification = showsText;

            shell.Settings.TestNotificationCommand.Execute(null);

            Assert.Equal(("Thông báo kiểm tra", text), Assert.Single(Assert.Single(_notifier.Created).Shown));
            Assert.False(shell.Toast.IsVisible);
        }
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public async Task InFront_OrWithoutNotifications_TheToast(bool inFront, bool hasNotifier)
    {
        ConversationRoomItem room = _first.AddRoom("Phòng Kín");
        AppShellViewModel shell = this.CreateShell(hasNotifier ? _notifier : null);
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_first.Session).ConfigureAwait(true);
            shell.SetAppInFront(inFront);

            // Behind Settings, where an app in front has not read the room.
            shell.Settings.IsOpen = true;
            _first.Receive(room, _time.GetUtcNow());

            Assert.True(shell.Toast.IsVisible);
            _sound.Received(1).PlayNotificationSound();
            Assert.Empty(_notifier.Created);
        }
    }

    [Theory]
    [InlineData(true, true, false, 0)]
    [InlineData(false, false, false, 0)]
    [InlineData(false, true, true, 1)]
    public async Task MutedOrTurnedOff_None_AndLocked_One(bool muted, bool enabled, bool locked, int expected)
    {
        ConversationRoomItem room = _first.AddRoom("Phòng Kín", muted: muted);
        AppShellViewModel shell = this.CreateShell(_notifier);
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_first.Session).ConfigureAwait(true);
            shell.Settings.EnableNotifications = enabled;
            shell.IsWorkspaceLocked = locked;
            shell.SetAppInFront(false);

            _first.Receive(room, _time.GetUtcNow());

            Assert.Equal(expected, _notifier.Created.Count);
            Assert.False(shell.Toast.IsVisible);
        }
    }

    [Fact]
    public async Task OneConversation_ShowsEveryText_InPlaceOnItsOwnNotification()
    {
        ConversationRoomItem room = _first.AddRoom("một");
        AppShellViewModel shell = this.CreateShell(_notifier);
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_first.Session).ConfigureAwait(true);
            shell.SetAppInFront(false);

            _first.Receive(room, _time.GetUtcNow(), seq: 6, body: "thứ nhất");
            _first.Receive(room, _time.GetUtcNow(), seq: 7, body: "thứ hai");

            Assert.Equal([("một", "thứ nhất"), ("một", "thứ hai")], Assert.Single(_notifier.Created).Shown);
        }
    }

    [Fact]
    public async Task WithoutTheText_OneConversation_IsShownOnceAMinute_OnItsOwnNotification()
    {
        ConversationRoomItem room = _first.AddRoom("một");
        ConversationRoomItem other = _first.AddRoom("hai");
        AppShellViewModel shell = this.CreateShell(_notifier);
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_first.Session).ConfigureAwait(true);
            shell.Settings.ShowMessageInNotification = false;
            shell.SetAppInFront(false);

            _first.Receive(room, _time.GetUtcNow(), seq: 6);
            _time.Advance(TimeSpan.FromSeconds(59));
            _first.Receive(room, _time.GetUtcNow(), seq: 7);
            _first.Receive(other, _time.GetUtcNow());

            Assert.Equal(2, _notifier.Created.Count);
            _ = Assert.Single(_notifier.Created[0].Shown);
            _ = Assert.Single(_notifier.Created[1].Shown);

            _time.Advance(TimeSpan.FromSeconds(1));
            _first.Receive(room, _time.GetUtcNow(), seq: 8);

            Assert.Equal(2, _notifier.Created.Count);
            Assert.Equal(2, _notifier.Created[0].Shown.Count);
        }
    }

    [Fact]
    public async Task ComingToTheFront_ClosesWhatWasShown_AndStartsTheLimitAgain()
    {
        ConversationRoomItem room = _first.AddRoom("một");
        AppShellViewModel shell = this.CreateShell(_notifier);
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_first.Session).ConfigureAwait(true);
            shell.SetAppInFront(false);
            _first.Receive(room, _time.GetUtcNow(), seq: 6);

            shell.SetAppInFront(true);
            shell.SetAppInFront(true);
            FakeDesktopNotification notification = Assert.Single(_notifier.Created);
            Assert.Equal(1, notification.Closed);

            shell.SetAppInFront(false);
            _first.Receive(room, _time.GetUtcNow(), seq: 7);

            Assert.Equal(2, notification.Shown.Count);
        }
    }

    [Fact]
    public async Task AnAccountThatIsNotTheActiveOne_GetsTheTextOfItsOwnRoom()
    {
        ConversationRoomItem customer = _second.AddRoom("khách", customer: true);
        _ = _first.AddRoom("nội bộ");
        AppShellViewModel shell = this.CreateShell(_notifier);
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_second.Session).ConfigureAwait(true);
            await shell.AttachSessionAsync(_first.Session).ConfigureAwait(true);
            shell.SetAppInFront(false);

            _second.Receive(customer, _time.GetUtcNow());

            Assert.Equal(("Người Gửi Kín · khách", "nội dung kín"), Assert.Single(Assert.Single(_notifier.Created).Shown));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AClick_ComesToTheFront_AndOpensThatRoomOfThatAccount(bool locked)
    {
        ConversationRoomItem wanted = _second.AddRoom("cần mở");
        _ = _first.AddRoom("đang mở");
        AppShellViewModel shell = this.CreateShell(_notifier);
        int broughtToFront = 0;
        shell.BringToFrontRequested = () => broughtToFront++;
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_second.Session).ConfigureAwait(true);
            WorkspaceViewModel target = shell.ActiveWorkspace!;
            await shell.AttachSessionAsync(_first.Session).ConfigureAwait(true);
            shell.SetAppInFront(false);
            _second.Receive(wanted, _time.GetUtcNow());
            shell.IsWorkspaceLocked = locked;

            // The click may bring the app forward before its activation arrives.
            shell.SetAppInFront(true);
            shell.Settings.OpenAt(SettingsSection.General);
            _notifier.Click(_notifier.Created[0]);

            Assert.Equal(1, broughtToFront);
            if (locked)
            {
                Assert.NotSame(target, shell.ActiveWorkspace);
                shell.UnlockWorkspace();
            }

            Assert.Same(target, shell.ActiveWorkspace);
            Assert.False(shell.Settings.IsOpen);
            Assert.Equal(wanted.RoomId, target.Room.ActiveRoomId);
        }
    }

    [Theory]
    [InlineData(false, true, 1)]
    [InlineData(true, true, 1)]
    [InlineData(false, false, 0)]
    public async Task ADueReminder_NotInFront_IsOneNotification_AlsoWhileLocked_AndOffWithTheSwitch(bool locked, bool enabled, int expected)
    {
        ConversationRoomItem room = _first.AddRoom("Phòng Kín");
        AppShellViewModel shell = this.CreateShell(_notifier);
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_first.Session).ConfigureAwait(true);
            shell.Settings.EnableNotifications = enabled;
            shell.IsWorkspaceLocked = locked;
            shell.SetAppInFront(false);

            _first.Receive(room, _time.GetUtcNow(), isDueReminder: true);

            Assert.Equal(expected, _notifier.Created.Count);
            Assert.All(_notifier.Created, notification => Assert.Equal(("Phòng Kín", "Đã đến giờ một lời nhắc"), Assert.Single(notification.Shown)));
            Assert.False(shell.Toast.IsVisible);
            _sound.DidNotReceive().PlayNotificationSound();
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADueReminder_InFrontOrWithoutNotifications_IsTheToast(bool inFront)
    {
        ConversationRoomItem room = _first.AddRoom("Phòng Kín");
        AppShellViewModel shell = this.CreateShell(inFront ? _notifier : null);
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_first.Session).ConfigureAwait(true);
            shell.SetAppInFront(inFront);
            shell.Settings.IsOpen = true;

            _first.Receive(room, _time.GetUtcNow(), isDueReminder: true);

            Assert.Equal(shell.L.ToastReminderDueTitle, shell.Toast.Title);
            Assert.True(shell.Toast.IsVisible);
            Assert.Empty(_notifier.Created);
        }
    }

    [Fact]
    public async Task ADueReminder_NeitherUsesUpNorWaitsForTheMinuteOfItsRoom_AndItsClickOpensTheRoom()
    {
        ConversationRoomItem room = _first.AddRoom("một");
        ConversationRoomItem later = _first.AddRoom("hai");
        AppShellViewModel shell = this.CreateShell(_notifier);
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_first.Session).ConfigureAwait(true);
            shell.SetAppInFront(false);

            // A message, then reminders inside its minute.
            _first.Receive(room, _time.GetUtcNow(), seq: 6);
            _first.Receive(room, _time.GetUtcNow(), seq: 7, isDueReminder: true);
            _first.Receive(room, _time.GetUtcNow(), seq: 8, isDueReminder: true);

            // A reminder, then a message.
            _first.Receive(later, _time.GetUtcNow(), seq: 6, isDueReminder: true);
            _first.Receive(later, _time.GetUtcNow(), seq: 7);

            Assert.Equal([1, 2, 1, 1], _notifier.Created.Select(static notification => notification.Shown.Count));

            _notifier.Click(_notifier.Created[1]);

            Assert.Equal(room.RoomId, shell.ActiveWorkspace!.Room.ActiveRoomId);

            shell.SetAppInFront(true);

            Assert.All(_notifier.Created, static notification => Assert.Equal(1, notification.Closed));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheUnreadSignal_FollowsTheRailBadges_UntilReadOrSignedOut(bool signOut)
    {
        ConversationRoomItem room = _first.AddRoom("một");
        AppShellViewModel shell = this.CreateShell(_notifier);
        int raised = 0;
        shell.PropertyChanged += (_, e) => raised += e.PropertyName == nameof(shell.HasUnread) ? 1 : 0;
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_first.Session).ConfigureAwait(true);
            shell.SetAppInFront(false);
            Assert.False(shell.HasUnread);

            _first.Receive(room, _time.GetUtcNow());

            Assert.True(shell.HasUnread);
            Assert.Equal(shell.Servers.Single().BadgeCount > 0, shell.HasUnread);

            if (signOut)
            {
                await shell.SignOutActiveScopeCommand.ExecuteAsync(null).ConfigureAwait(true);
            }
            else
            {
                // Read on another device.
                _first.Session.RoomPreferences.RoomReadStateUpdated += Raise.Event<Action<Guid, long, int>>(room.RoomId, 6L, 0);
            }

            Assert.False(shell.HasUnread);
            Assert.Equal(2, raised);
        }
    }

    [Fact]
    public async Task ClosingAnAccountsData_ClosesItsNotifications_AndTheToast()
    {
        DesktopAccount account = new("scope-closing", Guid.Parse("01930000-0000-7000-8000-000000000003"), holdsLocalData: true);
        ConversationRoomItem room = account.AddRoom("Phòng Kín");
        IServerConnectionGateway gateway = Substitute.For<IServerConnectionGateway, ISessionRestoreGateway>();
        _ = ((ISessionRestoreGateway)gateway).RestoreAccountAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new AccountRestore(AccountRestoreStatus.Fault)));
        _ = ((ISessionRestoreGateway)gateway).PauseBeforeRetry(Arg.Any<int>()).Returns(TimeSpan.FromMinutes(1));
        AppShellViewModel shell = this.CreateShell(_notifier, gateway);
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(account.Session).ConfigureAwait(true);
            for (int i = 0; i < 300 && shell.ActiveWorkspace is null; i++)
            {
                _time.Advance(TimeSpan.FromSeconds(1));
                await Task.Delay(10).ConfigureAwait(true);
            }

            Assert.NotNull(shell.ActiveWorkspace);
            shell.SetAppInFront(false);
            account.Receive(room, _time.GetUtcNow());
            FakeDesktopNotification notification = Assert.Single(_notifier.Created);
            shell.Toast.Show("scope-closing", room.RoomId, "Phòng Kín", "xin chào", playSound: false);

            account.IsAuthenticated = false;
            _time.Advance(AppShellViewModel.OfflineCloseAfter + TimeSpan.FromSeconds(1));
            for (int i = 0; i < 3000 && shell.ActiveWorkspace is not null; i++)
            {
                await Task.Delay(10).ConfigureAwait(true);
            }


            Assert.Null(shell.ActiveWorkspace);
            Assert.Equal(1, notification.Closed);
            Assert.False(shell.Toast.IsVisible);
        }
    }

    private AppShellViewModel CreateShell(IDesktopNotifier? notifier, IServerConnectionGateway? gateway = null)
        => new(
            new FakeSynchronousUIDispatcher(),
            gateway ?? Substitute.For<IServerConnectionGateway>(),
            new LocalizationService(),
            new FakeUserPreferencesStore(),
            new FakeStorageUsageService(_time),
            new FakeStartupRegistrationService(),
            _sound,
            new FakeScreenCaptureService(),
            new FakeClipboardService(),
            new FakeFilePickerService(),
            _time,
            desktopNotifier: notifier);
}

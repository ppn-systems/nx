// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Shell.Notifications;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Shell;

[Collection("Headless")]
public sealed class ShellToastRouterTests
{
    private const string Scope = "0123456789abcdef";

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    public async Task IncomingMessage_IsAnnounced_UnlessTurnedOffOrLocked(bool enabled, bool locked, bool shown)
    {
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            shell.Settings.EnableNotifications = enabled;
            NotificationToastViewModel toast = CreateToast();
            ShellToastRouter router = new(toast, shell.L, shell.Settings, () => null, () => locked);

            router.NotifyIncomingMessage(Scope, Arrived(Guid.CreateVersion7()));

            Assert.Equal(shown, toast.IsVisible);
        }
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task DueReminder_HasItsOwnFixedText_AndStaysQuietWhileLocked(bool locked, bool shown)
    {
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            NotificationToastViewModel toast = CreateToast();
            ShellToastRouter router = new(toast, shell.L, shell.Settings, () => null, () => locked);

            router.NotifyDueReminder(Scope, Guid.CreateVersion7(), "Phòng A");

            Assert.Equal(shown, toast.IsVisible);
            if (shown)
            {
                Assert.Equal(shell.L.ToastReminderDueTitle, toast.Title);
                Assert.Equal(shell.L.Format("ToastNewMessageSubtitleFormat", "Phòng A"), toast.Subtitle);
            }
        }
    }

    [Fact]
    public async Task IncomingMessage_OfTheRoomBeingRead_IsNotAnnounced_UntilSettingsCoverIt()
    {
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            NotificationToastViewModel toast = CreateToast();
            ShellToastRouter router = new(toast, shell.L, shell.Settings, () => shell.ActiveWorkspace, () => false);
            Assert.NotNull(shell.ActiveWorkspace);
            string scope = shell.ActiveWorkspace.Account.ScopeKey;
            Guid room = shell.ActiveWorkspace.Room.ActiveRoomId;
            shell.ActiveWorkspace.MessageTimeline.IsAtBottom = true;

            router.NotifyIncomingMessage(scope, Arrived(room));
            Assert.False(toast.IsVisible);

            shell.Settings.IsOpen = true;
            router.NotifyIncomingMessage(scope, Arrived(room));
            Assert.True(toast.IsVisible);
            Assert.Equal(shell.L.Format("ToastNewMessageTitleFormat", "Lan"), toast.Title);
        }
    }

    [Fact]
    public async Task IncomingMessage_OfTheOpenRoom_IsAnnounced_WhileTheChooseServerScreenCoversIt()
    {
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            NotificationToastViewModel toast = CreateToast();
            ShellToastRouter router = new(toast, shell.L, shell.Settings, () => shell.ActiveWorkspace, () => false);
            Assert.NotNull(shell.ActiveWorkspace);
            shell.ActiveWorkspace.MessageTimeline.IsAtBottom = true;
            shell.IsShowingChooseServer = true;

            router.NotifyIncomingMessage(shell.ActiveWorkspace.Account.ScopeKey, Arrived(shell.ActiveWorkspace.Room.ActiveRoomId));

            Assert.True(toast.IsVisible);
        }
    }

    [Theory]
    [InlineData(false, WorkspaceSection.InternalChat, true)]
    [InlineData(true, WorkspaceSection.Contacts, true)]
    [InlineData(true, WorkspaceSection.InternalChat, false)]
    public async Task IncomingMessage_OfTheOpenRoom_IsAnnounced_WhileItIsNotSeen(bool inFront, WorkspaceSection section, bool shown)
    {
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            NotificationToastViewModel toast = CreateToast();
            ShellToastRouter router = new(toast, shell.L, shell.Settings, () => shell.ActiveWorkspace, () => false);
            Assert.NotNull(shell.ActiveWorkspace);
            shell.ActiveWorkspace.MessageTimeline.IsAtBottom = true;
            shell.ActiveWorkspace.Navigation.ActiveSection = section;
            shell.SetAppInFront(inFront);

            router.NotifyIncomingMessage(shell.ActiveWorkspace.Account.ScopeKey, Arrived(shell.ActiveWorkspace.Room.ActiveRoomId));

            Assert.Equal(shown, toast.IsVisible);
        }
    }

    [Fact]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The shell owns the attached session.")]
    public async Task AWorkspaceAttachedWhileTheAppIsNotInFront_StartsThatWay_AndFollows()
    {
        AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), _time, startInWorkspace: false);
        await using (shell.ConfigureAwait(true))
        {
            shell.SetAppInFront(false);

            await shell.AttachSessionAsync(new FakeWorkspaceSession(_time)).ConfigureAwait(true);

            Assert.NotNull(shell.ActiveWorkspace);
            Assert.False(shell.ActiveWorkspace.Navigation.IsInView);

            shell.SetAppInFront(true);

            Assert.True(shell.ActiveWorkspace.Navigation.IsInView);
        }
    }

    private static NotificationToastViewModel CreateToast()
        => new(new FakeNotificationSoundPlayer(), static _ => false, static _ => Task.CompletedTask, static () => { });

    private static ArrivedMessage Arrived(Guid roomId) => new(roomId, Guid.CreateVersion7(), 6, "Phòng A", "Lan", IsDirect: false, "xin chào");

    private AppShellViewModel CreateShell()
        => FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), _time, localization: new LocalizationService());
}

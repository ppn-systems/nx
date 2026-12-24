// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Shell;
using Xunit;

namespace Nx.UI.Tests.Shell;

[Collection("Headless")]
public sealed class ShellToastRouterTests
{
    private const string Scope = "0123456789abcdef";

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));

    [Theory]
    [InlineData(true, false, false, true)]
    [InlineData(false, false, false, false)]
    [InlineData(true, true, false, false)]
    public async Task IncomingMessage_IsAnnounced_UnlessTurnedOffOrLocked(bool enabled, bool locked, bool choosing, bool shown)
    {
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            shell.Settings.EnableNotifications = enabled;
            NotificationToastViewModel toast = CreateToast();
            ShellToastRouter router = new(toast, shell.L, shell.Settings, () => null, () => locked, () => choosing);

            router.NotifyIncomingMessage(Scope, Guid.CreateVersion7(), "Phòng A", "Lan");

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
            ShellToastRouter router = new(toast, shell.L, shell.Settings, () => null, () => locked, () => false);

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
            ShellToastRouter router = new(toast, shell.L, shell.Settings, () => shell.ActiveWorkspace, () => false, () => false);
            Assert.NotNull(shell.ActiveWorkspace);
            string scope = shell.ActiveWorkspace.Account.ScopeKey;
            Guid room = shell.ActiveWorkspace.Room.ActiveRoomId;
            shell.ActiveWorkspace.MessageTimeline.IsAtBottom = true;

            router.NotifyIncomingMessage(scope, room, "Phòng A", "Lan");
            Assert.False(toast.IsVisible);

            shell.Settings.IsOpen = true;
            router.NotifyIncomingMessage(scope, room, "Phòng A", "Lan");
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
            ShellToastRouter router = new(toast, shell.L, shell.Settings, () => shell.ActiveWorkspace, () => false, () => true);
            Assert.NotNull(shell.ActiveWorkspace);
            shell.ActiveWorkspace.MessageTimeline.IsAtBottom = true;

            router.NotifyIncomingMessage(shell.ActiveWorkspace.Account.ScopeKey, shell.ActiveWorkspace.Room.ActiveRoomId, "Phòng A", "Lan");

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
            ShellToastRouter router = new(toast, shell.L, shell.Settings, () => shell.ActiveWorkspace, () => false, () => false);
            Assert.NotNull(shell.ActiveWorkspace);
            shell.ActiveWorkspace.MessageTimeline.IsAtBottom = true;
            shell.ActiveWorkspace.Navigation.ActiveSection = section;
            shell.SetAppInFront(inFront);

            router.NotifyIncomingMessage(shell.ActiveWorkspace.Account.ScopeKey, shell.ActiveWorkspace.Room.ActiveRoomId, "Phòng A", "Lan");

            Assert.Equal(shown, toast.IsVisible);
        }
    }

    [Fact]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The shell owns the attached session.")]
    public async Task AWorkspaceAttachedWhileTheAppIsNotInFront_StartsThatWay_AndFollows()
    {
        AppShellViewModel shell = ShowcaseShellFactory.Create(new SynchronousUIDispatcher(), _time, startInWorkspace: false);
        await using (shell.ConfigureAwait(true))
        {
            shell.SetAppInFront(false);

            await shell.AttachSessionAsync(new ShowcaseWorkspaceSession(_time)).ConfigureAwait(true);

            Assert.NotNull(shell.ActiveWorkspace);
            Assert.False(shell.ActiveWorkspace.Navigation.IsAppInFront);

            shell.SetAppInFront(true);

            Assert.True(shell.ActiveWorkspace.Navigation.IsAppInFront);
        }
    }

    private static NotificationToastViewModel CreateToast()
        => new(new InMemoryNotificationService(), static _ => false, static _ => Task.CompletedTask, static () => { });

    private AppShellViewModel CreateShell()
        => ShowcaseShellFactory.Create(new SynchronousUIDispatcher(), _time, localization: new LocalizationService());
}

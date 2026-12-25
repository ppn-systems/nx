// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Shell;

[Collection("Headless")]
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class PushTargetShellTests
{
    private static readonly TimeSpan s_signalWait = TimeSpan.FromSeconds(10);

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero));
    private readonly Account _first = new("scope-first", Guid.Parse("01930000-0000-7000-8000-000000000001"));
    private readonly Account _second = new("scope-second", Guid.Parse("01930000-0000-7000-8000-000000000002"));
    private readonly IServerConnectionGateway _gateway = Substitute.For<IServerConnectionGateway, ISessionRestoreGateway>();

    private ISessionRestoreGateway Restore => (ISessionRestoreGateway)_gateway;

    [Fact]
    public async Task RoomOfAnotherOrganization_ActivatesItAndShowsTheRoom_MarkingNoOtherRoomRead()
    {
        ConversationRoomItem other = _second.AddRoom("kênh-khác", unread: 3);
        ConversationRoomItem wanted = _second.AddRoom("kênh-cần");
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_second.Session).ConfigureAwait(true);
            WorkspaceViewModel target = shell.ActiveWorkspace!;
            await shell.AttachSessionAsync(_first.Session).ConfigureAwait(true);
            await shell.ActiveWorkspace!.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Contacts).ConfigureAwait(true);
            shell.Settings.OpenAt(SettingsSection.General);

            await shell.OpenPushTargetAsync(new RoomPushTarget(_second.OrganizationId, wanted.RoomId)).ConfigureAwait(true);

            Assert.Same(target, shell.ActiveWorkspace);
            Assert.False(shell.Settings.IsOpen);
            Assert.False(shell.IsShowingChooseServer);
            Assert.Equal(WorkspaceSection.InternalChat, target.Navigation.ActiveSection);
            Assert.True(target.Navigation.IsMobileConversationOpen);
            Assert.Equal(wanted.RoomId, target.Room.ActiveRoomId);
            _ = await _second.Session.DidNotReceive().MarkReadAsync(other.RoomId, Arg.Any<long>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task CustomerConversation_IsOpenedInTheCustomerSection()
    {
        ConversationRoomItem customer = Account.Room("khách") with { Section = WorkspaceSection.Omnichannel, Kind = ConversationKind.ExternalCustomer };
        _ = _first.AddRoom("nội-bộ");
        _first.Rooms.Add(customer);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_first.Session).ConfigureAwait(true);
            WorkspaceViewModel workspace = shell.ActiveWorkspace!;
            PushTarget target = PushTarget.Parse(key => key switch
            {
                "v" => "1",
                "kind" => "conversation",
                "organization" => _first.OrganizationId.ToString("D"),
                "conversation" => customer.RoomId.ToString("D"),
                _ => null,
            })!;

            await shell.OpenPushTargetAsync(target).ConfigureAwait(true);

            Assert.Equal(WorkspaceSection.Omnichannel, workspace.Navigation.ActiveSection);
            Assert.True(workspace.Navigation.IsMobileConversationOpen);
            Assert.Equal(customer.RoomId, workspace.Room.ActiveRoomId);
        }
    }

    [Fact]
    public async Task UnknownCustomerConversation_ShowsTheCustomerList()
    {
        _ = _first.AddRoom("nội-bộ");
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_first.Session).ConfigureAwait(true);
            WorkspaceViewModel workspace = shell.ActiveWorkspace!;

            await shell.OpenPushTargetAsync(new ConversationPushTarget(_first.OrganizationId, Guid.CreateVersion7())).ConfigureAwait(true);

            Assert.Equal(WorkspaceSection.Omnichannel, workspace.Navigation.ActiveSection);
            Assert.False(workspace.Navigation.IsMobileConversationOpen);
            Assert.Equal(Guid.Empty, workspace.Room.ActiveRoomId);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DuringTheStartUpRestore_OnlyAnotherOrganizationIsRestored_Once(bool anotherOrganization)
    {
        ConversationRoomItem mine = _first.AddRoom("của-tôi");
        ConversationRoomItem theirs = _second.AddRoom("của-họ");
        TaskCompletionSource<IWorkspaceSession?> startUp = new(TaskCreationOptions.RunContinuationsAsynchronously);
        this.Restore.HasOneStoredAccount(() => startUp.Task);
        this.StoredAccount(_second);
        Account wantedAccount = anotherOrganization ? _second : _first;
        ConversationRoomItem wanted = anotherOrganization ? theirs : mine;
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            Task restore = shell.RestoreLastSessionAsync();
            await shell.OpenPushTargetAsync(new RoomPushTarget(wantedAccount.OrganizationId, wanted.RoomId)).ConfigureAwait(true);
            _ = await this.Restore.DidNotReceive().RestoreSessionAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);

            startUp.SetResult(_first.Session);
            await restore.WaitAsync(s_signalWait).ConfigureAwait(true);

            _ = await this.Restore.Received(anotherOrganization ? 1 : 0).RestoreSessionAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
            Assert.Equal(wantedAccount.OrganizationId, shell.ActiveWorkspace!.Account.OrganizationId);
            Assert.Equal(wanted.RoomId, shell.ActiveWorkspace.Room.ActiveRoomId);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Locked_NothingHappensUntilTheUnlock(bool byIdleTimeout)
    {
        ConversationRoomItem open = _first.AddRoom("đang-mở");
        ConversationRoomItem theirs = _second.AddRoom("của-họ");
        this.StoredAccount(_second);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_first.Session).ConfigureAwait(true);
            WorkspaceViewModel mine = shell.ActiveWorkspace!;
            await mine.SelectRoomAsync(open.RoomId).ConfigureAwait(true);
            if (byIdleTimeout)
            {
                // No tick has run since: the tap itself must apply the lock.
                shell.Settings.LockOnIdle = true;
                _time.Advance(TimeSpan.FromMinutes(6));
            }
            else
            {
                shell.IsWorkspaceLocked = true;
            }

            await shell.OpenPushTargetAsync(new RoomPushTarget(_second.OrganizationId, theirs.RoomId)).ConfigureAwait(true);

            Assert.True(shell.IsWorkspaceLocked);
            Assert.Same(mine, shell.ActiveWorkspace);
            Assert.Equal(open.RoomId, mine.Room.ActiveRoomId);
            _ = await this.Restore.DidNotReceive().RestoreSessionAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);

            await this.UnlockAndWaitForRoomAsync(shell, theirs.RoomId).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task AnAccountRestoredAfterTheIdleTime_IsLockedBeforeAnythingIsRead()
    {
        ConversationRoomItem theirs = _second.AddRoom("của-họ", unread: 2);
        this.StoredAccount(_second);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            // Wide: the first load opens a room, which only the lock keeps from being read.
            shell.SetCompactLayout(false);
            shell.Settings.LockOnIdle = true;
            _time.Advance(TimeSpan.FromMinutes(6));

            await shell.OpenPushTargetAsync(new RoomPushTarget(_second.OrganizationId, theirs.RoomId)).ConfigureAwait(true);

            Assert.True(shell.IsWorkspaceLocked);
            Assert.Equal(theirs.RoomId, shell.ActiveWorkspace!.Room.ActiveRoomId);
            _ = await _second.Session.DidNotReceive().MarkReadAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task AnAccountAttachedWhileTheAppIsNotInFront_ReadsNothing()
    {
        _ = _first.AddRoom("của-tôi", unread: 2);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            shell.SetCompactLayout(false);
            shell.SetAppInFront(false);

            await shell.AttachSessionAsync(_first.Session).ConfigureAwait(true);

            _ = await _first.Session.DidNotReceive().MarkReadAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task LockedWhileTheAccountIsRestored_StaysLocked()
    {
        ConversationRoomItem theirs = _second.AddRoom("của-họ");
        TaskCompletionSource<IWorkspaceSession?> stored = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = this.Restore.RestoreSessionAsync(_second.OrganizationId, Arg.Any<CancellationToken>()).Returns(stored.Task);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_first.Session).ConfigureAwait(true);
            Task opening = shell.OpenPushTargetAsync(new RoomPushTarget(_second.OrganizationId, theirs.RoomId));
            shell.IsWorkspaceLocked = true;

            stored.SetResult(_second.Session);
            await opening.WaitAsync(s_signalWait).ConfigureAwait(true);

            Assert.True(shell.IsWorkspaceLocked);
            Assert.NotEqual(theirs.RoomId, shell.ActiveWorkspace!.Room.ActiveRoomId);

            await this.UnlockAndWaitForRoomAsync(shell, theirs.RoomId).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task HeldByThePrivacyNotice_IsNotSignedOut_AndTheTargetOpensAfterTheAcknowledgement()
    {
        ConversationRoomItem theirs = _second.AddRoom("của-họ");
        this.Restore.HasOneStoredAccount(() => Task.FromResult<IWorkspaceSession?>(_first.Session));
        this.StoredAccount(_second);
        AppShellViewModel shell = await this.CreateGatedShellAsync().ConfigureAwait(true);
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);
            Assert.Equal(PrivacyNoticeGateState.Required, shell.PrivacyNotice.State);

            await shell.OpenPushTargetAsync(new RoomPushTarget(_second.OrganizationId, theirs.RoomId)).ConfigureAwait(true);

            _ = await this.Restore.DidNotReceive().RestoreSessionAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
            await _first.Session.DidNotReceive().DisposeAsync().ConfigureAwait(true);

            Task opened = WaitForRoomAsync(shell, theirs.RoomId);
            shell.PrivacyNotice.IsAcceptChecked = true;
            await shell.PrivacyNotice.AcceptCommand.ExecuteAsync(null).ConfigureAwait(true);
            await opened.WaitAsync(s_signalWait).ConfigureAwait(true);

            await ((ISessionConnectionWorkspaceSession)_first.Session).DidNotReceive().SignOutAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task DecliningThePrivacyNotice_DropsTheTarget()
    {
        ConversationRoomItem wanted = _first.AddRoom("của-tôi");
        this.Restore.HasOneStoredAccount(() => Task.FromResult<IWorkspaceSession?>(_first.Session));
        AppShellViewModel shell = await this.CreateGatedShellAsync().ConfigureAwait(true);
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);
            await shell.OpenPushTargetAsync(new RoomPushTarget(_first.OrganizationId, wanted.RoomId)).ConfigureAwait(true);

            shell.PrivacyNotice.SignOutCommand.Execute(null);
            Account again = new("scope-again", _first.OrganizationId);
            again.Rooms.Add(wanted);
            await shell.AttachSessionAsync(again.Session).ConfigureAwait(true);

            Assert.NotEqual(wanted.RoomId, shell.ActiveWorkspace!.Room.ActiveRoomId);
        }
    }

    [Theory]
    [InlineData(0, false, true)]
    [InlineData(10, false, false)]
    [InlineData(0, true, false)]
    public async Task NothingStored_TheTargetWaitsForTheSignIn(int minutes, bool signsOut, bool opens)
    {
        ConversationRoomItem wanted = _second.AddRoom("của-họ");
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_first.Session).ConfigureAwait(true);
            await shell.OpenPushTargetAsync(new RoomPushTarget(_second.OrganizationId, wanted.RoomId)).ConfigureAwait(true);

            _time.Advance(TimeSpan.FromMinutes(minutes));
            if (signsOut)
            {
                await shell.SignOutActiveScopeCommand.ExecuteAsync(null).ConfigureAwait(true);
            }

            await shell.AttachSessionAsync(_second.Session).ConfigureAwait(true);

            Assert.Equal(opens, shell.ActiveWorkspace!.Room.ActiveRoomId == wanted.RoomId);
        }
    }

    [Theory]
    [InlineData(5, false, true)]
    [InlineData(31, false, false)]
    [InlineData(5, true, false)]
    public async Task UnknownRoom_ShowsTheList_AndOpensOnlyWhenTheListBringsItInTime(int seconds, bool opensAnother, bool opens)
    {
        ConversationRoomItem other = _first.AddRoom("khác");
        ConversationRoomItem late = Account.Room("đến-sau");
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_first.Session).ConfigureAwait(true);
            WorkspaceViewModel workspace = shell.ActiveWorkspace!;
            await workspace.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Contacts).ConfigureAwait(true);

            await shell.OpenPushTargetAsync(new RoomPushTarget(_first.OrganizationId, late.RoomId)).ConfigureAwait(true);

            Assert.Equal(WorkspaceSection.InternalChat, workspace.Navigation.ActiveSection);
            Assert.False(workspace.Navigation.IsMobileConversationOpen);
            _ = await _first.Session.DidNotReceive().LoadMessagesAsync(late.RoomId, Arg.Any<CancellationToken>()).ConfigureAwait(true);

            if (opensAnother)
            {
                await workspace.SelectRoomAsync(other.RoomId).ConfigureAwait(true);
            }

            _time.Advance(TimeSpan.FromSeconds(seconds));
            _first.Rooms.Add(late);
            await workspace.SyncWorkspaceAsync().ConfigureAwait(true);

            Assert.Equal(opens, workspace.Room.ActiveRoomId == late.RoomId);
        }
    }

    [Fact]
    public async Task TargetOfTheOpenRoom_KeepsTheComposerText()
    {
        ConversationRoomItem open = _first.AddRoom("đang-mở");
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_first.Session).ConfigureAwait(true);
            WorkspaceViewModel workspace = shell.ActiveWorkspace!;
            await workspace.SelectRoomAsync(open.RoomId).ConfigureAwait(true);
            workspace.MessageComposer.ComposerText = "đang gõ dở";
            await workspace.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Contacts).ConfigureAwait(true);

            await shell.OpenPushTargetAsync(new RoomPushTarget(_first.OrganizationId, open.RoomId)).ConfigureAwait(true);

            Assert.Equal("đang gõ dở", workspace.MessageComposer.ComposerText);
            Assert.Equal(WorkspaceSection.InternalChat, workspace.Navigation.ActiveSection);
            Assert.True(workspace.Navigation.IsMobileConversationOpen);
        }
    }

    [Fact]
    public async Task Announcement_ShowsTheAnnouncementsOfThatAccount_OnThePhoneLayout()
    {
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_second.Session).ConfigureAwait(true);
            WorkspaceViewModel target = shell.ActiveWorkspace!;
            await shell.AttachSessionAsync(_first.Session).ConfigureAwait(true);
            _second.Session.ClearReceivedCalls();

            await shell.OpenPushTargetAsync(new AnnouncementPushTarget(_second.OrganizationId)).ConfigureAwait(true);

            Assert.Same(target, shell.ActiveWorkspace);
            Assert.True(shell.Settings.IsOpen);
            Assert.True(shell.Settings.IsAnnouncementsSection);
            Assert.True(shell.Settings.IsSettingsDetailPaneVisible);
            Assert.Same(target.Announcements, shell.Settings.Announcements);
            _ = await _second.Session.Received(1).ListAnnouncementsAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IdleTimeoutPassedWithNoWorkspaceOnScreen_TheRestoredAccountIsLocked(bool duringTheRestore)
    {
        ConversationRoomItem theirs = _second.AddRoom("của-họ");
        TaskCompletionSource<IWorkspaceSession?> stored = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = this.Restore.RestoreSessionAsync(_second.OrganizationId, Arg.Any<CancellationToken>()).Returns(stored.Task);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_first.Session).ConfigureAwait(true);
            shell.Settings.LockOnIdle = true;
            if (!duringTheRestore)
            {
                shell.ShowAddServerCommand.Execute(null);
                _time.Advance(TimeSpan.FromMinutes(6));
            }

            Task opening = shell.OpenPushTargetAsync(new RoomPushTarget(_second.OrganizationId, theirs.RoomId));
            if (duringTheRestore)
            {
                _time.Advance(TimeSpan.FromMinutes(6));
            }

            stored.SetResult(_second.Session);
            await opening.WaitAsync(s_signalWait).ConfigureAwait(true);

            Assert.True(shell.IsWorkspaceLocked);
            Assert.NotEqual(theirs.RoomId, shell.ActiveWorkspace!.Room.ActiveRoomId);

            await this.UnlockAndWaitForRoomAsync(shell, theirs.RoomId).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SignInMadeWhileTheAccountIsRestored_Wins()
    {
        Account fresh = new("scope-second", _second.OrganizationId);
        ConversationRoomItem theirs = fresh.AddRoom("của-họ");
        TaskCompletionSource<IWorkspaceSession?> stored = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = this.Restore.RestoreSessionAsync(_second.OrganizationId, Arg.Any<CancellationToken>()).Returns(stored.Task);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            Task opening = shell.OpenPushTargetAsync(new RoomPushTarget(_second.OrganizationId, theirs.RoomId));
            await shell.AttachSessionAsync(fresh.Session).ConfigureAwait(true);

            stored.SetResult(_second.Session);
            await opening.WaitAsync(s_signalWait).ConfigureAwait(true);

            await _second.Session.Received(1).DisposeAsync().ConfigureAwait(true);
            await fresh.Session.DidNotReceive().DisposeAsync().ConfigureAwait(true);
            Assert.Same(fresh.Session.Account, shell.ActiveWorkspace!.Account);
            Assert.Equal(theirs.RoomId, shell.ActiveWorkspace.Room.ActiveRoomId);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RestoreThatGivesNothing_TheNewerTargetIsStillRestored(bool fails)
    {
        ConversationRoomItem theirs = _second.AddRoom("của-họ");
        TaskCompletionSource<IWorkspaceSession?> stored = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = this.Restore.RestoreSessionAsync(_first.OrganizationId, Arg.Any<CancellationToken>()).Returns(stored.Task);
        this.StoredAccount(_second);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            Task first = shell.OpenPushTargetAsync(new AnnouncementPushTarget(_first.OrganizationId));
            await shell.OpenPushTargetAsync(new RoomPushTarget(_second.OrganizationId, theirs.RoomId)).ConfigureAwait(true);

            if (fails)
            {
                stored.SetException(new InvalidOperationException("The store cannot be read."));
            }
            else
            {
                stored.SetResult(null);
            }

            await first.WaitAsync(s_signalWait).ConfigureAwait(true);

            Assert.Equal(_second.OrganizationId, shell.ActiveWorkspace!.Account.OrganizationId);
            Assert.Equal(theirs.RoomId, shell.ActiveWorkspace.Room.ActiveRoomId);
        }
    }

    [Fact]
    public async Task HeldRestore_StaysLocked_AlthoughAnotherAccountAttachedMeanwhile()
    {
        ConversationRoomItem mine = _first.AddRoom("của-tôi");
        this.StoredAccount(_first);
        AppShellViewModel shell = await this.CreateGatedShellAsync().ConfigureAwait(true);
        await using (shell.ConfigureAwait(true))
        {
            await shell.OpenPushTargetAsync(new RoomPushTarget(_first.OrganizationId, mine.RoomId)).ConfigureAwait(true);
            Assert.Equal(PrivacyNoticeGateState.Required, shell.PrivacyNotice.State);
            await shell.AttachSessionAsync(_second.Session).ConfigureAwait(true);
            shell.IsWorkspaceLocked = true;

            shell.PrivacyNotice.IsAcceptChecked = true;
            await shell.PrivacyNotice.AcceptCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal(_first.OrganizationId, shell.ActiveWorkspace!.Account.OrganizationId);
            Assert.True(shell.IsWorkspaceLocked);
            Assert.NotEqual(mine.RoomId, shell.ActiveWorkspace.Room.ActiveRoomId);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WideLayout_ARoomBehindAnotherSection_IsNotBroughtBackAsRead(bool targetIsListed)
    {
        ConversationRoomItem open = _first.AddRoom("đang-mở", unread: 2);
        ConversationRoomItem wanted = targetIsListed ? _first.AddRoom("kênh-cần") : Account.Room("chưa-có");
        _ = _first.Session.MarkReadAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Unavailable));
        AppShellViewModel shell = this.CreateShell();
        shell.SetCompactLayout(false);
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_first.Session).ConfigureAwait(true);
            WorkspaceViewModel workspace = shell.ActiveWorkspace!;
            await workspace.SelectRoomAsync(open.RoomId).ConfigureAwait(true);
            workspace.MessageComposer.ComposerText = "đang gõ dở";
            await workspace.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Contacts).ConfigureAwait(true);
            _first.Session.ClearReceivedCalls();

            await shell.OpenPushTargetAsync(new RoomPushTarget(_first.OrganizationId, wanted.RoomId)).ConfigureAwait(true);

            _ = await _first.Session.DidNotReceive().MarkReadAsync(open.RoomId, Arg.Any<long>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
            Assert.Equal(WorkspaceSection.InternalChat, workspace.Navigation.ActiveSection);
            Assert.Equal(targetIsListed ? wanted.RoomId : Guid.Empty, workspace.Room.ActiveRoomId);

            await workspace.SelectRoomAsync(open.RoomId).ConfigureAwait(true);
            Assert.Equal("đang gõ dở", workspace.MessageComposer.ComposerText);
        }
    }

    [Fact]
    public async Task WideLayout_UnknownRoom_ClosesTheCustomerConversationBesideTheList()
    {
        ConversationRoomItem customer = Account.Room("khách") with { Section = WorkspaceSection.Omnichannel, Kind = ConversationKind.ExternalCustomer };
        _first.Rooms.Add(customer);
        AppShellViewModel shell = this.CreateShell();
        shell.SetCompactLayout(false);
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_first.Session).ConfigureAwait(true);
            WorkspaceViewModel workspace = shell.ActiveWorkspace!;
            await workspace.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
            Assert.Equal(customer.RoomId, workspace.Room.ActiveRoomId);

            await shell.OpenPushTargetAsync(new RoomPushTarget(_first.OrganizationId, Guid.CreateVersion7())).ConfigureAwait(true);

            Assert.Equal(WorkspaceSection.InternalChat, workspace.Navigation.ActiveSection);
            Assert.Equal(Guid.Empty, workspace.Room.ActiveRoomId);
        }
    }

    [Fact]
    public async Task WideLayout_UnknownRoom_LeavesTheRoomOnScreenAsItIs()
    {
        ConversationRoomItem open = _first.AddRoom("đang-mở");
        AppShellViewModel shell = this.CreateShell();
        shell.SetCompactLayout(false);
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_first.Session).ConfigureAwait(true);
            WorkspaceViewModel workspace = shell.ActiveWorkspace!;
            await workspace.SelectRoomAsync(open.RoomId).ConfigureAwait(true);
            workspace.MessageComposer.ComposerText = "đang gõ dở";

            await shell.OpenPushTargetAsync(new RoomPushTarget(_first.OrganizationId, Guid.CreateVersion7())).ConfigureAwait(true);

            Assert.Equal(open.RoomId, workspace.Room.ActiveRoomId);
            Assert.Equal("đang gõ dở", workspace.MessageComposer.ComposerText);
        }
    }

    private static Task WaitForRoomAsync(AppShellViewModel shell, Guid roomId)
    {
        TaskCompletionSource opened = new(TaskCreationOptions.RunContinuationsAsynchronously);
        shell.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(shell.ActiveWorkspace) && shell.ActiveWorkspace is { } workspace)
            {
                workspace.Room.PropertyChanged += (_, _) =>
                {
                    if (workspace.Room.ActiveRoomId == roomId)
                    {
                        _ = opened.TrySetResult();
                    }
                };
            }
        };
        return opened.Task;
    }

    private async Task UnlockAndWaitForRoomAsync(AppShellViewModel shell, Guid roomId)
    {
        if (shell.ActiveWorkspace!.Account.OrganizationId == _second.OrganizationId)
        {
            shell.UnlockWorkspace();
        }
        else
        {
            Task opened = WaitForRoomAsync(shell, roomId);
            shell.UnlockWorkspace();
            await opened.WaitAsync(s_signalWait).ConfigureAwait(true);
        }

        Assert.Equal(roomId, shell.ActiveWorkspace.Room.ActiveRoomId);
    }

    private void StoredAccount(Account account)
        => _ = this.Restore.RestoreSessionAsync(account.OrganizationId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IWorkspaceSession?>(account.Session));

    private AppShellViewModel CreateShell(IPrivacyAckStore? ackStore = null, IPrivacyNoticeClientSource? clients = null)
    {
        AppShellViewModel shell = new(
            new SynchronousUIDispatcher(),
            _gateway,
            new LocalizationService(),
            new InMemoryUserPreferencesStore(),
            new SimulatedStorageUsageService(_time),
            new InMemoryStartupRegistrationService(),
            new InMemoryNotificationService(),
            new InMemoryScreenCaptureService(),
            new InMemoryClipboardService(),
            new InMemoryFilePickerService(),
            _time,
            privacyAckStore: ackStore,
            privacyNoticeClients: clients);
        shell.SetCompactLayout(true);
        return shell;
    }

    // The first account has not accepted the notice; the second one has, on this device.
    private async Task<AppShellViewModel> CreateGatedShellAsync()
    {
        IPrivacyNoticeClient client = Substitute.For<IPrivacyNoticeClient>();
        _ = client.GetStatusAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<PrivacyNoticeStatus?>(new PrivacyNoticeStatus(PrivacyNoticeContent.CurrentVersion, 0)));
        _ = client.AcknowledgeAsync(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
        PrivacyNoticeGateViewModelTests.MemoryAckStore acknowledged = new();
        await acknowledged.SaveAsync("scope-second", new PrivacyAckRecord(PrivacyNoticeContent.CurrentVersion, 1)).ConfigureAwait(true);
        return this.CreateShell(acknowledged, new PrivacyNoticeGateViewModelTests.Source(client));
    }

    /// <summary>One signed-in account of one organization, over a substitute session.</summary>
    [Theory]
    [InlineData(WorkspaceSection.Contacts, false)]
    [InlineData(WorkspaceSection.PersonalMe, false)]
    [InlineData(WorkspaceSection.Omnichannel, false)]
    [InlineData(WorkspaceSection.Contacts, true)]
    public async Task ToastClicked_FromAnotherSection_ShowsItsRoom(WorkspaceSection section, bool compact)
    {
        ConversationRoomItem wanted = _first.AddRoom("kênh-cần");
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_first.Session).ConfigureAwait(true);
            WorkspaceViewModel workspace = shell.ActiveWorkspace!;
            workspace.Navigation.IsCompactLayout = compact;
            await workspace.SwitchSectionCommand.ExecuteAsync(section).ConfigureAwait(true);
            workspace.MessageTimeline.PhotoViewer.IsOpen = true;
            shell.Toast.Show("scope-first", wanted.RoomId, "tiêu đề", "phụ đề", playSound: false);

            await shell.Toast.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal(WorkspaceSection.InternalChat, workspace.Navigation.ActiveSection);
            Assert.True(workspace.Navigation.IsMobileConversationOpen);
            Assert.Equal(wanted.RoomId, workspace.Room.ActiveRoomId);
            Assert.False(workspace.MessageTimeline.PhotoViewer.IsOpen);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ToastClicked_ForTheRoomThatIsOpen_BringsItOnScreenAndKeepsTheComposerText(bool compact)
    {
        ConversationRoomItem wanted = _first.AddRoom("kênh-cần");
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_first.Session).ConfigureAwait(true);
            WorkspaceViewModel workspace = shell.ActiveWorkspace!;
            workspace.Navigation.IsCompactLayout = compact;
            await workspace.SelectRoomAsync(wanted.RoomId).ConfigureAwait(true);
            workspace.MessageComposer.ComposerText = "đang gõ dở";
            await workspace.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Contacts).ConfigureAwait(true);
            shell.Toast.Show("scope-first", wanted.RoomId, "tiêu đề", "phụ đề", playSound: false);

            await shell.Toast.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal(WorkspaceSection.InternalChat, workspace.Navigation.ActiveSection);
            Assert.True(workspace.Navigation.IsMobileConversationOpen);
            Assert.Equal(wanted.RoomId, workspace.Room.ActiveRoomId);
            Assert.Equal("đang gõ dở", workspace.MessageComposer.ComposerText);
        }
    }

    [Fact]
    public async Task ReplyToMe_IsAnnouncedForARoomNotInFront_AndNotForTheOpenOne()
    {
        ConversationRoomItem open = _first.AddRoom("đang-mở");
        ConversationRoomItem other = _first.AddRoom("khác") with { NotifyLevel = NotifyLevel.Mentions };
        _first.Rooms[1] = other;
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_first.Session).ConfigureAwait(true);
            await shell.ActiveWorkspace!.SelectRoomAsync(open.RoomId).ConfigureAwait(true);

            _first.Session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(ReplyToMe(open.RoomId));
            Assert.False(shell.Toast.IsVisible);

            _first.Session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(ReplyToMe(other.RoomId));
            Assert.True(shell.Toast.IsVisible);
        }
    }

    private static ChatMessageItem ReplyToMe(Guid roomId) => new()
    {
        MessageId = Guid.CreateVersion7(),
        RoomId = roomId,
        RoomSeq = 6,
        ModSeq = 6,
        SenderId = Guid.CreateVersion7(),
        SenderName = "Lan",
        Body = "vâng",
        RepliesToMe = true,
    };

    private sealed class Account
    {
        public Account(string scopeKey, Guid organizationId)
        {
            this.OrganizationId = organizationId;
            this.Session = Substitute.For<IWorkspaceSession, ISessionConnectionWorkspaceSession>();
            _ = ((ISessionConnectionWorkspaceSession)this.Session).ConnectionState.Returns(WorkspaceConnectionState.Connected);
            _ = this.Session.Account.Returns(new ServerAccountDescriptor
            {
                ScopeKey = scopeKey,
                Server = new PinnedServerEndpoint
                {
                    HostKey = "chat.example.test:443",
                    WebSocketUrl = "wss://chat.example.test/ws/",
                    ServerPublicKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
                },
                OrganizationId = organizationId,
                OrganizationName = "Organization",
                OrganizationSlug = "organization",
                MemberId = Guid.CreateVersion7(),
                DisplayName = "Tôi",
            });
            _ = this.Session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(_ => this.Snapshot());
            _ = this.Session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(_ => this.Snapshot());
            _ = this.Session.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(ContactsSnapshot.Empty));
            _ = this.Session.LoadCachedLabelsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
            _ = this.Session.LoadLabelsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
            _ = this.Session.LoadOmnichannelLabelsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
            _ = this.Session.LoadChannelAccountNoticesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChannelAccountNoticeItem>>([]));
            _ = this.Session.LoadQuickRepliesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new LoadQuickRepliesResult(OpStatus.Ok, [])));
            _ = this.Session.LoadDraftsAsync(Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<IReadOnlyDictionary<Guid, RoomDraftState>>(new Dictionary<Guid, RoomDraftState>()));
            _ = this.Session.LoadSavedAttachmentPathsAsync(Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<IReadOnlyDictionary<Guid, string>>(new Dictionary<Guid, string>()));
            _ = this.Session.LoadCachedMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([]));
            _ = this.Session.LoadMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([]));
            _ = this.Session.LoadCachedMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>([]));
            _ = this.Session.LoadMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>([]));
            _ = this.Session.ListAnnouncementsAsync(Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<(OpStatus, IReadOnlyList<AnnouncementItem>)>((OpStatus.Ok, [])));
        }

        public Guid OrganizationId { get; }

        public IWorkspaceSession Session { get; }

        public List<ConversationRoomItem> Rooms { get; } = [];

        public static ConversationRoomItem Room(string title, int unread = 0) => new()
        {
            RoomId = Guid.CreateVersion7(),
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.PublicChannel,
            Title = title,
            UnreadCount = unread,
            LastSeq = 5,
        };

        public ConversationRoomItem AddRoom(string title, int unread = 0)
        {
            ConversationRoomItem room = Room(title, unread);
            this.Rooms.Add(room);
            return room;
        }

        private Task<IReadOnlyList<ConversationRoomItem>> Snapshot()
            => Task.FromResult<IReadOnlyList<ConversationRoomItem>>([.. this.Rooms]);
    }
}

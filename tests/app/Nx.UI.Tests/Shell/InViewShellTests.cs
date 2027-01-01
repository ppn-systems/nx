// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Chat.Rooms;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.SignIn.Abstractions;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.Tests.Workspace.Notifications;
using Nx.UI.ViewModels.Onboarding;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Shell.Notifications;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Shell;

/// <summary>What arrives under a screen that covers the workspace, or in another account's one, is not read.</summary>
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The shell owns the attached sessions.")]
public sealed class InViewShellTests
{
    private static readonly Guid s_room = NotifyLevelWorkspaceHarness.ActiveRoom;

    private readonly FakeTimeProvider _time = new(NotifyLevelWorkspaceHarness.Now);

    public enum Cover
    {
        Lock,
        Settings,
        ChooseServer,
        PrivacyGate,
        OtherAccount,
    }

    [Theory]
    [InlineData(Cover.Lock)]
    [InlineData(Cover.Settings)]
    [InlineData(Cover.ChooseServer)]
    [InlineData(Cover.PrivacyGate)]
    [InlineData(Cover.OtherAccount)]
    public async Task APushUnderACover_IsUnread_AndReportedOnceWhenUncovered(Cover cover)
    {
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            IWorkspaceSession session = Session("0123456789abcdef");
            await shell.AttachSessionAsync(session).ConfigureAwait(true);
            WorkspaceViewModel workspace = shell.ActiveWorkspace!;
            Assert.Equal(s_room, workspace.Room.ActiveRoomId);
            switch (cover)
            {
                case Cover.Lock:
                    shell.IsWorkspaceLocked = true;
                    break;
                case Cover.Settings:
                    shell.Settings.IsOpen = true;
                    break;
                case Cover.ChooseServer:
                    shell.IsShowingChooseServer = true;
                    break;
                case Cover.PrivacyGate:
                    shell.PrivacyNotice.State = PrivacyNoticeGateState.Required;
                    break;
                case Cover.OtherAccount:
                default:
                    await shell.AttachSessionAsync(Session("fedcba9876543210")).ConfigureAwait(true);
                    break;
            }

            Push(session, 2);

            Assert.Equal(1, workspace.ConversationList.Conversations.Single(c => c.RoomId == s_room).UnreadCount);
            _ = await session.DidNotReceive().MarkReadAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);

            switch (cover)
            {
                case Cover.Lock:
                    shell.UnlockWorkspace();
                    break;
                case Cover.Settings:
                    shell.Settings.IsOpen = false;
                    break;
                case Cover.ChooseServer:
                    shell.IsShowingChooseServer = false;
                    break;
                case Cover.PrivacyGate:
                    shell.PrivacyNotice.State = PrivacyNoticeGateState.Hidden;
                    break;
                case Cover.OtherAccount:
                default:
                    shell.Servers.Single(s => s.ScopeKey == "0123456789abcdef").SelectCommand.Execute(null);
                    break;
            }

            _ = await session.Received(1).MarkReadAsync(s_room, 2, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task APushUnderThePasswordScreenOfAnotherAccount_IsUnread_AndReportedWhenTheScreenGoes()
    {
        Guid organization = Guid.CreateVersion7();
        IWorkspaceSession held = Session("fedcba9876543210");
        ServerAccountDescriptor heldAccount = held.Account with { OrganizationId = organization };
        _ = held.Account.Returns(heldAccount);
        _ = held.IsPasswordChangeRequired.Returns(true);
        IServerConnectionGateway gateway = Substitute.For<IServerConnectionGateway, ISessionRestoreGateway>();
        _ = ((ISessionRestoreGateway)gateway).RestoreSessionAsync(organization, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IWorkspaceSession?>(held));
        AppShellViewModel shell = FakeWorkspaceShell.Create(
            new FakeSynchronousUIDispatcher(), _time, startInWorkspace: false, connectionGateway: gateway);
        await using (shell.ConfigureAwait(true))
        {
            IWorkspaceSession session = Session("0123456789abcdef");
            await shell.AttachSessionAsync(session).ConfigureAwait(true);
            WorkspaceViewModel workspace = shell.ActiveWorkspace!;

            await shell.OpenPushTargetAsync(new RoomPushTarget(organization, Guid.CreateVersion7())).ConfigureAwait(true);
            Assert.True(shell.RequiredPassword.IsBlocking);
            Push(session, 2);

            Assert.Equal(1, workspace.ConversationList.Conversations.Single(c => c.RoomId == s_room).UnreadCount);
            _ = await session.DidNotReceive().MarkReadAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);

            ((ISessionConnectionWorkspaceSession)held).SessionEnded += Raise.Event<Action>();

            Assert.False(shell.RequiredPassword.IsBlocking);
            _ = await session.Received(1).MarkReadAsync(s_room, 2, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ComingToTheFrontAfterTheIdleTime_LocksBeforeAnythingIsRead(bool settingsOpen)
    {
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            IWorkspaceSession session = Session("0123456789abcdef");
            await shell.AttachSessionAsync(session).ConfigureAwait(true);
            shell.Settings.LockOnIdle = true;
            shell.SetAppInFront(false);
            shell.Settings.IsOpen = settingsOpen;
            Push(session, 2);
            _time.Advance(TimeSpan.FromMinutes(10));

            shell.SetAppInFront(true);

            Assert.True(shell.IsWorkspaceLocked);
            _ = await session.DidNotReceive().MarkReadAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task TheIdleLockOverOpenSettings_ShowsNothingInBetween()
    {
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            IWorkspaceSession session = Session("0123456789abcdef");
            await shell.AttachSessionAsync(session).ConfigureAwait(true);
            shell.Settings.LockOnIdle = true;
            shell.Settings.IsOpen = true;
            Push(session, 2);
            _time.Advance(TimeSpan.FromMinutes(10));

            Assert.True(shell.EvaluateIdleLock());

            _ = await session.DidNotReceive().MarkReadAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    private static IWorkspaceSession Session(string scopeKey)
    {
        IWorkspaceSession session = NotifyLevelWorkspaceHarness.CreateSession(
            [NotifyLevelWorkspaceHarness.Room(s_room, ConversationKind.PrivateChannel, NotifyLevel.All)],
            Substitute.For<IWorkspaceSession, ISessionConnectionWorkspaceSession>());
        ServerAccountDescriptor account = session.Account with { ScopeKey = scopeKey };
        _ = session.Account.Returns(account);
        return session;
    }

    private static void Push(IWorkspaceSession session, long seq)
        => session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(NotifyLevelWorkspaceHarness.Incoming(s_room, seq));

    private AppShellViewModel CreateShell()
        => FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), _time, startInWorkspace: false);
}

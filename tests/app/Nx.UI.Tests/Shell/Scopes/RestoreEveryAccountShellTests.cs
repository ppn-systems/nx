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
using Nx.Contracts.Common;
using Nx.Contracts.Common.Server;
using Nx.Contracts.Identity.Sessions;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.SignIn.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Disk;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.Tests.Onboarding;
using Nx.UI.ViewModels.Onboarding;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Shell.Notifications;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Shell.Scopes;

/// <summary>Every stored account comes back at start, through the real shell and the real privacy gate.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources; each shell is disposed by the test.")]
public sealed class RestoreEveryAccountShellTests
{
    private static readonly TimeSpan s_signalWait = TimeSpan.FromSeconds(30);

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeUserPreferencesStore _preferences = new();
    private readonly PrivacyNoticeGateViewModelTests.MemoryAckStore _acks = new();
    private readonly Dictionary<string, Func<Task<PrivacyAckRecord?>>> _ackReads = new(StringComparer.Ordinal);
    private readonly List<Stored> _stored = [];
    private readonly Queue<IWorkspaceSession> _signIns = new();

    [SingleThreadTheory]
    [InlineData(1)]
    [InlineData(5)]
    public async Task TheShownAccountIsOnScreen_WhileTheNextOneIsStillBeingRestored(int count)
    {
        Stored first = this.Add("first");
        Stored? slow = null;
        for (int i = 1; i < count; i++)
        {
            Stored next = this.Add("other-" + i);
            slow ??= next.Hold();
        }

        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            Task restore = shell.RestoreLastSessionAsync();
            if (slow is not null)
            {
                await slow.Asked.WaitAsync(s_signalWait).ConfigureAwait(true);
                Assert.False(restore.IsCompleted);
            }
            else
            {
                await restore.ConfigureAwait(true);
            }

            Assert.Equal(first.ScopeKey, shell.ActiveWorkspace?.Account.ScopeKey);
            Assert.False(shell.IsShowingChooseServer);
            slow?.Answer();
            await restore.WaitAsync(s_signalWait).ConfigureAwait(true);
            Assert.Equal(count, shell.Servers.Count);
        }
    }

    [SingleThreadFact]
    public async Task ThreeAccounts_TheShownLastIsOnScreen_TheOthersOnlyOnTheRail()
    {
        Stored a = this.Add("a");
        Stored b = this.Add("b");
        Stored c = this.Add("c");
        await this.RememberAsync(b.ScopeKey).ConfigureAwait(true);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);

            Assert.Equal(b.ScopeKey, shell.ActiveWorkspace?.Account.ScopeKey);
            Assert.Equal([b.ScopeKey, a.ScopeKey, c.ScopeKey], shell.Servers.Select(static server => server.ScopeKey));
            Assert.Equal(b.ScopeKey, Assert.Single(shell.Servers, static server => server.IsSelected).ScopeKey);
            Assert.True(shell.HasMultipleServers);
            Assert.Equal("b@example.test", shell.Settings.ToPreferences().LastEmail);
            Assert.All(_stored, static account => Assert.Equal(1, account.Restores));
        }

        Assert.All(_stored, static account => account.AssertDisposedOnceAndNotSignedOut());
    }

    [SingleThreadFact]
    public async Task UnreadOfABackgroundAccount_IsOnTheRail()
    {
        _ = this.Add("a");
        Stored b = this.Add("b");
        _ = b.AddRoom(unread: 4, mentions: 2);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);

            Assert.True(shell.Servers.Single(item => item.ScopeKey == b.ScopeKey).BadgeCount > 0);
            Assert.True(shell.HasUnread);
        }
    }

    [SingleThreadTheory]
    [InlineData(null)]
    [InlineData("no-such-account")]
    public async Task WithoutAChoiceThatMatches_TheMostRecentlyUsedComesFirst(string? remembered)
    {
        Stored a = this.Add("a");
        _ = this.Add("b");
        if (remembered is not null)
        {
            await this.RememberAsync(remembered).ConfigureAwait(true);
        }

        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);

            Assert.Equal(a.ScopeKey, shell.ActiveWorkspace?.Account.ScopeKey);
        }
    }

    [SingleThreadFact]
    public async Task SwitchingOnTheRail_IsRemembered_AlsoWhenTheLastSignInIsNot()
    {
        Stored a = this.Add("a");
        Stored b = this.Add("b");
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            shell.Settings.RememberLastSignIn = false;
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);
            Assert.Equal(string.Empty, (await _preferences.LoadAsync().ConfigureAwait(true)).LastShownScopeKey);

            shell.Servers.Single(item => item.ScopeKey == b.ScopeKey).SelectCommand.Execute(null);

            Assert.Equal(b.ScopeKey, (await _preferences.LoadAsync().ConfigureAwait(true)).LastShownScopeKey);
            Assert.Equal(b.ScopeKey, shell.Settings.ToPreferences().LastShownScopeKey);
        }

        AppShellViewModel next = this.CreateShell();
        await using (next.ConfigureAwait(true))
        {
            await next.Settings.LoadAsync().ConfigureAwait(true);
            await next.RestoreLastSessionAsync().ConfigureAwait(true);

            Assert.Equal(b.ScopeKey, next.ActiveWorkspace?.Account.ScopeKey);
            Assert.Equal(a.ScopeKey, next.Servers[1].ScopeKey);
        }
    }

    [SingleThreadFact]
    public async Task SigningIn_IsRemembered_AndSigningOutRemovesIt()
    {
        Stored a = this.Add("a");
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);
            ConnectedSessionProbe signedIn = Probe("signed-in");
            await this.SignInAsync(shell, signedIn).ConfigureAwait(true);
            Assert.Equal("signed-in", (await _preferences.LoadAsync().ConfigureAwait(true)).LastShownScopeKey);

            await shell.SignOutActiveScopeCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal(string.Empty, (await _preferences.LoadAsync().ConfigureAwait(true)).LastShownScopeKey);
            Assert.Equal(a.ScopeKey, shell.ActiveWorkspace?.Account.ScopeKey);
        }
    }

    [SingleThreadFact]
    public async Task OpeningANotificationOfAnotherAccount_IsRemembered()
    {
        _ = this.Add("a");
        Stored b = this.Add("b");
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);
            shell.Toast.Show(b.ScopeKey, Guid.Empty, "title", "subtitle", playSound: false);

            await shell.Toast.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal(b.ScopeKey, shell.ActiveWorkspace?.Account.ScopeKey);
            Assert.Equal(b.ScopeKey, (await _preferences.LoadAsync().ConfigureAwait(true)).LastShownScopeKey);
        }
    }

    [SingleThreadTheory]
    [InlineData("choose-server")]
    [InlineData("dialog")]
    [InlineData("lock")]
    public async Task ABackgroundAccount_ChangesNothingOnScreen(string covering)
    {
        Stored a = this.Add("a");
        Stored b = this.Add("b").Hold();
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            shell.Settings.LockOnIdle = true;
            Task restore = shell.RestoreLastSessionAsync();
            await b.Asked.WaitAsync(s_signalWait).ConfigureAwait(true);
            switch (covering)
            {
                case "choose-server":
                    shell.ShowAddServerCommand.Execute(null);
                    break;
                case "dialog":
                    shell.Settings.OpenAt(SettingsSection.General);
                    break;
                default:
                    shell.IsWorkspaceLocked = true;
                    break;
            }

            WorkspaceViewModel shown = shell.ActiveWorkspace!;
            string lastEmail = shell.Settings.ToPreferences().LastEmail;

            b.Answer();
            await restore.WaitAsync(s_signalWait).ConfigureAwait(true);

            Assert.Equal(2, shell.Servers.Count);
            Assert.Same(shown, shell.ActiveWorkspace);
            Assert.Equal(a.ScopeKey, Assert.Single(shell.Servers, static server => server.IsSelected).ScopeKey);
            Assert.Equal(covering == "choose-server", shell.IsShowingChooseServer);
            Assert.Equal(covering == "dialog", shell.Settings.IsOpen);
            Assert.Equal(covering == "lock", shell.IsWorkspaceLocked);
            Assert.Equal(lastEmail, shell.Settings.ToPreferences().LastEmail);
        }
    }

    [SingleThreadFact]
    public async Task ABackgroundAccount_DoesNotResetTheIdleTime()
    {
        _ = this.Add("a");
        Stored b = this.Add("b").Hold();
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            shell.Settings.LockOnIdle = true;
            Task restore = shell.RestoreLastSessionAsync();
            await b.Asked.WaitAsync(s_signalWait).ConfigureAwait(true);
            // Past the idle lock, and short of the time after which an account without a connection closes.
            _time.Advance(TimeSpan.FromMinutes(6));

            b.Answer();
            await restore.WaitAsync(s_signalWait).ConfigureAwait(true);

            Assert.True(shell.EvaluateIdleLock());
        }
    }

    [SingleThreadFact]
    public async Task AccountsThatNeedAPassword_ComeLast_OneAtATime_AndNoneIsSignedOut()
    {
        Stored a = this.Add("a");
        Stored b = this.Add("b").RequirePassword();
        Stored c = this.Add("c").RequirePassword();
        Stored d = this.Add("d");
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);

            Assert.Equal([a.ScopeKey, d.ScopeKey], shell.Servers.Select(static server => server.ScopeKey));
            Assert.True(shell.RequiredPassword.IsBlocking);
            Assert.Equal(0, c.Probe.Disposals);

            b.ChangePassword();
            Assert.True(shell.RequiredPassword.IsBlocking);
            Assert.Equal(3, shell.Servers.Count);
            c.ChangePassword();

            Assert.False(shell.RequiredPassword.IsBlocking);
            Assert.Equal(4, shell.Servers.Count);
            Assert.Equal(a.ScopeKey, shell.ActiveWorkspace?.Account.ScopeKey);
        }

        Assert.All(_stored, static account => account.AssertDisposedOnceAndNotSignedOut());
    }

    [SingleThreadFact]
    public async Task AccountsThatNeedTheNotice_ComeLast_OneAtATime_AndNoneIsSignedOut()
    {
        Stored a = this.Add("a").Acknowledged(_acks);
        Stored b = this.Add("b");
        Stored c = this.Add("c");
        AppShellViewModel shell = this.CreateShell(gated: true);
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);
            _ = Assert.Single(shell.Servers);

            await AcceptAsync(shell).ConfigureAwait(true);
            Assert.Equal([a.ScopeKey, b.ScopeKey], shell.Servers.Select(static server => server.ScopeKey));
            await AcceptAsync(shell).ConfigureAwait(true);

            Assert.Equal(3, shell.Servers.Count);
            Assert.False(shell.PrivacyNotice.IsBlocking);
            Assert.Equal(a.ScopeKey, shell.ActiveWorkspace?.Account.ScopeKey);
            Assert.Equal(0, c.Probe.Disposals);
        }

        Assert.All(_stored, static account => account.AssertDisposedOnceAndNotSignedOut());
    }

    [SingleThreadTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnAccountThatNeedsAPassword_WaitsWhileTheScreenIsCovered(bool isLocked)
    {
        _ = this.Add("a");
        Stored b = this.Add("b").RequirePassword().Hold();
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            Task restore = shell.RestoreLastSessionAsync();
            await b.Asked.WaitAsync(s_signalWait).ConfigureAwait(true);
            if (isLocked)
            {
                shell.IsWorkspaceLocked = true;
            }
            else
            {
                shell.ShowAddServerCommand.Execute(null);
            }

            b.Answer();
            await restore.WaitAsync(s_signalWait).ConfigureAwait(true);
            Assert.False(shell.RequiredPassword.IsBlocking);

            if (isLocked)
            {
                shell.UnlockWorkspace();
            }
            else
            {
                shell.ChooseServer.CancelCommand.Execute(null);
            }

            Assert.True(shell.RequiredPassword.IsBlocking);
        }

        Assert.All(_stored, static account => account.AssertDisposedOnceAndNotSignedOut());
    }

    [SingleThreadFact]
    public async Task TheFirstAccountHeldForItsNotice_IsNotReplacedByTheOthers()
    {
        Stored a = this.Add("a");
        Stored b = this.Add("b").RequirePassword();
        Stored c = this.Add("c").Acknowledged(_acks);
        AppShellViewModel shell = this.CreateShell(gated: true);
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);

            Assert.True(shell.PrivacyNotice.IsBlocking);
            Assert.False(shell.RequiredPassword.IsBlocking);
            Assert.Null(shell.ActiveWorkspace);
            Assert.Equal([c.ScopeKey], shell.Servers.Select(static server => server.ScopeKey));

            await AcceptAsync(shell).ConfigureAwait(true);

            Assert.Equal(a.ScopeKey, shell.ActiveWorkspace?.Account.ScopeKey);
            Assert.True(shell.RequiredPassword.IsBlocking);
            Assert.Equal(0, b.Probe.Disposals);
        }

        Assert.All(_stored, static account => account.AssertDisposedOnceAndNotSignedOut());
    }

    [SingleThreadFact]
    public async Task DecliningTheFirstAccountsNotice_LeavesTheOthersReachableBehindTheSignIn()
    {
        Stored a = this.Add("a");
        Stored b = this.Add("b").Acknowledged(_acks);
        await this.RememberAsync(a.ScopeKey).ConfigureAwait(true);
        AppShellViewModel shell = this.CreateShell(gated: true);
        await using (shell.ConfigureAwait(true))
        {
            await shell.Settings.LoadAsync().ConfigureAwait(true);
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);

            shell.PrivacyNotice.SignOutCommand.Execute(null);
            Assert.Equal(string.Empty, (await _preferences.LoadAsync().ConfigureAwait(true)).LastShownScopeKey);

            Assert.True(shell.IsShowingChooseServer);
            Assert.True(shell.ChooseServer.CanCancel);
            Assert.Equal(b.ScopeKey, shell.ActiveWorkspace?.Account.ScopeKey);
        }
    }

    [SingleThreadFact]
    public async Task ASignInToAStoredAccountMeanwhile_IsNotReplacedByItsStoredSession()
    {
        _ = this.Add("a");
        Stored b = this.Add("b").Hold();
        AppShellViewModel shell = this.CreateShell();
        ConnectedSessionProbe signedIn = Probe(b.ScopeKey);
        await using (shell.ConfigureAwait(true))
        {
            Task restore = shell.RestoreLastSessionAsync();
            await b.Asked.WaitAsync(s_signalWait).ConfigureAwait(true);
            await this.SignInAsync(shell, signedIn).ConfigureAwait(true);

            b.Answer();
            await restore.WaitAsync(s_signalWait).ConfigureAwait(true);

            Assert.Same(signedIn.Session, shell.ActiveWorkspace?.Session);
            Assert.Equal(1, b.Probe.Disposals);
            Assert.Equal(0, signedIn.Disposals);
        }
    }

    [SingleThreadFact]
    public async Task ASignInWhileAStoredAccountWaitsForItsPassword_DropsTheStoredSession()
    {
        _ = this.Add("a");
        Stored b = this.Add("b").RequirePassword();
        Stored c = this.Add("c").RequirePassword();
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);
            ConnectedSessionProbe signedIn = Probe(c.ScopeKey);
            _ = signedIn.Session.IsPasswordChangeRequired.Returns(true);

            await this.SignInAsync(shell, signedIn).ConfigureAwait(true);

            Assert.Equal(1, c.Probe.Disposals);
            Assert.Equal(0, signedIn.Disposals);
            Assert.Equal(0, b.Probe.Disposals);
        }
    }

    [SingleThreadFact]
    public async Task TheShownAccountsOwnPicture_IsLoadedWhenItsConnectionComesUp()
    {
        Stored a = this.Add("a");
        Stored b = this.Add("b");
        byte[] picture = [1, 2, 3];
        bool isConnected = false;
        _ = a.Probe.Session.GetMemberProfileAsync(default).ReturnsForAnyArgs(_ => Profile(isConnected, picture));
        _ = b.Probe.Session.GetMemberProfileAsync(default).ReturnsForAnyArgs(_ => Profile(isConnected, [9]));
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);
            Assert.Null(shell.ActiveAccountAvatarBytes);
            isConnected = true;

            // Another account's connection asks for nothing.
            b.Probe.ChangeState(WorkspaceConnectionState.Connected);
            _ = b.Probe.Session.DidNotReceiveWithAnyArgs().GetMemberProfileAsync(default);
            a.Probe.ChangeState(WorkspaceConnectionState.Connected);

            Assert.Equal(picture, shell.ActiveAccountAvatarBytes);
            a.Probe.ChangeState(WorkspaceConnectionState.Connected);
            _ = a.Probe.Session.ReceivedWithAnyArgs(2).GetMemberProfileAsync(default);
        }
    }

    private static Task<(OpStatus, MemberProfileModel?)> Profile(bool isConnected, byte[] picture)
        => Task.FromResult(isConnected
            ? (OpStatus.Ok, (MemberProfileModel?)new MemberProfileModel { MemberId = Guid.CreateVersion7(), DisplayName = "Tôi", AvatarBytes = picture })
            : (OpStatus.Unavailable, null));

    [SingleThreadFact]
    public async Task ASignInOfAWaitingAccount_ClosesItsStoredSessionAtOnce()
    {
        _ = this.Add("a");
        Stored b = this.Add("b").RequirePassword().Hold();
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            Task restore = shell.RestoreLastSessionAsync();
            await b.Asked.WaitAsync(s_signalWait).ConfigureAwait(true);
            shell.ShowAddServerCommand.Execute(null);
            b.Answer();
            await restore.WaitAsync(s_signalWait).ConfigureAwait(true);
            Assert.Equal(0, b.Probe.Disposals);
            ConnectedSessionProbe signedIn = Probe(b.ScopeKey);
            _ = signedIn.Session.IsPasswordChangeRequired.Returns(true);

            // Its own password screen stays up, so nothing else would come to close the stored one.
            await this.SignInAsync(shell, signedIn).ConfigureAwait(true);

            Assert.Equal(1, b.Probe.Disposals);
            Assert.Equal(0, signedIn.Disposals);
        }
    }

    [SingleThreadFact]
    public async Task ASignInElsewhere_SetsTheWaitingAccountAside_WithoutSigningItOut()
    {
        _ = this.Add("a");
        Stored b = this.Add("b").RequirePassword();
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);
            Assert.True(shell.RequiredPassword.IsBlocking);

            ConnectedSessionProbe signedIn = Probe("elsewhere");
            await this.SignInAsync(shell, signedIn).ConfigureAwait(true);

            Assert.Equal(0, b.Probe.Disposals);
            Assert.Equal("elsewhere", shell.ActiveWorkspace?.Account.ScopeKey);
            Assert.True(shell.RequiredPassword.IsBlocking);
            b.ChangePassword();
            Assert.Equal(3, shell.Servers.Count);
            Assert.Equal("elsewhere", shell.ActiveWorkspace?.Account.ScopeKey);
        }

        b.AssertDisposedOnceAndNotSignedOut();
    }

    [SingleThreadFact]
    public async Task ASignInElsewhere_ShowsItsOwnNotice_InPlaceOfTheWaitingAccounts()
    {
        _ = this.Add("a").Acknowledged(_acks);
        Stored b = this.Add("b");
        AppShellViewModel shell = this.CreateShell(gated: true);
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);
            Assert.True(shell.PrivacyNotice.IsBlocking);

            await this.SignInAsync(shell, Probe("elsewhere")).ConfigureAwait(true);
            await AcceptAsync(shell).ConfigureAwait(true);

            Assert.Equal("elsewhere", shell.ActiveWorkspace?.Account.ScopeKey);
            Assert.True(shell.PrivacyNotice.IsBlocking);
            Assert.Equal(0, b.Probe.Disposals);
        }

        b.AssertDisposedOnceAndNotSignedOut();
    }

    [SingleThreadFact]
    public async Task ASignInAndSignOutBeforeAnAccountIsRead_KeepItsStoredSessionAway()
    {
        _ = this.Add("a");
        Stored b = this.Add("b").Hold();
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            Task restore = shell.RestoreLastSessionAsync();
            await b.Asked.WaitAsync(s_signalWait).ConfigureAwait(true);
            await this.SignInAsync(shell, Probe(b.ScopeKey)).ConfigureAwait(true);
            await shell.SignOutActiveScopeCommand.ExecuteAsync(null).ConfigureAwait(true);

            b.Answer();
            await restore.WaitAsync(s_signalWait).ConfigureAwait(true);

            Assert.DoesNotContain(shell.Servers, item => item.ScopeKey == b.ScopeKey);
            Assert.Equal(1, b.Probe.Disposals);
        }
    }

    [SingleThreadTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASignInWhileTheFirstAccountLoads_KeepsTheScreen(bool signsOutAgain)
    {
        Stored a = this.Add("a");
        TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> load = new();
        TaskCompletionSource loading = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = a.Probe.Session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(_ =>
        {
            loading.SetResult();
            return load.Task;
        });
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            Task restore = shell.RestoreLastSessionAsync();
            await loading.Task.WaitAsync(s_signalWait).ConfigureAwait(true);
            await this.SignInAsync(shell, Probe("elsewhere")).ConfigureAwait(true);
            if (signsOutAgain)
            {
                await shell.SignOutActiveScopeCommand.ExecuteAsync(null).ConfigureAwait(true);
            }

            load.SetResult([]);
            await restore.WaitAsync(s_signalWait).ConfigureAwait(true);

            // Signing out switches to the other account as it always does.
            Assert.False(shell.IsShowingChooseServer);
            Assert.Equal(signsOutAgain ? a.ScopeKey : "elsewhere", shell.ActiveWorkspace?.Account.ScopeKey);
        }
    }

    [SingleThreadFact]
    public async Task ANoticeOverTheShownAccount_KeepsTheWaitingOnesBack()
    {
        Stored a = this.Add("a").Acknowledged(_acks);
        Stored b = this.Add("b").RequirePassword().Hold();
        AppShellViewModel shell = this.CreateShell(gated: true);
        await using (shell.ConfigureAwait(true))
        {
            Task restore = shell.RestoreLastSessionAsync();
            await b.Asked.WaitAsync(s_signalWait).ConfigureAwait(true);
            shell.PrivacyNotice.ShowChecking(a.ScopeKey);

            b.Answer();
            await restore.WaitAsync(s_signalWait).ConfigureAwait(true);
            Assert.False(shell.RequiredPassword.IsBlocking);

            shell.PrivacyNotice.Dismiss(a.ScopeKey);

            Assert.True(shell.RequiredPassword.IsBlocking);
        }
    }

    [SingleThreadFact]
    public async Task AHeldAccountTheServerEnds_MakesWayForTheNextOne()
    {
        _ = this.Add("a");
        Stored b = this.Add("b").RequirePassword();
        Stored c = this.Add("c").RequirePassword();
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);

            b.Probe.EndSession();

            Assert.True(shell.RequiredPassword.IsBlocking);
            c.ChangePassword();
            Assert.Contains(shell.Servers, item => item.ScopeKey == c.ScopeKey);
        }
    }

    [SingleThreadFact]
    public async Task AnAccountTheServerEnds_LosesItsChoiceOfCustomerView()
    {
        Stored a = this.Add("a");
        Stored b = this.Add("b");
        await _preferences.SaveAsync(new UserPreferences
        {
            CustomerViewChoices = new Dictionary<string, CustomerViewChoice>
            {
                [a.ScopeKey] = new() { Board = true },
                [b.ScopeKey] = new() { Board = false },
            },
        }).ConfigureAwait(true);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.Settings.LoadAsync().ConfigureAwait(true);
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);

            b.Probe.EndSession();

            Assert.Equal([a.ScopeKey], shell.Settings.ToPreferences().CustomerViewChoices.Keys);
        }
    }

    [SingleThreadFact]
    public async Task RestoringTheAccountTheFileNames_BeforeTheLoad_WritesNothing()
    {
        Stored a = this.Add("a");
        await this.RememberAsync(a.ScopeKey).ConfigureAwait(true);

        // A first run leaves the file as this account writes it.
        AppShellViewModel first = this.CreateShell();
        await using (first.ConfigureAwait(true))
        {
            await first.Settings.LoadAsync().ConfigureAwait(true);
            await first.RestoreLastSessionAsync().ConfigureAwait(true);
        }

        int saves = _preferences.Saves;
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);
            Assert.NotNull(shell.ActiveWorkspace);

            await shell.Settings.LoadAsync().ConfigureAwait(true);

            Assert.Equal(saves, _preferences.Saves);
        }
    }

    [SingleThreadFact]
    public async Task SigningOutAfterARestart_ForgetsTheRememberedAccount()
    {
        _ = this.Add("a");
        Stored b = this.Add("b");
        await this.RememberAsync(b.ScopeKey).ConfigureAwait(true);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.Settings.LoadAsync().ConfigureAwait(true);
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);

            await shell.SignOutActiveScopeCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal(string.Empty, (await _preferences.LoadAsync().ConfigureAwait(true)).LastShownScopeKey);
        }
    }

    [SingleThreadFact]
    public async Task ASignInElsewhereWhileRestoring_KeepsTheScreen()
    {
        Stored a = this.Add("a").Hold();
        Stored b = this.Add("b");
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            Task restore = shell.RestoreLastSessionAsync();
            await a.Asked.WaitAsync(s_signalWait).ConfigureAwait(true);
            await this.SignInAsync(shell, Probe("elsewhere")).ConfigureAwait(true);

            a.Answer();
            await restore.WaitAsync(s_signalWait).ConfigureAwait(true);

            Assert.Equal("elsewhere", shell.ActiveWorkspace?.Account.ScopeKey);
            Assert.Equal(3, shell.Servers.Count);
            Assert.Contains(shell.Servers, item => item.ScopeKey == b.ScopeKey);
        }
    }

    [SingleThreadFact]
    public async Task SigningOutOfTheShownAccount_DoesNotStopTheOthers()
    {
        Stored a = this.Add("a");
        Stored b = this.Add("b").Hold();
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            Task restore = shell.RestoreLastSessionAsync();
            await b.Asked.WaitAsync(s_signalWait).ConfigureAwait(true);
            await shell.SignOutActiveScopeCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.True(shell.IsShowingChooseServer);

            b.Answer();
            await restore.WaitAsync(s_signalWait).ConfigureAwait(true);

            Assert.True(shell.IsShowingChooseServer);
            Assert.True(shell.ChooseServer.CanCancel);
            Assert.Equal(b.ScopeKey, shell.ActiveWorkspace?.Account.ScopeKey);
            Assert.Equal([b.ScopeKey], shell.Servers.Select(static server => server.ScopeKey));
            Assert.Equal(1, a.Probe.Disposals);
        }
    }

    [SingleThreadTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnAccountThatCannotBeRestored_DoesNotStopTheNextOne(bool throws)
    {
        Stored a = this.Add("a");
        Stored b = this.Add("b");
        Stored c = this.Add("c");
        b.Fail(throws);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);

            Assert.Equal([a.ScopeKey, c.ScopeKey], shell.Servers.Select(static server => server.ScopeKey));
        }
    }

    [SingleThreadFact]
    public async Task AnAccountWhoseLoadThrows_DoesNotStopTheNextOne()
    {
        Stored a = this.Add("a");
        Stored b = this.Add("b");
        Stored c = this.Add("c");
        _ = b.Probe.Session.LoadRoomsAsync(Arg.Any<CancellationToken>())
            .Returns<Task<IReadOnlyList<ConversationRoomItem>>>(static _ => throw new InvalidOperationException("The cache is unreadable."));
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);

            Assert.Equal([a.ScopeKey, c.ScopeKey], shell.Servers.Select(static server => server.ScopeKey));
            Assert.Equal(1, b.Probe.Disposals);
        }
    }

    [SingleThreadTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenTheFirstCannotBeRestored_TheNextOneThatCanTakesTheScreen(bool throws)
    {
        Stored a = this.Add("a");
        Stored b = this.Add("b").RequirePassword();
        Stored c = this.Add("c");
        a.Fail(throws);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);

            Assert.Equal(c.ScopeKey, shell.ActiveWorkspace?.Account.ScopeKey);
            Assert.False(shell.IsShowingChooseServer);
            Assert.True(shell.RequiredPassword.IsBlocking);
            Assert.Equal(0, b.Probe.Disposals);
        }
    }

    [SingleThreadFact]
    public async Task WhenOnlyAccountsThatNeedAPasswordAreLeft_TheyStillCome()
    {
        Stored a = this.Add("a");
        Stored b = this.Add("b").RequirePassword();
        a.Fail(throws: false);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);
            Assert.True(shell.RequiredPassword.IsBlocking);

            b.ChangePassword();

            Assert.Equal(b.ScopeKey, shell.ActiveWorkspace?.Account.ScopeKey);
            Assert.False(shell.IsShowingChooseServer);
        }
    }

    [SingleThreadFact]
    public async Task AWaitingAccountTheServerEnded_IsNamedAndReleased()
    {
        _ = this.Add("a").Acknowledged(_acks);
        _ = this.Add("b");
        Stored c = this.Add("c");
        AppShellViewModel shell = this.CreateShell(gated: true);
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);
            _ = ((ISessionConnectionWorkspaceSession)c.Probe.Session).ConnectionState.Returns(WorkspaceConnectionState.SignedOut);

            await AcceptAsync(shell).ConfigureAwait(true);

            Assert.False(shell.PrivacyNotice.IsBlocking);
            Assert.Equal(1, c.Probe.Disposals);
            Assert.True(shell.Toast.IsVisible);
            Assert.Contains("c-organization", shell.Toast.Title + shell.Toast.Subtitle, StringComparison.Ordinal);
        }
    }

    [SingleThreadFact]
    public async Task APushForAnAccountThatComesLater_WaitsOnlyForTheFirst_AndIsServedByIt()
    {
        _ = this.Add("a");
        Stored b = this.Add("b", organizationId: Guid.Parse("01930000-0000-7000-8000-00000000000b")).Hold();
        Guid room = b.AddRoom(unread: 0, mentions: 0);
        ISessionRestoreGateway? gateway = null;
        AppShellViewModel shell = this.CreateShell(created: restore => gateway = restore);
        await using (shell.ConfigureAwait(true))
        {
            Task restore = shell.RestoreLastSessionAsync();
            await b.Asked.WaitAsync(s_signalWait).ConfigureAwait(true);
            await shell.OpenPushTargetAsync(new RoomPushTarget(b.OrganizationId, room)).ConfigureAwait(true);
            _ = await gateway!.Received(1).RestoreSessionAsync(b.OrganizationId, Arg.Any<CancellationToken>()).ConfigureAwait(true);

            b.Answer();
            await restore.WaitAsync(s_signalWait).ConfigureAwait(true);

            Assert.Equal(b.ScopeKey, shell.ActiveWorkspace?.Account.ScopeKey);
            Assert.Equal(room, shell.ActiveWorkspace?.Room.ActiveRoomId);
            Assert.Equal(b.ScopeKey, (await _preferences.LoadAsync().ConfigureAwait(true)).LastShownScopeKey);
        }
    }

    [SingleThreadTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DisposalInTheMiddle_ReleasesEverySessionOnce_AndSignsNothingOut(bool isLoading)
    {
        _ = this.Add("a");
        _ = this.Add("b").RequirePassword();
        _ = this.Add("c").RequirePassword();
        Stored d = this.Add("d");
        Stored e = this.Add("e");
        TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> load = new();
        TaskCompletionSource loading = new(TaskCreationOptions.RunContinuationsAsynchronously);
        if (isLoading)
        {
            _ = d.Probe.Session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(_ =>
            {
                loading.SetResult();
                return load.Task;
            });
        }
        else
        {
            _ = d.Hold();
        }

        AppShellViewModel shell = this.CreateShell();
        Task restore = shell.RestoreLastSessionAsync();
        await (isLoading ? loading.Task : d.Asked).WaitAsync(s_signalWait).ConfigureAwait(true);

        await shell.DisposeAsync().ConfigureAwait(true);
        d.Answer();
        load.SetResult([]);
        await restore.WaitAsync(s_signalWait).ConfigureAwait(true);

        Assert.All(_stored.Where(account => account != e), static account => account.AssertDisposedOnceAndNotSignedOut());
        Assert.Equal(0, e.Restores);
    }

    [SingleThreadTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DisposalWhileAGatedAccountIsRead_ReleasesItOnce(bool needsPassword)
    {
        _ = this.Add("a").Acknowledged(_acks);
        Stored b = this.Add("b").Hold();
        if (needsPassword)
        {
            _ = b.RequirePassword();
        }

        AppShellViewModel shell = this.CreateShell(gated: true);
        Task restore = shell.RestoreLastSessionAsync();
        await b.Asked.WaitAsync(s_signalWait).ConfigureAwait(true);

        await shell.DisposeAsync().ConfigureAwait(true);
        b.Answer();
        await restore.WaitAsync(s_signalWait).ConfigureAwait(true);

        b.AssertDisposedOnceAndNotSignedOut();
    }

    [SingleThreadFact]
    public async Task ASignInWhileAGatedAccountIsRead_ClosesTheStoredSessionAtOnce()
    {
        _ = this.Add("a");
        Stored b = this.Add("b").RequirePassword().Hold();
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            Task restore = shell.RestoreLastSessionAsync();
            await b.Asked.WaitAsync(s_signalWait).ConfigureAwait(true);
            ConnectedSessionProbe signedIn = Probe(b.ScopeKey);
            _ = signedIn.Session.IsPasswordChangeRequired.Returns(true);
            await this.SignInAsync(shell, signedIn).ConfigureAwait(true);

            b.Answer();
            await restore.WaitAsync(s_signalWait).ConfigureAwait(true);

            Assert.Equal(1, b.Probe.Disposals);
            Assert.Equal(0, signedIn.Disposals);
        }
    }

    [SingleThreadTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AHeldAccount_IsNotReplacedByOneThatCameToNeedAGateDuringItsRead(bool needsPassword)
    {
        Stored a = this.Add("a");
        Stored b = this.Add("b").Acknowledged(_acks);
        TaskCompletionSource<PrivacyAckRecord?> read = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int reads = 0;
        _ackReads.Add(b.ScopeKey, () =>
        {
            if (++reads == 1)
            {
                _ = asked.TrySetResult();
                return read.Task;
            }

            return Task.FromResult<PrivacyAckRecord?>(null);
        });
        AppShellViewModel shell = this.CreateShell(gated: true);
        await using (shell.ConfigureAwait(true))
        {
            Task restore = shell.RestoreLastSessionAsync();
            await asked.Task.WaitAsync(s_signalWait).ConfigureAwait(true);
            if (needsPassword)
            {
                _ = b.RequirePassword();
            }

            read.SetResult(new PrivacyAckRecord(PrivacyNoticeContent.CurrentVersion, 1));
            await restore.WaitAsync(s_signalWait).ConfigureAwait(true);

            Assert.Equal(0, a.Probe.Disposals);
            Assert.Equal(0, b.Probe.Disposals);
            _ = ((ISessionConnectionWorkspaceSession)a.Probe.Session).DidNotReceive().SignOutAsync(Arg.Any<CancellationToken>());
            await AcceptAsync(shell).ConfigureAwait(true);
            Assert.Equal(needsPassword, shell.RequiredPassword.IsBlocking);
            Assert.Equal(!needsPassword, shell.PrivacyNotice.IsBlocking);
        }

        a.AssertDisposedOnceAndNotSignedOut();
        b.AssertDisposedOnceAndNotSignedOut();
    }

    [SingleThreadFact]
    public async Task APasswordChangeThatLeadsToANotice_DoesNotReplaceTheAccountHeldMeanwhile()
    {
        // With an account on screen, the next waiting one is served as soon as a password screen goes.
        _ = this.Add("shown").Acknowledged(_acks);
        Stored a = this.Add("a").RequirePassword();
        Stored b = this.Add("b").RequirePassword();
        AppShellViewModel shell = this.CreateShell(gated: true);
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);

            a.ChangePassword();

            _ = ((ISessionConnectionWorkspaceSession)b.Probe.Session).DidNotReceive().SignOutAsync(Arg.Any<CancellationToken>());
            Assert.Equal(0, a.Probe.Disposals);
            Assert.Equal(0, b.Probe.Disposals);
            Assert.True(shell.RequiredPassword.IsBlocking);
        }

        a.AssertDisposedOnceAndNotSignedOut();
        b.AssertDisposedOnceAndNotSignedOut();
    }

    [SingleThreadFact]
    public async Task AnAcknowledgementThatCannotBeRead_ReleasesTheSessionOnce()
    {
        _ = this.Add("a").Acknowledged(_acks);
        Stored b = this.Add("b");
        _ackReads.Add(b.ScopeKey, static () => throw new InvalidOperationException("The file is unreadable."));
        AppShellViewModel shell = this.CreateShell(gated: true);
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);

            Assert.Equal(1, b.Probe.Disposals);
        }

        b.AssertDisposedOnceAndNotSignedOut();
    }

    [SingleThreadFact]
    public async Task AGatedAccount_ComesOnlyAfterEveryOtherOne()
    {
        _ = this.Add("a");
        Stored b = this.Add("b").RequirePassword();
        Stored c = this.Add("c").Hold();
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            Task restore = shell.RestoreLastSessionAsync();
            await c.Asked.WaitAsync(s_signalWait).ConfigureAwait(true);

            shell.ShowAddServerCommand.Execute(null);
            shell.ChooseServer.CancelCommand.Execute(null);
            Assert.False(shell.RequiredPassword.IsBlocking);

            c.Answer();
            await restore.WaitAsync(s_signalWait).ConfigureAwait(true);
            Assert.True(shell.RequiredPassword.IsBlocking);
            Assert.Equal(0, b.Probe.Disposals);
        }
    }

    [SingleThreadTheory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Declining_WithNothingBehindIt_ServesTheNextWaitingAccountAtOnce(int count)
    {
        for (int i = 0; i < count; i++)
        {
            _ = this.Add("account" + i).RequirePassword();
        }

        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);

            for (int i = 1; i < count; i++)
            {
                shell.RequiredPassword.SignOutCommand.Execute(null);

                Assert.True(shell.IsShowingChooseServer);
                Assert.True(shell.RequiredPassword.IsBlocking);
                Assert.Equal(1, _stored[i - 1].Probe.Disposals);
                Assert.Equal(0, _stored[i].Probe.Disposals);
            }

            _stored[^1].ChangePassword();

            Assert.Equal(_stored[^1].ScopeKey, Assert.Single(shell.Servers).ScopeKey);
        }
    }

    [SingleThreadFact]
    public async Task SigningOutTheShownAccount_WithNothingBehindIt_ServesTheWaitingOneAtOnce()
    {
        _ = this.Add("a");
        Stored b = this.Add("b").RequirePassword().Hold();
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            Task restore = shell.RestoreLastSessionAsync();
            await b.Asked.WaitAsync(s_signalWait).ConfigureAwait(true);
            shell.ShowAddServerCommand.Execute(null);
            b.Answer();
            await restore.WaitAsync(s_signalWait).ConfigureAwait(true);
            Assert.False(shell.RequiredPassword.IsBlocking);

            await shell.SignOutActiveScopeCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.True(shell.RequiredPassword.IsBlocking);
        }
    }

    [SingleThreadTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SigningOutOnTheNoticeOfTheShownAccount_ServesTheWaitingOneAtOnce(bool needsPassword)
    {
        Stored a = this.Add("a").Acknowledged(_acks);
        Stored b = this.Add("b").Hold();
        if (needsPassword)
        {
            _ = b.RequirePassword();
        }

        AppShellViewModel shell = this.CreateShell(gated: true);
        await using (shell.ConfigureAwait(true))
        {
            Task restore = shell.RestoreLastSessionAsync();
            await b.Asked.WaitAsync(s_signalWait).ConfigureAwait(true);
            shell.PrivacyNotice.ShowChecking(a.ScopeKey);
            b.Answer();
            await restore.WaitAsync(s_signalWait).ConfigureAwait(true);

            shell.PrivacyNotice.SignOutCommand.Execute(null);

            Assert.Equal(needsPassword, shell.RequiredPassword.IsBlocking);
            Assert.Equal(!needsPassword, shell.PrivacyNotice.IsBlocking);
        }
    }

    [SingleThreadFact]
    public async Task Declining_WithAnAccountBehindTheSignInScreen_LeavesTheWaitingOnesWaiting()
    {
        _ = this.Add("a").RequirePassword();
        _ = this.Add("b");
        _ = this.Add("c").RequirePassword();
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);

            shell.RequiredPassword.SignOutCommand.Execute(null);

            Assert.True(shell.IsShowingChooseServer);
            Assert.False(shell.RequiredPassword.IsBlocking);
        }
    }

    [SingleThreadFact]
    public async Task Declining_PassesOverAWaitingAccountTheServerEnded()
    {
        _ = this.Add("a").RequirePassword();
        Stored b = this.Add("b").RequirePassword();
        Stored c = this.Add("c").RequirePassword();
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);
            _ = ((ISessionConnectionWorkspaceSession)b.Probe.Session).ConnectionState.Returns(WorkspaceConnectionState.SignedOut);

            shell.RequiredPassword.SignOutCommand.Execute(null);

            Assert.True(shell.RequiredPassword.IsBlocking);
            Assert.Equal(1, b.Probe.Disposals);
            Assert.Equal(0, c.Probe.Disposals);
        }
    }

    [SingleThreadFact]
    public async Task TheAccountPutBehindTheSignInScreen_IsTheOneTheShellNames()
    {
        _ = this.Add("a");
        Stored b = this.Add("b").Hold();
        byte[] picture = [4, 5];
        _ = b.Probe.Session.GetMemberProfileAsync(default).ReturnsForAnyArgs(_ => Profile(isConnected: true, picture));
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            Task restore = shell.RestoreLastSessionAsync();
            await b.Asked.WaitAsync(s_signalWait).ConfigureAwait(true);
            await shell.SignOutActiveScopeCommand.ExecuteAsync(null).ConfigureAwait(true);

            b.Answer();
            await restore.WaitAsync(s_signalWait).ConfigureAwait(true);

            Assert.True(shell.IsShowingChooseServer);
            Assert.Equal(b.ScopeKey, shell.ActiveWorkspace?.Account.ScopeKey);
            Assert.Equal("b-organization", shell.Settings.OrganizationName);
            Assert.Equal(picture, shell.ActiveAccountAvatarBytes);
            Assert.True(Assert.Single(shell.Servers).IsSelected);
        }
    }

    [SingleThreadFact]
    public async Task AnAccountAPushTookAndGaveUp_StillComesBack()
    {
        Stored a = this.Add("a").Hold();
        Guid organization = Guid.Parse("01930000-0000-7000-8000-00000000000b");
        Stored b = this.Add("b", organization);
        b.Fail(throws: false);
        ConnectedSessionProbe pushed = new(b.ScopeKey, WorkspaceConnectionState.Connected, organizationId: organization);
        TaskCompletionSource<IWorkspaceSession?> push = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        AppShellViewModel shell = this.CreateShell(created: restore =>
            _ = restore.RestoreSessionAsync(organization, Arg.Any<CancellationToken>()).Returns(call =>
            {
                _ = asked.TrySetResult();
                return push.Task;
            }));
        await using (shell.ConfigureAwait(true))
        {
            Task restore = shell.RestoreLastSessionAsync();
            await shell.OpenPushTargetAsync(new RoomPushTarget(organization, Guid.CreateVersion7())).ConfigureAwait(true);
            a.Answer();
            await asked.Task.WaitAsync(s_signalWait).ConfigureAwait(true);
            await b.Asked.WaitAsync(s_signalWait).ConfigureAwait(true);

            // The push holds the account's one session, so the start-up restore got nothing; a sign-out then drops the push.
            await shell.SignOutActiveScopeCommand.ExecuteAsync(null).ConfigureAwait(true);
            b.Recover();
            push.SetResult(pushed.Session);
            await restore.WaitAsync(s_signalWait).ConfigureAwait(true);

            Assert.Equal(1, pushed.Disposals);
            Assert.Equal(b.ScopeKey, Assert.Single(shell.Servers).ScopeKey);
        }
    }

    private static async Task AcceptAsync(AppShellViewModel shell)
    {
        Assert.Equal(PrivacyNoticeGateState.Required, shell.PrivacyNotice.State);
        shell.PrivacyNotice.IsAcceptChecked = true;
        await shell.PrivacyNotice.AcceptCommand.ExecuteAsync(null).ConfigureAwait(true);
    }

    private static ConnectedSessionProbe Probe(string scopeKey)
        => new(scopeKey, WorkspaceConnectionState.Connected);

    private Stored Add(string name, Guid? organizationId = null)
    {
        Stored stored = new(name, organizationId ?? Guid.Parse("01930000-0000-7000-8000-000000000001"));
        _stored.Add(stored);
        return stored;
    }

    private Task RememberAsync(string scopeKey) => _preferences.SaveAsync(new UserPreferences { LastShownScopeKey = scopeKey });

    private async Task SignInAsync(AppShellViewModel shell, ConnectedSessionProbe probe)
    {
        _signIns.Enqueue(probe.Session);
        shell.ChooseServer.ServerUrlInput = "chat.example.test";
        await shell.ChooseServer.ProbeServerCommand.ExecuteAsync(null).ConfigureAwait(true);
        shell.ChooseServer.OrganizationSlugInput = "organization";
        shell.ChooseServer.EmailInput = "member@example.test";
        shell.ChooseServer.PasswordInput = "pw";
        await shell.ChooseServer.SignInPasswordCommand.ExecuteAsync(null).ConfigureAwait(true);
    }

    private AppShellViewModel CreateShell(bool gated = false, Action<ISessionRestoreGateway>? created = null)
    {
        PinnedServerEndpoint server = new()
        {
            HostKey = "chat.example.test:443",
            WebSocketUrl = "wss://chat.example.test/ws/",
            ServerPublicKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
        };
        IServerConnectionGateway gateway = Substitute.For<IServerConnectionGateway, ISessionRestoreGateway>();
        _ = gateway.ProbeServerAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ServerConnectionOutcome(true, ServerProbeStatus.TrustedPinned, server, null)));
        _ = gateway.SignInWithPasswordAsync(server, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(new PasswordSignInOutcome(true, IdentityAuthFailure.None, _signIns.Dequeue())));
        ISessionRestoreGateway restore = (ISessionRestoreGateway)gateway;
        _ = restore.ListStoredAccountsAsync(Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult<IReadOnlyList<string>>([.. _stored.Select(static account => account.ScopeKey)]));
        _ = restore.RestoreAccountAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => StoredAccounts.AsRestore(_stored.Single(account => account.ScopeKey == call.Arg<string>()).RestoreAsync()));
        created?.Invoke(restore);

        IPrivacyNoticeClient client = Substitute.For<IPrivacyNoticeClient>();
        _ = client.GetStatusAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<PrivacyNoticeStatus?>(new PrivacyNoticeStatus(PrivacyNoticeContent.CurrentVersion, 0)));
        _ = client.AcknowledgeAsync(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
        AppShellViewModel shell = new(
            new SingleThreadUIDispatcher(),
            gateway,
            new LocalizationService(),
            _preferences,
            new FakeStorageUsageService(_time),
            new FakeStartupRegistrationService(),
            new FakeNotificationSoundPlayer(),
            new FakeScreenCaptureService(),
            new FakeClipboardService(),
            new FakeFilePickerService(),
            _time,
            privacyAckStore: gated ? new HookedAcks(_acks, _ackReads) : null,
            privacyNoticeClients: gated ? new PrivacyNoticeGateViewModelTests.Source(client) : null);
        shell.SetCompactLayout(true);

        // As the app does at a start: nothing is saved before the stored preferences are loaded.
        _ = shell.Settings.LoadAsync();
        return shell;
    }

    // The device's acknowledgements, with a way to hold or break the read of one account.
    private sealed class HookedAcks(IPrivacyAckStore stored, Dictionary<string, Func<Task<PrivacyAckRecord?>>> reads) : IPrivacyAckStore
    {
        public Task<PrivacyAckRecord?> GetAsync(string scopeKey, CancellationToken ct = default)
            => reads.TryGetValue(scopeKey, out Func<Task<PrivacyAckRecord?>>? read) ? read() : stored.GetAsync(scopeKey, ct);

        public Task SaveAsync(string scopeKey, PrivacyAckRecord record, CancellationToken ct = default)
            => stored.SaveAsync(scopeKey, record, ct);
    }

    /// <summary>One stored account and what restoring it gives.</summary>
    private sealed class Stored
    {
        private readonly List<ConversationRoomItem> _rooms = [];
        private readonly TaskCompletionSource _asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private TaskCompletionSource<IWorkspaceSession?>? _held;
        private bool? _throws;
        private bool _passwordRequired;

        public Stored(string name, Guid organizationId)
        {
            this.ScopeKey = "scope-" + name;
            this.OrganizationId = organizationId;
            this.Probe = new ConnectedSessionProbe(
                this.ScopeKey, WorkspaceConnectionState.Connected, organizationId: organizationId, organization: name + "-organization");
            _ = this.Probe.Session.Account.Returns(this.Probe.Session.Account with { Email = name + "@example.test" });
            _ = this.Probe.Session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(_ => this.Rooms());
            _ = this.Probe.Session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(_ => this.Rooms());
            _ = this.Probe.Session.IsPasswordChangeRequired.Returns(_ => _passwordRequired);
        }

        public string ScopeKey { get; }

        public Guid OrganizationId { get; }

        public ConnectedSessionProbe Probe { get; }

        public int Restores { get; private set; }

        /// <summary>Completes when the restore of this account is asked for.</summary>
        public Task Asked => _asked.Task;

        public Stored Hold()
        {
            _held = new TaskCompletionSource<IWorkspaceSession?>(TaskCreationOptions.RunContinuationsAsynchronously);
            return this;
        }

        public void Answer() => _held?.TrySetResult(this.Probe.Session);

        public void Fail(bool throws) => _throws = throws;

        public void Recover() => _throws = null;

        public Stored RequirePassword()
        {
            _passwordRequired = true;
            return this;
        }

        public void ChangePassword()
        {
            _passwordRequired = false;
            this.Probe.Session.PasswordChangeRequirementEnded += Raise.Event<Action>();
        }

        public Stored Acknowledged(PrivacyNoticeGateViewModelTests.MemoryAckStore store)
        {
            _ = store.SaveAsync(this.ScopeKey, new PrivacyAckRecord(PrivacyNoticeContent.CurrentVersion, 1));
            return this;
        }

        public Guid AddRoom(int unread, int mentions)
        {
            ConversationRoomItem room = new()
            {
                RoomId = Guid.CreateVersion7(),
                Section = WorkspaceSection.InternalChat,
                Kind = ConversationKind.PublicChannel,
                Title = "kênh",
                UnreadCount = unread,
                MentionCount = mentions,
                LastSeq = 5,
            };
            _rooms.Add(room);
            return room.RoomId;
        }

        public Task<IWorkspaceSession?> RestoreAsync()
        {
            this.Restores++;
            _ = _asked.TrySetResult();
            return _throws switch
            {
                true => Task.FromException<IWorkspaceSession?>(new InvalidOperationException("The entry cannot be restored.")),
                false => Task.FromResult<IWorkspaceSession?>(null),
                null => _held?.Task ?? Task.FromResult<IWorkspaceSession?>(this.Probe.Session),
            };
        }

        public void AssertDisposedOnceAndNotSignedOut()
        {
            Assert.True(this.Probe.Disposals == 1, this.ScopeKey + " " + this.Probe.Disposals);
            _ = ((ISessionConnectionWorkspaceSession)this.Probe.Session).DidNotReceive().SignOutAsync(Arg.Any<CancellationToken>());
        }

        private Task<IReadOnlyList<ConversationRoomItem>> Rooms()
            => Task.FromResult<IReadOnlyList<ConversationRoomItem>>([.. _rooms]);
    }
}

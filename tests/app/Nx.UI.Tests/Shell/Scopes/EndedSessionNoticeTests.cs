// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common.Server;
using Nx.Contracts.Identity.Sessions;
using Nx.UI.Components.Views.Shell;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.SignIn.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Scenes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Xunit;

namespace Nx.UI.Tests.Shell.Scopes;

/// <summary>The app names every organization whose session the server ended while another account stays signed in.</summary>
[Collection("Headless")]
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class EndedSessionNoticeTests
{
    /// <summary>What a held probe answers.</summary>
    public enum Probe
    {
        Pinned,
        AsksForTrust,
        Fails,
    }

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero));
    private readonly INotificationSoundPlayer _sound = Substitute.For<INotificationSoundPlayer>();
    private readonly IServerConnectionGateway _gateway = Substitute.For<IServerConnectionGateway>();
    private readonly DesktopAccount _alpha = Account("scope-alpha", "Alpha", 1);
    private readonly DesktopAccount _beta = Account("scope-beta", "Beta", 2);
    private readonly DesktopAccount _gamma = Account("scope-gamma", "Gamma", 3);

    [Fact]
    public async Task TheShownAccountEnds_TheOtherIsShown_AndTheNoticeNamesOnlyTheOrganization()
    {
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await AttachAsync(shell, _beta, _alpha).ConfigureAwait(true);

            End(_alpha.Session);

            Assert.Equal("scope-beta", shell.ActiveWorkspace?.Account.ScopeKey);
            AssertNotice(shell, "Alpha");
            Assert.DoesNotContain("example", shell.Toast.Title + shell.Toast.Subtitle, StringComparison.Ordinal);
            _sound.DidNotReceive().PlayNotificationSound();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheNoticeOfTheShownAccount_StaysWhenSomethingArrives(bool reminder)
    {
        ConversationRoomItem room = _beta.AddRoom("một");
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await AttachAsync(shell, _beta, _alpha).ConfigureAwait(true);
            End(_alpha.Session);

            // Behind Settings, where the room is not read.
            shell.Settings.IsOpen = true;
            _beta.Receive(room, _time.GetUtcNow(), isDueReminder: reminder);

            AssertNotice(shell, "Alpha");
            _sound.Received(1).PlayNotificationSound();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABackgroundAccountEnds_ItIsNamed_AndGivesWayLikeAnyToast(bool reminder)
    {
        ConversationRoomItem room = _alpha.AddRoom("một");
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await AttachAsync(shell, _beta, _alpha).ConfigureAwait(true);
            shell.Settings.IsOpen = true;

            End(_beta.Session);

            Assert.Equal("scope-alpha", shell.ActiveWorkspace?.Account.ScopeKey);
            Assert.True(shell.Settings.IsOpen);
            AssertNotice(shell, "Beta");

            _alpha.Receive(room, _time.GetUtcNow(), isDueReminder: reminder);

            Assert.False(shell.Toast.IsStandingNotice);
            shell.Toast.Dismiss();
            Assert.False(shell.Toast.IsVisible);
        }
    }

    [Fact]
    public async Task SettingsOfTheShownAccount_DoNotStayOverTheNextOne()
    {
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await AttachAsync(shell, _beta, _alpha).ConfigureAwait(true);
            shell.Settings.OpenAt(SettingsSection.AccountSecurity);
            shell.Settings.Password.CurrentPasswordInput = "typed-for-alpha";

            End(_alpha.Session);

            Assert.False(shell.Settings.IsOpen);
            Assert.Equal(string.Empty, shell.Settings.Password.CurrentPasswordInput);
        }
    }

    [Fact]
    public async Task AccountsThatEndOneAfterAnother_AreAllNamed_AlsoTheLast()
    {
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await AttachAsync(shell, _gamma, _beta, _alpha).ConfigureAwait(true);

            End(_alpha.Session);
            End(_gamma.Session);
            End(_beta.Session);

            Assert.Null(shell.ActiveWorkspace);
            Assert.True(shell.IsShowingChooseServer);
            AssertNotice(shell, "Alpha, Gamma, Beta");
        }
    }

    [Fact]
    public async Task AnAccountThatEndsWhileAnotherStillCloses_IsNamedToo()
    {
        TaskCompletionSource closing = new(TaskCreationOptions.RunContinuationsAsynchronously);
#pragma warning disable CA2012 // NSubstitute only; each call hands out its own ValueTask.
        _ = _alpha.Session.DisposeAsync().Returns(_ => new ValueTask(closing.Task));
#pragma warning restore CA2012
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await AttachAsync(shell, _beta, _alpha).ConfigureAwait(true);

            End(_alpha.Session);
            End(_beta.Session);
            await Until(shell, () => shell.Toast.IsStandingNotice).ConfigureAwait(true);
            AssertNotice(shell, "Beta");

            Task chooseServer = Until(shell, () => shell.Toast.Subtitle.Contains("Alpha", StringComparison.Ordinal));
            closing.SetResult();
            await chooseServer.ConfigureAwait(true);

            AssertNotice(shell, "Beta, Alpha");
        }
    }

    [Fact]
    public async Task ABackgroundEndAfterTheShownOne_LeavesTheNoticePinned()
    {
        ConversationRoomItem room = _beta.AddRoom("một");
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await AttachAsync(shell, _gamma, _beta, _alpha).ConfigureAwait(true);
            End(_alpha.Session);
            End(shell.ActiveWorkspace?.Account.ScopeKey == "scope-beta" ? _gamma.Session : _beta.Session);
            string named = shell.Toast.Subtitle;

            shell.Settings.IsOpen = true;
            (shell.ActiveWorkspace?.Account.ScopeKey == "scope-beta" ? _beta : _gamma).Receive(room, _time.GetUtcNow());

            Assert.True(shell.Toast.IsStandingNotice);
            Assert.Equal(named, shell.Toast.Subtitle);
        }
    }

    [Fact]
    public async Task AnAccountThatEndsAgainBeforeItWasShown_IsNamedOnce()
    {
        DesktopAccount again = Account("scope-alpha", "Alpha", 1);
        _ = ((ISessionConnectionWorkspaceSession)again.Session).ConnectionState.Returns(WorkspaceConnectionState.SignedOut);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await AttachAsync(shell, _beta, _alpha).ConfigureAwait(true);
            End(_alpha.Session);

            await shell.AttachSessionAsync(again.Session).ConfigureAwait(true);

            AssertNotice(shell, "Alpha");
        }
    }

    [Fact]
    public async Task TheUsersOwnSignOut_IsSilent()
    {
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await AttachAsync(shell, _beta, _alpha).ConfigureAwait(true);

            await shell.SignOutActiveScopeCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal("scope-beta", shell.ActiveWorkspace?.Account.ScopeKey);
            Assert.False(shell.Toast.IsVisible);
        }
    }

    [Fact]
    public async Task AnAccountTakenOverByANewerSignIn_IsSilent()
    {
        // Continued inline, so that the old removal has ended when SetResult returns.
        TaskCompletionSource closing = new();
#pragma warning disable CA2012 // NSubstitute only; each call hands out its own ValueTask.
        _ = _alpha.Session.DisposeAsync().Returns(_ => new ValueTask(closing.Task));
#pragma warning restore CA2012
        DesktopAccount newer = Account("scope-alpha", "Alpha", 1);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await AttachAsync(shell, _beta, _alpha).ConfigureAwait(true);
            End(_alpha.Session);
            await shell.AttachSessionAsync(newer.Session).ConfigureAwait(true);

            closing.SetResult();

            Assert.False(shell.Toast.IsVisible);
            Assert.Same(newer.Session, shell.ActiveWorkspace?.Session);
        }
    }

    [Fact]
    public async Task TheOnlyAccountEnds_TheScreenIsAsBefore()
    {
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await AttachAsync(shell, _alpha).ConfigureAwait(true);

            End(_alpha.Session);

            Assert.False(shell.Toast.IsVisible);
            Assert.True(shell.IsShowingChooseServer);
            Assert.Equal(shell.L.SessionEndedTitle, shell.ChooseServer.ErrorTitle);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ActingOnTheNotice_OpensSignInForThatAccount_AsRememberedSignInAllows(bool remember)
    {
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await AttachAsync(shell, _beta, _alpha).ConfigureAwait(true);
            shell.Settings.RememberLastSignIn = remember;

            // Left on the screen by a sign-in to another server.
            shell.ChooseServer.PinnedServer = _beta.Session.Account.Server with { HostKey = "other.example.test:443" };
            shell.ChooseServer.PasswordInput = "typed-for-another";
            End(_alpha.Session);
            shell.Settings.IsOpen = true;

            await shell.Toast.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.False(shell.Toast.IsVisible);
            Assert.False(shell.Settings.IsOpen);
            Assert.True(shell.IsShowingChooseServer);
            Assert.Equal(remember ? "chat.example.test" : string.Empty, shell.ChooseServer.ServerUrlInput);
            Assert.Equal(remember ? "slug-alpha" : string.Empty, shell.ChooseServer.OrganizationSlugInput);
            Assert.Equal(remember ? "alpha@example.test" : string.Empty, shell.ChooseServer.EmailInput);
            Assert.Null(shell.ChooseServer.PinnedServer);
            Assert.Equal(string.Empty, shell.ChooseServer.PasswordInput);
            Assert.Equal(shell.L.SessionEndedTitle, shell.ChooseServer.ErrorTitle);
            Assert.True(shell.ChooseServer.CanCancel);

            shell.ChooseServer.CancelCommand.Execute(null);

            Assert.False(shell.IsShowingChooseServer);
            Assert.Equal("scope-beta", shell.ActiveWorkspace?.Account.ScopeKey);
        }
    }

    [Fact]
    public async Task ActingWithSeveralNamed_OpensTheShownOne_AndKeepsTheRest()
    {
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await AttachAsync(shell, _gamma, _beta, _alpha).ConfigureAwait(true);
            End(_beta.Session);
            End(_alpha.Session);
            AssertNotice(shell, "Beta, Alpha");

            await shell.Toast.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal("slug-alpha", shell.ChooseServer.OrganizationSlugInput);
            AssertNotice(shell, "Beta");

            await shell.Toast.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal("slug-beta", shell.ChooseServer.OrganizationSlugInput);
            Assert.False(shell.Toast.IsVisible);
        }
    }

    [Fact]
    public async Task ClosingTheNotice_ForgetsWhoItNamed()
    {
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await AttachAsync(shell, _gamma, _beta, _alpha).ConfigureAwait(true);
            End(_alpha.Session);

            shell.Toast.DismissCommand.Execute(null);
            Assert.False(shell.Toast.IsVisible);

            End(_beta.Session);
            AssertNotice(shell, "Beta");
        }
    }

    [Fact]
    public async Task ANoticeThatGaveWay_IsNotNamedAgain()
    {
        ConversationRoomItem room = _alpha.AddRoom("một");
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await AttachAsync(shell, _gamma, _beta, _alpha).ConfigureAwait(true);
            End(_beta.Session);
            shell.Settings.IsOpen = true;
            _alpha.Receive(room, _time.GetUtcNow());

            End(_gamma.Session);

            AssertNotice(shell, "Gamma");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnAnswerToTheUser_CoversThePinnedNotice_WhichComesBack(bool clicked)
    {
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await AttachAsync(shell, _beta, _alpha).ConfigureAwait(true);
            End(_alpha.Session);

            if (clicked)
            {
                shell.Settings.TestNotificationCommand.Execute(null);
            }
            else
            {
                shell.NotifyFileRejected("quá lớn");
            }

            Assert.False(shell.Toast.IsStandingNotice);
            if (clicked)
            {
                await shell.Toast.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
            }
            else
            {
                shell.Toast.Dismiss();
            }

            AssertNotice(shell, "Alpha");
            Assert.False(shell.IsShowingChooseServer);
        }
    }

    [Fact]
    public async Task SigningInAgain_TakesTheAccountOffTheNotice()
    {
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await AttachAsync(shell, _gamma, _beta, _alpha).ConfigureAwait(true);
            End(_alpha.Session);
            End(_beta.Session);

            await shell.AttachSessionAsync(Account("scope-alpha", "Alpha", 1).Session).ConfigureAwait(true);
            AssertNotice(shell, "Beta");

            await shell.AttachSessionAsync(Account("scope-beta", "Beta", 2).Session).ConfigureAwait(true);
            Assert.False(shell.Toast.IsVisible);
        }
    }

    [Theory]
    [InlineData("scope-held", true)]
    [InlineData("scope-alpha", false)]
    public async Task AHeldSessionThatEnds_IsNamed_UnlessItsAccountIsStillAttached(string scope, bool named)
    {
        DesktopAccount held = Account(scope, "Held", 4);
        _ = held.Session.IsPasswordChangeRequired.Returns(true);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await AttachAsync(shell, _alpha).ConfigureAwait(true);
            await this.SignInAsync(shell, held.Session).ConfigureAwait(true);
            Assert.True(shell.RequiredPassword.IsBlocking);

            End(held.Session);

            Assert.False(shell.RequiredPassword.IsBlocking);
            Assert.False(shell.ChooseServer.HasError);
            Assert.Equal(named, shell.Toast.IsStandingNotice);
            if (named)
            {
                AssertNotice(shell, "Held");
                shell.NotifyConnectionFailure();
                shell.Toast.Dismiss();
                AssertNotice(shell, "Held");
            }
        }
    }

    [Fact]
    public async Task AHeldSessionThatEndsAfterAllOthers_JoinsTheNotice()
    {
        DesktopAccount held = Account("scope-held", "Held", 4);
        _ = held.Session.IsPasswordChangeRequired.Returns(true);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await AttachAsync(shell, _beta, _alpha).ConfigureAwait(true);
            End(_alpha.Session);
            End(_beta.Session);
            await this.SignInAsync(shell, held.Session).ConfigureAwait(true);

            End(held.Session);

            Assert.Equal(shell.L.SessionEndedTitle, shell.ChooseServer.ErrorTitle);
            AssertNotice(shell, "Alpha, Beta, Held");
        }
    }

    [Theory]
    [InlineData(Probe.Pinned)]
    [InlineData(Probe.AsksForTrust)]
    [InlineData(Probe.Fails)]
    public async Task AProbeThatReturnsAfterTheNoticeWasClicked_ChangesNothing(Probe answer)
    {
        TaskCompletionSource<ServerConnectionOutcome> held = new();
        _ = _gateway.ProbeServerAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(held.Task);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await AttachAsync(shell, _beta, _alpha).ConfigureAwait(true);
            shell.ShowAddServerCommand.Execute(null);
            shell.ChooseServer.ServerUrlInput = "other.example.test";
            Task probe = shell.ChooseServer.ProbeServerCommand.ExecuteAsync(null);
            End(_alpha.Session);

            await shell.Toast.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);

            // Busy until the old call returns, and free after it.
            Assert.True(shell.ChooseServer.IsBusy);
            PinnedServerEndpoint other = this.OtherServer();
            bool pinned = answer == Probe.Pinned;
            held.SetResult(new ServerConnectionOutcome(
                pinned,
                pinned ? ServerProbeStatus.TrustedPinned : ServerProbeStatus.TofuConfirmationRequired,
                pinned ? other : null,
                answer == Probe.AsksForTrust ? other : null));
            await probe.ConfigureAwait(true);

            this.AssertFormOfAlpha(shell);
        }
    }

    [Fact]
    public async Task AKeyConfirmationThatReturnsAfterTheNoticeWasClicked_ChangesNothing()
    {
        PinnedServerEndpoint other = this.OtherServer();
        TaskCompletionSource<PinnedServerEndpoint> held = new();
        _ = _gateway.ProbeServerAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ServerConnectionOutcome(false, ServerProbeStatus.TofuConfirmationRequired, null, other)));
        _ = _gateway.TrustAndPinHostAsync(other, Arg.Any<CancellationToken>()).Returns(held.Task);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await AttachAsync(shell, _beta, _alpha).ConfigureAwait(true);
            shell.ShowAddServerCommand.Execute(null);
            await shell.ChooseServer.ProbeServerCommand.ExecuteAsync(null).ConfigureAwait(true);
            Task confirm = shell.ChooseServer.AcceptTofuCommand.ExecuteAsync(null);
            End(_alpha.Session);
            await shell.Toast.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);

            held.SetResult(other);
            await confirm.ConfigureAwait(true);

            this.AssertFormOfAlpha(shell);
        }
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public async Task ASignInThatReturnsAfterTheNoticeWasClicked_LeavesTheNewForm(bool succeeds, bool remember)
    {
        DesktopAccount late = Account("scope-late", "Late", 6);
        TaskCompletionSource<PasswordSignInOutcome> held = new();
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await AttachAsync(shell, _beta, _alpha).ConfigureAwait(true);
            shell.Settings.RememberLastSignIn = remember;
            Task signIn = this.SignInAsync(shell, late.Session, held);
            End(_alpha.Session);
            await shell.Toast.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
            shell.ChooseServer.PasswordInput = "typed-for-alpha";

            held.SetResult(succeeds
                ? new PasswordSignInOutcome(true, IdentityAuthFailure.None, late.Session)
                : new PasswordSignInOutcome(false, IdentityAuthFailure.InvalidCredentials, null));
            await signIn.ConfigureAwait(true);

            Assert.Equal("typed-for-alpha", shell.ChooseServer.PasswordInput);
            Assert.False(shell.ChooseServer.IsBusy);
            Assert.Null(shell.ChooseServer.PinnedServer);
            Assert.Equal(shell.L.SessionEndedTitle, shell.ChooseServer.ErrorTitle);
            Assert.Equal(succeeds ? "scope-late" : "scope-beta", shell.ActiveWorkspace?.Account.ScopeKey);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheLastAccountEnding_LeavesNothingOfAnotherServerOnTheForm(bool remember)
    {
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await AttachAsync(shell, _alpha).ConfigureAwait(true);
            shell.Settings.RememberLastSignIn = remember;
            shell.ShowAddServerCommand.Execute(null);
            shell.ChooseServer.PinnedServer = this.OtherServer();
            shell.ChooseServer.PasswordInput = "typed-for-another";

            End(_alpha.Session);

            Assert.Null(shell.ChooseServer.PinnedServer);
            Assert.Equal(string.Empty, shell.ChooseServer.PasswordInput);
            Assert.Equal(remember ? "alpha@example.test" : string.Empty, shell.ChooseServer.EmailInput);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APreferenceChange_LeavesThePinnedNotice(bool turnedOffAfterwards)
    {
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await AttachAsync(shell, _beta, _alpha).ConfigureAwait(true);
            shell.Settings.EnableNotifications = turnedOffAfterwards;
            End(_alpha.Session);

            if (turnedOffAfterwards)
            {
                shell.Settings.EnableNotifications = false;
            }
            else
            {
                shell.Settings.Theme = ThemePreference.Light;
            }

            AssertNotice(shell, "Alpha");
        }
    }

    [Fact]
    public async Task APreferenceChange_WithNotificationsOff_ClosesTheToastOverTheNotice()
    {
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await AttachAsync(shell, _beta, _alpha).ConfigureAwait(true);
            End(_alpha.Session);
            shell.NotifyFileRejected("quá lớn");

            shell.Settings.EnableNotifications = false;

            AssertNotice(shell, "Alpha");
        }
    }

    [Fact]
    public async Task ALockedApp_StaysLockedOnTheAccountThatTakesTheEndedOnesPlace()
    {
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await AttachAsync(shell, _beta, _alpha).ConfigureAwait(true);
            shell.IsWorkspaceLocked = true;

            End(_alpha.Session);

            Assert.True(shell.IsWorkspaceLocked);
            Assert.Equal("scope-beta", shell.ActiveWorkspace?.Account.ScopeKey);
            shell.UnlockWorkspaceCommand.Execute(null);
            AssertNotice(shell, "Alpha");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALockedApp_IsUnlockedByTheUsersSignOut_AndByTheLastAccountEnding(bool signOut)
    {
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await AttachAsync(shell, signOut ? [_beta, _alpha] : [_alpha]).ConfigureAwait(true);
            shell.IsWorkspaceLocked = true;

            if (signOut)
            {
                await shell.SignOutActiveScopeCommand.ExecuteAsync(null).ConfigureAwait(true);
            }
            else
            {
                End(_alpha.Session);
            }

            Assert.False(shell.IsWorkspaceLocked);
        }
    }

    [Fact]
    public async Task AnAccountBeingTakenOverByASignInStillLoading_IsNotNamed()
    {
        TaskCompletionSource closing = new();
        TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> loading = new();
#pragma warning disable CA2012 // NSubstitute only; each call hands out its own ValueTask.
        _ = _alpha.Session.DisposeAsync().Returns(_ => new ValueTask(closing.Task));
#pragma warning restore CA2012
        DesktopAccount newer = Account("scope-alpha", "Alpha", 1);
        _ = newer.Session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(loading.Task);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await AttachAsync(shell, _beta, _alpha).ConfigureAwait(true);
            End(_alpha.Session);
            Task attach = shell.AttachSessionAsync(newer.Session);

            closing.SetResult();

            Assert.False(attach.IsCompleted);
            Assert.False(shell.Toast.IsVisible);
            loading.SetResult([]);
            await attach.ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task TheOtherAccountEndingWhileTheUserSignsOut_IsSaidOnTheSignInScreen()
    {
        TaskCompletionSource signingOut = new();
        _ = ((ISessionConnectionWorkspaceSession)_alpha.Session).SignOutAsync(Arg.Any<CancellationToken>()).Returns(signingOut.Task);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await AttachAsync(shell, _beta, _alpha).ConfigureAwait(true);
            Task signOut = shell.SignOutActiveScopeCommand.ExecuteAsync(null);

            End(_beta.Session);
            signingOut.SetResult();
            await signOut.ConfigureAwait(true);

            Assert.True(shell.IsShowingChooseServer);
            Assert.Null(shell.ActiveWorkspace);
            Assert.Equal(shell.L.SessionEndedTitle, shell.ChooseServer.ErrorTitle);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AChangeOfLanguage_WordsTheNoticeAnew(bool covered)
    {
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await AttachAsync(shell, _beta, _alpha).ConfigureAwait(true);
            End(_alpha.Session);
            string vietnamese = shell.Toast.Subtitle;
            if (covered)
            {
                shell.NotifyFileRejected("quá lớn");
            }

            shell.ToggleLocaleCommand.Execute(null);

            if (covered)
            {
                Assert.False(shell.Toast.IsStandingNotice);
                shell.Toast.Dismiss();
            }

            Assert.NotEqual(vietnamese, shell.Toast.Subtitle);
            AssertNotice(shell, "Alpha");
        }
    }

    [Fact]
    public async Task ALongOrganizationName_IsWrappedInTheToast_NotCut()
    {
        const string Name = "Trường Trung học Phổ thông Chuyên Ngoại ngữ Đại học Quốc gia Hà Nội - Cơ sở đào tạo phía Nam";
        DesktopAccount named = Account("scope-long", Name, 5);
        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                AppShellViewModel shell = this.CreateShell();
                await using (shell.ConfigureAwait(true))
                {
                    await AttachAsync(shell, _beta, named).ConfigureAwait(true);
                    AppShellView view = new() { DataContext = shell };
                    Window window = HeadlessWindows.Track(new Window { Content = view, Width = 1100, Height = 700 });
                    window.Show();

                    End(named.Session);
                    window.UpdateLayout();

                    TextBlock subtitle = view.GetVisualDescendants().OfType<TextBlock>()
                        .Single(block => block.Text == shell.Toast.Subtitle);
                    Assert.Contains(Name, subtitle.Text, StringComparison.Ordinal);
                    Assert.True(subtitle.TextLayout.TextLines.Count > 1);
                    Assert.DoesNotContain(subtitle.TextLayout.TextLines, line => line.HasCollapsed);
                    Assert.InRange(subtitle.Bounds.Width, 1, 360);

                    Button toast = subtitle.FindAncestorOfType<Button>()!;
                    Assert.Equal(shell.Toast.Title + ". " + shell.Toast.Subtitle, AutomationProperties.GetName(toast));
                    Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(toast));

                    // Any other toast keeps its single line.
                    shell.Toast.Dismiss();
                    shell.NotifyFileRejected(Name);
                    window.UpdateLayout();
                    _ = Assert.Single(subtitle.TextLayout.TextLines);
                    window.Close();
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    private static DesktopAccount Account(string scopeKey, string organization, int number)
    {
        DesktopAccount account = new(scopeKey, new Guid(number, 0, 0x7000, 0x80, 0, 0, 0, 0, 0, 0, 1));
        ServerAccountDescriptor descriptor = account.Session.Account;
        string slug = "slug-" + scopeKey["scope-".Length..];
        _ = account.Session.Account.Returns(descriptor with
        {
            OrganizationName = organization,
            OrganizationSlug = slug,
            Email = scopeKey["scope-".Length..] + "@example.test",
        });
        return account;
    }

    // The last one attached is the one shown.
    private static async Task AttachAsync(AppShellViewModel shell, params DesktopAccount[] accounts)
    {
        foreach (DesktopAccount account in accounts)
        {
            await shell.AttachSessionAsync(account.Session).ConfigureAwait(true);
        }
    }

    private static void End(IWorkspaceSession session)
        => ((ISessionConnectionWorkspaceSession)session).SessionEnded += Raise.Event<Action>();

    private static void AssertNotice(AppShellViewModel shell, string organizations)
    {
        Assert.True(shell.Toast.IsVisible);
        Assert.True(shell.Toast.IsStandingNotice);
        Assert.Equal(shell.L.SessionEndedTitle, shell.Toast.Title);
        Assert.Equal(shell.L.Format("SessionEndedToastSubtitleFormat", organizations), shell.Toast.Subtitle);
    }

    // For a removal that waited for a session to close and so ends away from the test's call.
    private static async Task Until(AppShellViewModel shell, Func<bool> reached)
    {
        using CancellationTokenSource limit = new(TimeSpan.FromSeconds(30));
        TaskCompletionSource done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        void Check(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (reached())
            {
                _ = done.TrySetResult();
            }
        }

        shell.Toast.PropertyChanged += Check;
        try
        {
            Check(null, new(null));
            await done.Task.WaitAsync(limit.Token).ConfigureAwait(true);
        }
        finally
        {
            shell.Toast.PropertyChanged -= Check;
        }
    }

    private async Task SignInAsync(
        AppShellViewModel shell,
        IWorkspaceSession session,
        TaskCompletionSource<PasswordSignInOutcome>? held = null)
    {
        PinnedServerEndpoint server = _alpha.Session.Account.Server;
        _ = _gateway.ProbeServerAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ServerConnectionOutcome(true, ServerProbeStatus.TrustedPinned, server, null)));
        _ = _gateway.SignInWithPasswordAsync(server, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(held?.Task ?? Task.FromResult(new PasswordSignInOutcome(true, IdentityAuthFailure.None, session)));
        shell.ShowAddServerCommand.Execute(null);
        shell.ChooseServer.ServerUrlInput = "chat.example.test";
        await shell.ChooseServer.ProbeServerCommand.ExecuteAsync(null).ConfigureAwait(true);
        shell.ChooseServer.OrganizationSlugInput = "slug";
        shell.ChooseServer.EmailInput = "member@example.test";
        shell.ChooseServer.PasswordInput = "temporary-password";
        await shell.ChooseServer.SignInPasswordCommand.ExecuteAsync(null).ConfigureAwait(true);
    }

    private PinnedServerEndpoint OtherServer()
        => _alpha.Session.Account.Server with { HostKey = "other.example.test:443" };

    private void AssertFormOfAlpha(AppShellViewModel shell)
    {
        Assert.Equal("chat.example.test", shell.ChooseServer.ServerUrlInput);
        Assert.Equal("alpha@example.test", shell.ChooseServer.EmailInput);
        Assert.Null(shell.ChooseServer.PinnedServer);
        Assert.Null(shell.ChooseServer.PendingTofuServer);
        Assert.Equal(shell.L.SessionEndedMessage, shell.ChooseServer.ErrorMessage);
        Assert.False(shell.ChooseServer.IsBusy);
    }

    private AppShellViewModel CreateShell()
        => FakeWorkspaceShell.Create(
            new FakeSynchronousUIDispatcher(),
            _time,
            startInWorkspace: false,
            connectionGateway: _gateway,
            localization: new LocalizationService(),
            notificationService: _sound);
}

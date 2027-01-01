// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace.Profile;
using Xunit;

namespace Nx.UI.Tests.Profile;

/// <summary>What the shell holds about an account's profile leaves with the account.</summary>
[Collection("Headless")]
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources; the shell disposes its scopes.")]
public sealed class ProfileAccountLifetimeTests
{
    private const string Old = "aaaaaaaaaaaaaaaa";
    private const string Other = "bbbbbbbbbbbbbbbb";

    public enum Departure
    {
        SignOut,
        SessionEnded,
        Switch,
    }

    public enum Pending
    {
        Nothing,
        Load,
        Save,
        Upload,
    }

    [SingleThreadTheory]
    [InlineData(Departure.SignOut, Pending.Nothing)]
    [InlineData(Departure.SignOut, Pending.Load)]
    [InlineData(Departure.SignOut, Pending.Save)]
    [InlineData(Departure.SignOut, Pending.Upload)]
    [InlineData(Departure.SessionEnded, Pending.Nothing)]
    [InlineData(Departure.SessionEnded, Pending.Load)]
    [InlineData(Departure.SessionEnded, Pending.Save)]
    [InlineData(Departure.SessionEnded, Pending.Upload)]
    [InlineData(Departure.Switch, Pending.Nothing)]
    [InlineData(Departure.Switch, Pending.Load)]
    [InlineData(Departure.Switch, Pending.Save)]
    [InlineData(Departure.Switch, Pending.Upload)]
    public async Task LeavingAnAccount_ClosesTheDialog_AndALateAnswerBringsNothingBack(Departure departure, Pending pending)
    {
        FakeFilePickerService picker = new();
        picker.NextImages.Add(new PickedMediaFile { FileName = "a.png", ContentType = "image/png", Data = [1] });
        AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), startInWorkspace: false, localization: new LocalizationService(), filePickerService: picker);
        await using (shell.ConfigureAwait(true))
        {
            ProfileAccount other = new(Other, "Other", picture: 3);
            ProfileAccount account = new(Old, "Old");
            await shell.AttachSessionAsync(other.Probe.Session).ConfigureAwait(true);
            await shell.AttachSessionAsync(account.Probe.Session).ConfigureAwait(true);
            ProfileDialogViewModel vm = shell.Profile;
            await vm.OpenOwnProfileAsync().ConfigureAwait(true);
            vm.BeginEditCommand.Execute(null);
            Assert.Equal("Old", vm.Form.EditDisplayName);

            Task call = Task.CompletedTask;
            TaskCompletionSource<OpStatus> answer = new();
            account.Answer = answer.Task;
            if (pending == Pending.Load)
            {
                call = vm.OpenOwnProfileAsync();
            }
            else if (pending == Pending.Save)
            {
                vm.Form.EditDisplayName = "Typed";
                call = vm.Changes.SaveEditCommand.ExecuteAsync(null);
            }
            else if (pending == Pending.Upload)
            {
                call = vm.Changes.UploadAvatarCommand.ExecuteAsync(null);
            }

            if (departure == Departure.SignOut)
            {
                await shell.SignOutActiveScopeCommand.ExecuteAsync(null).ConfigureAwait(true);
            }
            else if (departure == Departure.SessionEnded)
            {
                account.Probe.EndSession();
            }
            else
            {
                shell.Servers[0].SelectCommand.Execute(null);
                if (ReferenceEquals(shell.ActiveWorkspace?.Session, account.Probe.Session))
                {
                    shell.Servers[1].SelectCommand.Execute(null);
                }
            }

            Assert.Same(other.Probe.Session, shell.ActiveWorkspace?.Session);
            AssertShowsNothing(vm);

            // A switch keeps what is held of an account that is still signed in; the other two departures drop it.
            bool kept = departure == Departure.Switch;
            Assert.Equal(kept, vm.Keeps(Old));

            answer.SetResult(OpStatus.Ok);
            await call.ConfigureAwait(true);

            AssertShowsNothing(vm);
            Assert.Equal(kept, vm.Keeps(Old));
            Assert.Equal([3], shell.ActiveAccountAvatarBytes);

            if (departure != Departure.Switch)
            {
                // Signed in again, with a server that does not answer the read: nothing is left to show or to change.
                ProfileAccount again = new(Old, "Old") { ReadStatus = OpStatus.Unavailable };
                await shell.AttachSessionAsync(again.Probe.Session).ConfigureAwait(true);
                await vm.OpenOwnProfileAsync().ConfigureAwait(true);
                vm.BeginEditCommand.Execute(null);

                Assert.False(vm.IsEditing);
                Assert.Empty(vm.Card.PhoneNumber);
                Assert.Equal(vm.L.ActionFailedNotice, vm.Notice.Text);
            }
        }
    }

    [SingleThreadFact]
    public async Task WhileASignOutIsStillWaiting_TheOwnProfileDoesNotOpen()
    {
        AppShellViewModel shell = CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            ProfileAccount account = new(Old, "Old");
            TaskCompletionSource signedOut = new();
            _ = ((ISessionConnectionWorkspaceSession)account.Probe.Session).SignOutAsync(default).ReturnsForAnyArgs(signedOut.Task);
            await shell.AttachSessionAsync(account.Probe.Session).ConfigureAwait(true);
            await shell.OpenOwnProfileCommand.ExecuteAsync(null).ConfigureAwait(true);

            Task signOut = shell.SignOutActiveScopeCommand.ExecuteAsync(null);
            Assert.False(signOut.IsCompleted);
            await shell.OpenOwnProfileCommand.ExecuteAsync(null).ConfigureAwait(true);

            AssertShowsNothing(shell.Profile);
            Assert.False(shell.Profile.Keeps(Old));
            signedOut.SetResult();
            await signOut.ConfigureAwait(true);
        }
    }

    [SingleThreadFact]
    public async Task SigningInToTheSameAccountWithASaveWaiting_DropsWhatWasHeld()
    {
        AppShellViewModel shell = CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            ProfileAccount account = new(Old, "Old");
            await shell.AttachSessionAsync(account.Probe.Session).ConfigureAwait(true);
            ProfileDialogViewModel vm = shell.Profile;
            await vm.OpenOwnProfileAsync().ConfigureAwait(true);
            vm.BeginEditCommand.Execute(null);
            TaskCompletionSource<OpStatus> answer = new();
            account.Answer = answer.Task;
            Task save = vm.Changes.SaveEditCommand.ExecuteAsync(null);

            await shell.AttachSessionAsync(new ProfileAccount(Old, "Old").Probe.Session).ConfigureAwait(true);
            answer.SetResult(OpStatus.Ok);
            await save.ConfigureAwait(true);

            AssertShowsNothing(vm);
            Assert.False(vm.Keeps(Old));
        }
    }

    [SingleThreadFact]
    public async Task AProfileOpenedWhileTheReplacedSessionCloses_IsDroppedToo()
    {
        AppShellViewModel shell = CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            ProfileAccount account = new(Old, "Old");
            TaskCompletionSource closed = new();
            account.Probe.DisposalGate = closed.Task;
            await shell.AttachSessionAsync(account.Probe.Session).ConfigureAwait(true);
            Task attach = shell.AttachSessionAsync(new ProfileAccount(Old, "Old").Probe.Session);
            await shell.OpenOwnProfileCommand.ExecuteAsync(null).ConfigureAwait(true);

            closed.SetResult();
            await attach.ConfigureAwait(true);

            AssertShowsNothing(shell.Profile);
            Assert.False(shell.Profile.Keeps(Old));
        }
    }

    [SingleThreadTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnOldAccountsCallThatEnds_LeavesTheNextAccountBusy(bool upload)
    {
        FakeFilePickerService picker = new();
        picker.NextImages.Add(new PickedMediaFile { FileName = "a.png", ContentType = "image/png", Data = [1] });
        picker.NextImages.Add(new PickedMediaFile { FileName = "b.png", ContentType = "image/png", Data = [1] });
        AppShellViewModel shell = CreateShell(picker);
        await using (shell.ConfigureAwait(true))
        {
            ProfileAccount other = new(Other, "Other", picture: 3);
            ProfileAccount account = new(Old, "Old");
            await shell.AttachSessionAsync(other.Probe.Session).ConfigureAwait(true);
            await shell.AttachSessionAsync(account.Probe.Session).ConfigureAwait(true);
            ProfileDialogViewModel vm = shell.Profile;
            await vm.OpenOwnProfileAsync().ConfigureAwait(true);
            vm.BeginEditCommand.Execute(null);
            TaskCompletionSource<OpStatus> first = new();
            account.Answer = first.Task;
            Task old = upload ? vm.Changes.UploadAvatarCommand.ExecuteAsync(null) : vm.Changes.SaveEditCommand.ExecuteAsync(null);

            // The other command for the next account: the same one stays disabled until the old call returns.
            SwitchTo(shell, Other);
            await vm.OpenOwnProfileAsync().ConfigureAwait(true);
            vm.BeginEditCommand.Execute(null);
            TaskCompletionSource<OpStatus> second = new();
            other.Answer = second.Task;
            Task next = upload ? vm.Changes.SaveEditCommand.ExecuteAsync(null) : vm.Changes.UploadAvatarCommand.ExecuteAsync(null);
            Assert.True(vm.IsBusy);

            first.SetResult(OpStatus.Ok);
            await old.ConfigureAwait(true);

            Assert.True(vm.IsBusy);
            second.SetResult(OpStatus.Ok);
            await next.ConfigureAwait(true);
            Assert.False(vm.IsBusy);
        }
    }

    [SingleThreadFact]
    public async Task ASwitch_ShowsNoPictureOfTheOtherAccount_BeforeOrAfterALateRead()
    {
        AppShellViewModel shell = CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            ProfileAccount other = new(Other, "Other", picture: 3);
            ProfileAccount account = new(Old, "Old");
            await shell.AttachSessionAsync(other.Probe.Session).ConfigureAwait(true);
            await shell.AttachSessionAsync(account.Probe.Session).ConfigureAwait(true);
            Assert.Equal([2], shell.ActiveAccountAvatarBytes);

            // The next account's picture is still being read.
            TaskCompletionSource<OpStatus> otherRead = new();
            other.Answer = otherRead.Task;
            SwitchTo(shell, Other);
            Assert.Null(shell.ActiveAccountAvatarBytes);
            otherRead.SetResult(OpStatus.Ok);

            // The read of the account that is left ends after the next one is shown.
            TaskCompletionSource<OpStatus> lateRead = new();
            account.Answer = lateRead.Task;
            SwitchTo(shell, Old);
            other.Answer = Task.FromResult(OpStatus.Ok);
            SwitchTo(shell, Other);
            lateRead.SetResult(OpStatus.Ok);

            Assert.Equal([3], shell.ActiveAccountAvatarBytes);
        }
    }

    [SingleThreadFact]
    public async Task ASaveThatEndsWhileAColleagueIsShown_DoesNotTakeTheirPicture()
    {
        AppShellViewModel shell = CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            ProfileAccount account = new(Old, "Old", picture: null);
            Guid colleague = Guid.CreateVersion7();
            _ = account.Probe.Session.GetMemberProfileAsync(colleague).Returns(Task.FromResult((
                OpStatus.Ok,
                (MemberProfileModel?)new MemberProfileModel { MemberId = colleague, DisplayName = "Colleague", AvatarBytes = [9] })));
            await shell.AttachSessionAsync(account.Probe.Session).ConfigureAwait(true);
            ProfileDialogViewModel vm = shell.Profile;
            await vm.OpenOwnProfileAsync().ConfigureAwait(true);
            vm.BeginEditCommand.Execute(null);
            TaskCompletionSource<OpStatus> answer = new();
            account.Answer = answer.Task;
            Task save = vm.Changes.SaveEditCommand.ExecuteAsync(null);

            await vm.OpenMemberProfileAsync(colleague).ConfigureAwait(true);
            answer.SetResult(OpStatus.Ok);
            await save.ConfigureAwait(true);

            Assert.Equal([9], vm.Card.AvatarBytes);
            Assert.Null(shell.ActiveAccountAvatarBytes);
        }
    }

    private static AppShellViewModel CreateShell(FakeFilePickerService? picker = null)
        => FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), startInWorkspace: false, localization: new LocalizationService(), filePickerService: picker);

    private static void SwitchTo(AppShellViewModel shell, string scopeKey)
    {
        for (int i = 0; i < shell.Servers.Count; i++)
        {
            if (shell.Servers[i].ScopeKey == scopeKey)
            {
                shell.Servers[i].SelectCommand.Execute(null);
                return;
            }
        }

        Assert.Fail("The account is not on the rail.");
    }

    private static void AssertShowsNothing(ProfileDialogViewModel vm)
    {
        Assert.False(vm.IsOpen);
        Assert.False(vm.IsEditing);
        Assert.False(vm.IsBusy);
        Assert.False(vm.Notice.HasText);
        Assert.False(vm.LateNotice.HasText);
        Assert.False(vm.HasStatusBanner);
        Assert.Equal(Guid.Empty, vm.Card.MemberId);
        Assert.Empty(vm.Card.DisplayName);
        Assert.Empty(vm.Card.Email);
        Assert.Empty(vm.Card.PhoneNumber);
        Assert.Empty(vm.Card.BioDescription);
        Assert.Equal((0, 0, 0), (vm.Card.BirthDay, vm.Card.BirthMonth, vm.Card.BirthYear));
        Assert.Null(vm.Card.AvatarBytes);
        Assert.Null(vm.Card.CoverBytes);
        Assert.Empty(vm.Form.EditDisplayName);
        Assert.Empty(vm.Form.EditPhoneNumber);
        Assert.Null(vm.Form.SelectedBirthYear);
    }
}

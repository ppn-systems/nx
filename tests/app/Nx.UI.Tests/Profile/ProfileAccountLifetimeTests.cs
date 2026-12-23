// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace.Profile;
using Xunit;

namespace Nx.UI.Tests.Profile;

/// <summary>What the shell holds about an account's profile leaves with the account.</summary>
[Collection("Headless")]
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources; the shell disposes its scopes.")]
public sealed class ProfileAccountLifetimeTests
{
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
        InMemoryFilePickerService picker = new();
        picker.NextImages.Add(new PickedMediaFile { FileName = "a.png", ContentType = "image/png", Data = [1] });
        AppShellViewModel shell = ShowcaseShellFactory.Create(new SynchronousUIDispatcher(), startInWorkspace: false, localization: new LocalizationService(), filePickerService: picker);
        await using (shell.ConfigureAwait(true))
        {
            Account other = new("bbbbbbbbbbbbbbbb", "Other", picture: 3);
            Account account = new("aaaaaaaaaaaaaaaa", "Old");
            await shell.AttachSessionAsync(other.Probe.Session).ConfigureAwait(true);
            await shell.AttachSessionAsync(account.Probe.Session).ConfigureAwait(true);
            ProfileModalViewModel vm = shell.Profile;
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

            answer.SetResult(OpStatus.Ok);
            await call.ConfigureAwait(true);

            AssertShowsNothing(vm);
            Assert.Equal([3], shell.ActiveAccountAvatarBytes);

            if (departure != Departure.Switch)
            {
                // Signed in again, with a server that does not answer the read: nothing is left to show or to change.
                Account again = new("aaaaaaaaaaaaaaaa", "Old") { ReadStatus = OpStatus.Unavailable };
                await shell.AttachSessionAsync(again.Probe.Session).ConfigureAwait(true);
                await vm.OpenOwnProfileAsync().ConfigureAwait(true);
                vm.BeginEditCommand.Execute(null);

                Assert.False(vm.IsEditing);
                Assert.Empty(vm.Card.PhoneNumber);
                Assert.Equal(vm.L.ActionFailedNotice, vm.Notice.Text);
            }
        }
    }

    private static void AssertShowsNothing(ProfileModalViewModel vm)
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

    // A signed-in account whose next profile call is answered when the test says.
    private sealed class Account
    {
        public Account(string scopeKey, string name, byte picture = 2)
        {
            this.Probe = new ConnectedSessionProbe(scopeKey);
            MemberProfileModel profile = new()
            {
                MemberId = this.Probe.Session.Account.MemberId,
                DisplayName = name,
                Email = "member@example.test",
                PhoneNumber = "000",
                BirthDay = 1,
                BirthMonth = 2,
                BirthYear = 1990,
                AvatarBytes = [picture],
            };
            _ = this.Probe.Session.GetMemberProfileAsync(default).ReturnsForAnyArgs(async call =>
            {
                _ = await this.Answer.ConfigureAwait(true);
                return (this.ReadStatus, this.ReadStatus == OpStatus.Ok ? profile : null);
            });
            _ = this.Probe.Session.UpdateOwnProfileAsync(default!, default!, default, default, default, default, default!, default, default)
                .ReturnsForAnyArgs(async _ => (await this.Answer.ConfigureAwait(true), (MemberProfileModel?)profile));
            _ = this.Probe.Session.UploadProfileImageAsync(default, default!)
                .ReturnsForAnyArgs(async _ => (await this.Answer.ConfigureAwait(true), Guid.CreateVersion7()));
        }

        public ConnectedSessionProbe Probe { get; }

        public Task<OpStatus> Answer { get; set; } = Task.FromResult(OpStatus.Ok);

        public OpStatus ReadStatus { get; init; } = OpStatus.Ok;
    }
}

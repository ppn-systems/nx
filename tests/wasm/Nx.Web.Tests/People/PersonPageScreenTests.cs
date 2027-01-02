// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.Members;
using Nx.Socket.Identity.StaffRecords;
using Nx.Web.Tests.StaffRecords;
using Nx.Web.ViewModels.Screens.People;
using Nx.Web.ViewModels.Screens.StaffRecords;
using Xunit;

namespace Nx.Web.Tests.People;

/// <summary>One person: an account without a record, giving a sign-in, and merging two entries.</summary>
public sealed class PersonPageScreenTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 3, 10, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeStaffRecords _staff = new(Substitute.For<IStaffRecordSocketClient>());
    private bool _admin = true;

    [Fact]
    public async Task AnAccountWithoutARecord_OpenedEditedAndCancelled_MakesNone_AndTheFirstSaveMakesOne()
    {
        Guid account = this.AddAccount("Lan", "lan@acme.test");
        StaffRecordScreen screen = this.Screen();
        await screen.LoadAccountAsync(account).ConfigureAwait(true);

        screen.EditPersonal();
        screen.Cancel();
        _ = this._staff.Client.DidNotReceiveWithAnyArgs().EnsureRecordAsync(default, default, default);
        Assert.Empty(this._staff.Records);

        screen.EditPersonal();
        screen.Personal!.Draft = screen.Personal.Draft with { Phone = "0900000000" };
        await screen.SaveAsync().ConfigureAwait(true);
        screen.EditWork();
        screen.Work!.Draft = screen.Work.Draft with { Position = "Teacher" };
        await screen.SaveAsync().ConfigureAwait(true);

        StaffRecordSnapshot record = Assert.Single(this._staff.Records);
        Assert.Equal(("0900000000", "Teacher", account), (record.Personal.Phone, record.Work.Position, record.AccountMemberId));
        _ = this._staff.Client.ReceivedWithAnyArgs(1).EnsureRecordAsync(default, default, default);
    }

    [Fact]
    public async Task ARecordSomebodyElseMadeMeanwhile_IsNotOverwritten()
    {
        Guid account = this.AddAccount("Lan", "lan@acme.test");
        StaffRecordScreen screen = this.Screen();
        await screen.LoadAccountAsync(account).ConfigureAwait(true);
        screen.EditPersonal();
        screen.Personal!.Draft = screen.Personal.Draft with { Phone = "0900000000" };
        StaffRecordSnapshot theirs = this._staff.Add("Lan", account);
        this._staff.Change(theirs.RecordId, static r => r with { Personal = r.Personal with { Phone = "0911111111" } });

        await screen.SaveAsync().ConfigureAwait(true);

        Assert.Equal("0911111111", Assert.Single(this._staff.Records).Personal.Phone);
        Assert.Equal("Staff_Error_Stale", screen.ActionErrorKey);
        Assert.Equal("0900000000", screen.Personal!.Draft.Phone);
    }

    [Fact]
    public async Task AManagerWithoutARecord_GetsOneWhenTheWorkIsSaved_AndNotBefore()
    {
        Guid account = this.AddAccount("Minh", "minh@acme.test");
        StaffRecordScreen screen = await this.OpenAsync(this._staff.Add("Lan").RecordId).ConfigureAwait(true);
        screen.EditWork();
        await screen.OpenManagersAsync().ConfigureAwait(true);

        screen.PickManager(Assert.Single(screen.Managers.Rows, r => r.AccountMemberId == account));
        _ = this._staff.Client.DidNotReceiveWithAnyArgs().EnsureRecordAsync(default, default, default);
        await screen.SaveAsync().ConfigureAwait(true);

        StaffRecordSnapshot manager = Assert.Single(this._staff.Records, r => r.AccountMemberId == account);
        Assert.Equal(manager.RecordId, screen.Record!.Work.ManagerRecordId);
    }

    [Fact]
    public async Task LeavingTheSignInForm_LeavesNoPassword()
    {
        StaffRecordScreen screen = await this.OpenAsync(this._staff.Add("Lan").RecordId).ConfigureAwait(true);
        screen.OpenSignIn();
        GiveSignInForm cancelled = screen.SignIn!;
        cancelled.Password = "secret password";
        screen.Cancel();
        screen.OpenSignIn();
        GiveSignInForm forgotten = screen.SignIn!;
        forgotten.Password = "secret password";
        screen.Forget();

        Assert.Equal((string.Empty, string.Empty), (cancelled.Password, forgotten.Password));
        Assert.Null(screen.SignIn);
    }

    [Fact]
    public async Task TheContactEmail_IsCorrected_AndEmptied()
    {
        StaffRecordScreen screen = await this.OpenAsync(this._staff.Add("Lan").RecordId).ConfigureAwait(true);

        screen.EditPersonal();
        screen.Personal!.Draft = screen.Personal.Draft with { Email = "not-an-address" };
        await screen.SaveAsync().ConfigureAwait(true);
        Assert.Equal("Person_Error_Email", screen.ActionErrorKey);

        screen.Personal.Draft = screen.Personal.Draft with { Email = " Lan@Acme.test " };
        await screen.SaveAsync().ConfigureAwait(true);
        Assert.Equal("lan@acme.test", screen.Record!.Personal.Email);

        screen.EditPersonal();
        screen.Personal!.Draft = screen.Personal.Draft with { Email = string.Empty };
        await screen.SaveAsync().ConfigureAwait(true);
        Assert.Equal(string.Empty, screen.Record!.Personal.Email);
    }

    [Fact]
    public async Task GivingASignIn_AsksForWhatIsMissing_ThenMakesTheAccount_AndKeepsNoPassword()
    {
        StaffRecordScreen screen = await this.OpenAsync(this._staff.Add("Lan").RecordId).ConfigureAwait(true);
        screen.OpenSignIn();
        GiveSignInForm form = screen.SignIn!;

        Assert.False(await screen.GiveSignInAsync().ConfigureAwait(true));
        Assert.Equal("Person_Error_NoPassword", form.ErrorKey);
        _ = this._staff.Client.DidNotReceiveWithAnyArgs().GiveSignInAsync(default, default, default!, default);

        form.Email = "lan@acme.test";
        form.Password = "secret password";
        Assert.True(await screen.GiveSignInAsync().ConfigureAwait(true));

        Assert.NotEqual(Guid.Empty, screen.Record!.AccountMemberId);
        Assert.Equal(string.Empty, form.Password);
        Assert.Null(screen.SignIn);
    }

    [Theory]
    [InlineData(OpStatus.Conflict, 0, "Person_Error_EmailTaken", "si-email")]
    [InlineData(OpStatus.Forbidden, 0, "Person_Error_NeedsAdmin", null)]
    [InlineData(OpStatus.Stale, 0, "Staff_Error_Stale", null)]
    [InlineData(OpStatus.Invalid, 12, "Error_PasswordTooShort", "si-password")]
    public async Task ASignInRefused_SaysWhy_AndForgetsThePassword(OpStatus status, int minimum, string key, string? fieldId)
    {
        StaffRecordScreen screen = await this.OpenAsync(this._staff.Add("Lan").RecordId).ConfigureAwait(true);
        _ = this._staff.Client.GiveSignInAsync(default, default, default!, default)
            .ReturnsForAnyArgs(Task.FromResult(new GiveSignInOutcome(status, Guid.Empty, minimum)));
        GiveSignInForm form = Filled(screen);

        Assert.False(await screen.GiveSignInAsync().ConfigureAwait(true));

        Assert.Equal(key, form.ErrorKey);
        Assert.Equal(fieldId, screen.ErrorFieldId);
        Assert.Equal(string.Empty, form.Password);
    }

    [Fact]
    public async Task ASignInWhoseAnswerWasLost_SentAgain_SaysTheFirstPasswordCounts()
    {
        StaffRecordSnapshot record = this._staff.Add("Lan");
        StaffRecordScreen screen = await this.OpenAsync(record.RecordId).ConfigureAwait(true);
        _ = this._staff.Client.GiveSignInAsync(default, default, default!, default).ReturnsForAnyArgs(_ =>
        {
            this._staff.Change(record.RecordId, static r => r with { AccountMemberId = Guid.CreateVersion7() });
            return Task.FromResult(new GiveSignInOutcome(OpStatus.Conflict, Guid.Empty, 0));
        });
        _ = Filled(screen);

        Assert.True(await screen.GiveSignInAsync().ConfigureAwait(true));

        Assert.True(screen.FirstPasswordCounts);
    }

    [Fact]
    public async Task ASignInForSomebodyWhoLeft_IsAskedOnceMore()
    {
        StaffRecordSnapshot record = this._staff.Add("Lan");
        this._staff[record.RecordId] = record with { Leaving = new StaffLeaving(20260101) };
        StaffRecordScreen screen = await this.OpenAsync(record.RecordId).ConfigureAwait(true);
        GiveSignInForm form = Filled(screen);

        Assert.False(await screen.GiveSignInAsync().ConfigureAwait(true));
        Assert.True(form.IsConfirmingLeft);
        _ = this._staff.Client.DidNotReceiveWithAnyArgs().GiveSignInAsync(default, default, default!, default);

        Assert.True(await screen.GiveSignInAsync(leftConfirmed: true).ConfigureAwait(true));
    }

    [Fact]
    public async Task WithoutTheRank_NoSignInIsOffered()
    {
        this._admin = false;
        StaffRecordScreen screen = await this.OpenAsync(this._staff.Add("Lan").RecordId).ConfigureAwait(true);

        screen.OpenSignIn();

        Assert.False(screen.CanGiveSignIn);
        Assert.Null(screen.SignIn);
    }

    [Fact]
    public async Task TwoRecords_AreMerged_AndTheSameSentAgainAfterALostAnswerIsDone()
    {
        StaffRecordSnapshot lan = this._staff.Add("Lan");
        StaffRecordSnapshot other = this._staff.Add("Lan Nguyen");
        PersonMerge merge = await this.ChooseAsync(lan, other).ConfigureAwait(true);
        Assert.NotNull(merge.Other);

        // The first send merged them and its answer was lost: the server now finds one of them gone.
        _ = this._staff.Client.MergeAsync(default, default, default, default, default).ReturnsForAnyArgs(_ =>
        {
            this._staff.Remove(other.RecordId);
            return Task.FromResult((OpStatus.NotFound, Guid.Empty));
        });

        Assert.Equal(lan.RecordId, await merge.ConfirmAsync().ConfigureAwait(true));
        Assert.False(merge.IsOpen);
    }

    [Theory]
    [InlineData(OpStatus.Conflict, "Merge_Error_Conflict")]
    [InlineData(OpStatus.Forbidden, "Person_Error_NeedsAdmin")]
    [InlineData(OpStatus.Stale, "Merge_Error_Stale")]
    public async Task AMergeRefused_SaysWhy_AndKeepsBoth(OpStatus status, string key)
    {
        PersonMerge merge = await this.ChooseAsync(this._staff.Add("Lan"), this._staff.Add("Lan Nguyen")).ConfigureAwait(true);
        _ = this._staff.Client.MergeAsync(default, default, default, default, default).ReturnsForAnyArgs(Task.FromResult((status, Guid.Empty)));

        Assert.Equal(Guid.Empty, await merge.ConfirmAsync().ConfigureAwait(true));

        Assert.Equal(key, merge.ErrorKey);
        Assert.Equal(2, this._staff.Records.Count);
    }

    [Theory]
    [InlineData(true, "Merge_Error_BothDetailsDelete")]
    [InlineData(false, "Merge_Error_BothDetails")]
    public async Task TwoEntriesWithDetails_OrTwoAccounts_AreRefusedBeforeTheQuestion(bool removable, string key)
    {
        StaffRecordSnapshot lan = this._staff.Add("Lan");
        StaffRecordSnapshot other = this._staff.Add("Lan Nguyen");
        this._staff[lan.RecordId] = lan with { Personal = lan.Personal with { Phone = "0900000000" }, RemovableAsMistake = removable };
        this._staff[other.RecordId] = other with { Personal = other.Personal with { Phone = "0911111111" }, RemovableAsMistake = removable };

        PersonMerge details = await this.ChooseAsync(lan, other).ConfigureAwait(true);

        Assert.Equal(key, details.ErrorKey);
        Assert.Null(details.Other);

        PersonMerge accounts = await this.ChooseAsync(
            this._staff.Add("A", Guid.CreateVersion7()), this._staff.Add("B", Guid.CreateVersion7())).ConfigureAwait(true);
        Assert.Null(accounts.Other);
        Assert.Equal(Guid.Empty, await accounts.ConfirmAsync().ConfigureAwait(true));
        _ = this._staff.Client.DidNotReceiveWithAnyArgs().MergeAsync(default, default, default, default, default);
    }

    [Fact]
    public async Task AnAccountAloneAndARecordAlone_AreJoined()
    {
        Guid account = this.AddAccount("Lan", "lan@acme.test");
        StaffRecordSnapshot record = this._staff.Add("Lan Nguyen");
        PersonMerge merge = new(() => this._staff.Client, static _ => true, () => this._admin, this._time);
        await merge.OpenAsync(new MergeSide(record.RecordId, Guid.Empty, "Lan Nguyen", "", "", "", null)).ConfigureAwait(true);
        await merge.ChooseAsync(merge.List.Rows.Single(r => r.AccountMemberId == account)).ConfigureAwait(true);

        Assert.Equal(record.RecordId, await merge.ConfirmAsync().ConfigureAwait(true));

        Assert.Equal(account, this._staff[record.RecordId].AccountMemberId);
    }

    private static GiveSignInForm Filled(StaffRecordScreen screen)
    {
        screen.OpenSignIn();
        GiveSignInForm form = screen.SignIn!;
        form.Email = "lan@acme.test";
        form.Password = "secret password";
        return form;
    }

    private Guid AddAccount(string name, string email)
    {
        Guid id = Guid.CreateVersion7();
        this._staff.Accounts.Add(new AdminMemberSnapshot(id, name, email, MemberStatus.Active, false, [], 0, 1, 0));
        return id;
    }

    private async Task<PersonMerge> ChooseAsync(StaffRecordSnapshot current, StaffRecordSnapshot other)
    {
        PersonMerge merge = new(() => this._staff.Client, static _ => true, () => this._admin, this._time);
        await merge.OpenAsync(new MergeSide(current.RecordId, current.AccountMemberId, current.Personal.Name, "", "", "", null)).ConfigureAwait(true);
        await merge.ChooseAsync(merge.List.Rows.Single(r => r.RecordId == other.RecordId)).ConfigureAwait(true);
        return merge;
    }

    private StaffRecordScreen Screen() => new(() => this._staff.Client, static _ => true, () => this._admin, this._time);

    private async Task<StaffRecordScreen> OpenAsync(Guid id)
    {
        StaffRecordScreen screen = this.Screen();
        await screen.LoadAsync(id).ConfigureAwait(true);
        return screen;
    }
}

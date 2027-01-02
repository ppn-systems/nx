// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.People;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.StaffRecords;
using Nx.Web.ViewModels.Screens.People;
using Nx.Web.ViewModels.Screens.StaffRecords;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.StaffRecords;

/// <summary>The rules of the staff record screens that need no page.</summary>
public sealed class StaffScreenTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 3, 10, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeStaffRecords _staff = new(Substitute.For<IStaffRecordSocketClient>());
    private Func<string, bool> _can = static _ => true;

    [Fact]
    public void Today_IsTheUtcDate_AlsoEarlyInTheMorningOfVietnam()
    {
        // 02:00 of the 11th in Vietnam is still the 10th where dates of a record are read.
        FakeTimeProvider early = new(new DateTimeOffset(2026, 3, 10, 19, 0, 0, TimeSpan.Zero));

        Assert.Equal(20260310, StaffDates.Today(early));
        Assert.Equal(20260310, StaffDates.FromInput("2026-03-10"));
        Assert.Equal("2026-03-10", StaffDates.ToInput(20260310));
        Assert.Equal(string.Empty, StaffDates.ToInput(20260231));
    }

    [Theory]
    [InlineData(0, 0, false, false, false)]
    [InlineData(20260309, 0, false, true, false)]
    [InlineData(20260310, 0, true, false, false)]
    [InlineData(20260509, 0, true, false, false)]
    [InlineData(20260510, 0, false, false, false)]
    [InlineData(20260309, 20260301, false, false, true)]
    [InlineData(20260309, 20260401, false, true, false)]
    public void Marks_FollowTheContractAndTheLeavingDate(int contract, int leaving, bool expiring, bool expired, bool left)
    {
        PersonRow row = Row("An") with { LeavingDate = leaving, ContractExpiry = contract };

        StaffMarks marks = StaffMarks.Of(row, 20260310);

        Assert.Equal((expiring, expired, left), (marks.Expiring, marks.Expired, marks.Left));
    }

    [Theory]
    [InlineData("members", StaffEmploymentFilter.Working, false, 0, PeopleSignInFilter.All)]
    [InlineData("members?work=left&missing=1&contract=30", StaffEmploymentFilter.Left, true, 30, PeopleSignInFilter.All)]
    [InlineData("members?work=all&contract=60", StaffEmploymentFilter.All, false, 60, PeopleSignInFilter.All)]
    [InlineData("members?work=nobody&contract=45&q=An", StaffEmploymentFilter.Working, false, 0, PeopleSignInFilter.All)]
    [InlineData("members?check=not-yet-in", StaffEmploymentFilter.All, false, 0, PeopleSignInFilter.NotYetIn)]
    [InlineData("members?work=working&check=no-sign-in", StaffEmploymentFilter.Working, false, 0, PeopleSignInFilter.NoSignIn)]
    [InlineData("members?check=locked", StaffEmploymentFilter.All, false, 0, PeopleSignInFilter.Locked)]
    [InlineData("members?work=left&check=unseen-30", StaffEmploymentFilter.Left, false, 0, PeopleSignInFilter.Unseen30Days)]
    public void Filters_AreFixedKeywordsOfTheAddress(string address, StaffEmploymentFilter work, bool missing, int days, PeopleSignInFilter signIn)
    {
        StaffListFilter filter = StaffListFilter.FromAddress(address);

        Assert.Equal(new StaffListFilter(work, missing, days, signIn), filter);
        Assert.Equal(filter, StaffListFilter.FromAddress("members" + filter.ToQueryString()));
    }

    [Fact]
    public async Task List_SendsSearchAndFilters_LoadsMoreAfterTheCursor_AndReadsAsManyPagesAgain()
    {
        IStaffRecordSocketClient client = Substitute.For<IStaffRecordSocketClient>();
        PersonRow an = Row("An");
        PersonRow binh = Row("Binh");
        PeopleCursor cursor = new("An", an.RecordId, Guid.Empty);
        List<PeopleQuery> asked = [];
        _ = client.ListPeopleAsync(default!, default).ReturnsForAnyArgs(call =>
        {
            PeopleQuery query = call.ArgAt<PeopleQuery>(0);
            asked.Add(query);
            return Task.FromResult((OpStatus.Ok, (PeoplePage?)(query.After is null
                ? new PeoplePage(default, [an], cursor)
                : new PeoplePage(default, [an, binh], null))));
        });
        PeopleListScreen screen = new(() => client, this._can, this._time);

        await screen.ShowAsync(new StaffListFilter(StaffEmploymentFilter.Left, true, 30)).ConfigureAwait(true);
        Assert.True(screen.HasMore);
        await screen.LoadMoreAsync().ConfigureAwait(true);
        await screen.LoadAsync().ConfigureAwait(true);

        Assert.Equal(["An", "Binh"], screen.Rows.Select(static r => r.Name));
        Assert.False(screen.HasMore);
        PeopleQuery first = new("", StaffEmploymentFilter.Left, true, 30);
        Assert.Equal([first, first with { After = cursor }, first, first with { After = cursor }], asked);
    }

    [Theory]
    [InlineData(new[] { AdminPermissions.StaffRecordRead }, PeopleSignInFilter.NoSignIn, PeopleSignInFilter.NoSignIn)]
    [InlineData(new[] { AdminPermissions.StaffRecordRead }, PeopleSignInFilter.Locked, PeopleSignInFilter.All)]
    [InlineData(new[] { AdminPermissions.StaffRecordRead, AdminPermissions.MemberRead, AdminPermissions.MemberUpdate }, PeopleSignInFilter.Elevated, PeopleSignInFilter.All)]
    [InlineData(new[] { AdminPermissions.StaffRecordRead, AdminPermissions.MemberRead, AdminPermissions.MemberDisable }, PeopleSignInFilter.Locked, PeopleSignInFilter.Locked)]
    public async Task List_SendsNoSignInChoiceTheServerWouldRefuse(string[] nodes, PeopleSignInFilter chosen, PeopleSignInFilter sent)
    {
        this._can = nodes.Contains;
        PeopleListScreen screen = new(() => this._staff.Client, this._can, this._time);

        await screen.ShowAsync(new StaffListFilter(SignIn: chosen)).ConfigureAwait(true);

        _ = this._staff.Client.Received(1).ListPeopleAsync(Arg.Is<PeopleQuery>(q => q.SignIn == sent), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task List_AnOldAnswerDoesNotOverwriteANewQuestion_AndAClearedListTakesNone()
    {
        IStaffRecordSocketClient client = Substitute.For<IStaffRecordSocketClient>();
        TaskCompletionSource<(OpStatus, PeoplePage?)> old = new();
        TaskCompletionSource<(OpStatus, PeoplePage?)> late = new();
        PersonRow row = Row("New");
        _ = client.ListPeopleAsync(default!, default).ReturnsForAnyArgs(
            old.Task,
            Task.FromResult((OpStatus.Ok, (PeoplePage?)new PeoplePage(default, [row], null))),
            late.Task);
        PeopleListScreen screen = new(() => client, this._can, this._time);
        Task first = screen.LoadAsync();
        await screen.ShowAsync(new StaffListFilter(StaffEmploymentFilter.All)).ConfigureAwait(true);

        old.SetResult((OpStatus.Ok, new PeoplePage(default, [Row("Old")], null)));
        await first.ConfigureAwait(true);
        Assert.Equal(["New"], screen.Rows.Select(static r => r.Name));

        Task third = screen.LoadAsync();
        screen.Clear();
        late.SetResult((OpStatus.Ok, new PeoplePage(default, [row], null)));
        await third.ConfigureAwait(true);
        Assert.Empty(screen.Rows);
    }

    [Fact]
    public async Task List_AppliesNoAnswerThatArrivesAfterTheRightWent()
    {
        bool reads = true;
        TaskCompletionSource<(OpStatus, PeoplePage?)> held = new();
        _ = this._staff.Client.ListPeopleAsync(default!, default).ReturnsForAnyArgs(held.Task);
        PeopleListScreen list = new(() => this._staff.Client, _ => reads, TimeProvider.System);
        Task loading = list.LoadAsync();

        reads = false;
        held.SetResult((OpStatus.Ok, new PeoplePage(default, [Row("Lan")], null)));
        await loading.ConfigureAwait(true);

        Assert.Empty(list.Rows);
    }

    [Fact]
    public async Task Unlinking_UnderALegalHold_SaysSo_AndKeepsBoth()
    {
        Guid account = Guid.CreateVersion7();
        StaffRecordSnapshot record = this._staff.Add("Lan", account);
        _ = this._staff.Client.SetAccountAsync(default, default, default, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Conflict));
        StaffRecordScreen screen = await this.OpenAsync(record.RecordId).ConfigureAwait(true);
        screen.AskUnlink();

        Assert.False(await screen.UnlinkAsync().ConfigureAwait(true));

        Assert.Equal("Staff_Error_HoldUnlink", screen.ActionErrorKey);
        Assert.Equal(account, screen.Record!.AccountMemberId);
    }

    [Theory]
    [InlineData("OLD", "NEW", "Saigon", "Saigon", "Staff_Error_CodeTaken")]
    [InlineData("OLD", "OLD", "Saigon", "", "Staff_Error_Hold")]
    [InlineData("OLD", "NEW", "Saigon", "", "Staff_Error_CodeOrHold")]
    public async Task ASaveRefused_NamesTheTakenCode_TheHold_OrBoth(string code, string typedCode, string department, string typedDepartment, string key)
    {
        StaffRecordSnapshot record = this._staff.Add("Lan");
        this._staff[record.RecordId] = record with { Work = new StaffWork(code, Department: department) };
        _ = this._staff.Client.SaveWorkAsync(default, default, default!, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Conflict));
        StaffRecordScreen screen = await this.OpenAsync(record.RecordId).ConfigureAwait(true);
        screen.EditWork();
        screen.Work!.Draft = screen.Work.Draft with { EmployeeCode = typedCode, Department = typedDepartment };

        await screen.SaveAsync().ConfigureAwait(true);

        Assert.Equal(key, screen.ActionErrorKey);
        Assert.Equal(key == "Staff_Error_CodeTaken" ? "sw-code" : null, screen.ErrorFieldId);
        Assert.Equal(typedCode, screen.Work!.Draft.EmployeeCode);
    }

    [Fact]
    public async Task Stale_BecauseAnotherPartChanged_IsSavedOnTheNewVersion()
    {
        StaffRecordScreen screen = await this.EditingPhoneAsync("0900000000").ConfigureAwait(true);
        this._staff.Change(screen.RecordId, static r => r with { Work = r.Work with { Position = "Teacher" } });

        await screen.SaveAsync().ConfigureAwait(true);

        Assert.False(screen.IsEditing);
        Assert.Equal("0900000000", screen.Record!.Personal.Phone);
        _ = this._staff.Client.ReceivedWithAnyArgs(2).SavePersonalAsync(default, default, default!, default);
    }

    [Fact]
    public async Task Stale_BecauseTheSameSectionChanged_KeepsWhatWasTyped_AndSendsNothingMore()
    {
        StaffRecordScreen screen = await this.EditingPhoneAsync("0900000000").ConfigureAwait(true);
        this._staff.Change(screen.RecordId, static r => r with { Personal = r.Personal with { Phone = "0911111111" } });

        await screen.SaveAsync().ConfigureAwait(true);

        Assert.Equal("Staff_Error_Stale", screen.ActionErrorKey);
        Assert.Equal("0900000000", screen.Personal!.Draft.Phone);
        Assert.Equal("0911111111", screen.Personal.Present!.Phone);
        _ = this._staff.Client.ReceivedWithAnyArgs(1).SavePersonalAsync(default, default, default!, default);

        // The next save is the person's decision, and goes on the version just read.
        await screen.SaveAsync().ConfigureAwait(true);
        Assert.False(screen.IsEditing);
        Assert.Equal("0900000000", screen.Record!.Personal.Phone);
    }

    [Fact]
    public async Task Stale_Again_SendsNoThirdRequest()
    {
        StaffRecordScreen screen = await this.EditingPhoneAsync("0900000000").ConfigureAwait(true);
        _ = this._staff.Client.SavePersonalAsync(default, default, default!, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Stale));

        await screen.SaveAsync().ConfigureAwait(true);

        Assert.Equal("Staff_Error_Stale", screen.ActionErrorKey);
        _ = this._staff.Client.ReceivedWithAnyArgs(2).SavePersonalAsync(default, default, default!, default);
    }

    [Fact]
    public async Task Stale_AfterASaveWhoseAnswerWasLost_CountsAsSaved()
    {
        StaffRecordScreen screen = await this.EditingPhoneAsync("0900000000").ConfigureAwait(true);
        this._staff.Change(screen.RecordId, static r => r with { Personal = r.Personal with { Phone = "0900000000" } });

        await screen.SaveAsync().ConfigureAwait(true);

        Assert.False(screen.IsEditing);
        Assert.Null(screen.ActionErrorKey);
        _ = this._staff.Client.ReceivedWithAnyArgs(1).SavePersonalAsync(default, default, default!, default);
    }

    [Fact]
    public async Task Forgetting_DropsEverything_AndHeldAnswersBringNobodyBack()
    {
        StaffRecordSnapshot record = this._staff.Add("Lan");
        TaskCompletionSource<(OpStatus, StaffRecordSnapshot?)> held = new();
        _ = this._staff.Client.GetAsync(default, default).ReturnsForAnyArgs(held.Task);
        StaffRecordScreen screen = this.Screen();
        Task loading = screen.LoadAsync(record.RecordId);

        screen.Forget();
        held.SetResult((OpStatus.Ok, record));
        await loading.ConfigureAwait(true);

        Assert.Null(screen.Record);
        Assert.False(screen.IsEditing);
    }

    [Fact]
    public async Task WithoutTheRight_NothingIsAsked()
    {
        this._can = static node => node != AdminPermissions.StaffRecordRead;
        PeopleListScreen list = new(() => this._staff.Client, this._can, this._time);
        StaffRecordScreen record = this.Screen();
        PersonAddForm add = new(() => this._staff.Client, static () => null, this._can, static () => true);
        PersonMerge merge = new(() => this._staff.Client, this._can, static () => true, this._time);

        await list.LoadAsync().ConfigureAwait(true);
        await record.LoadAsync(Guid.CreateVersion7()).ConfigureAwait(true);
        await record.LoadAccountAsync(Guid.CreateVersion7()).ConfigureAwait(true);
        add.Open();
        _ = await add.SubmitAsync().ConfigureAwait(true);
        await merge.OpenAsync(new MergeSide(Guid.CreateVersion7(), Guid.Empty, "Lan", "", "", "", null)).ConfigureAwait(true);

        Assert.Empty(this._staff.Client.ReceivedCalls());
    }

    private static PersonRow Row(string name)
        => new(Guid.CreateVersion7(), Guid.Empty, name, "", "", "", "", "", "", 0, 0, default, null);

    private StaffRecordScreen Screen() => new(() => this._staff.Client, this._can, static () => true, this._time);

    private async Task<StaffRecordScreen> OpenAsync(Guid id)
    {
        StaffRecordScreen screen = this.Screen();
        await screen.LoadAsync(id).ConfigureAwait(true);
        return screen;
    }

    private async Task<StaffRecordScreen> EditingPhoneAsync(string phone)
    {
        StaffRecordScreen screen = await this.OpenAsync(this._staff.Add("Lan").RecordId).ConfigureAwait(true);
        screen.EditPersonal();
        screen.Personal!.Draft = screen.Personal.Draft with { Phone = phone };
        return screen;
    }
}

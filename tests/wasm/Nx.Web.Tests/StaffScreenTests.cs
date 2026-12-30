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
using Nx.Contracts.Identity.StaffRecords;
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests;

/// <summary>The rules of the staff record screens that need no page.</summary>
public sealed class StaffScreenTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 3, 10, 12, 0, 0, TimeSpan.Zero));
    private readonly StaffFake _staff = new(Substitute.For<IStaffRecordSocketClient>());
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
        StaffRecordRow row = new(Guid.CreateVersion7(), "An", string.Empty, string.Empty, string.Empty, 0, leaving, true, contract, default);

        StaffMarks marks = StaffMarks.Of(row, 20260310);

        Assert.Equal((expiring, expired, left), (marks.Expiring, marks.Expired, marks.Left));
    }

    [Theory]
    [InlineData("members", StaffEmploymentFilter.Working, false, 0)]
    [InlineData("members?work=left&missing=1&contract=30", StaffEmploymentFilter.Left, true, 30)]
    [InlineData("members?work=all&contract=60", StaffEmploymentFilter.All, false, 60)]
    [InlineData("members?work=nobody&contract=45&q=An", StaffEmploymentFilter.Working, false, 0)]
    public void Filters_AreFixedKeywordsOfTheAddress(string address, StaffEmploymentFilter work, bool missing, int days)
    {
        StaffListFilter filter = StaffListFilter.FromAddress(address);

        Assert.Equal(new StaffListFilter(work, missing, days), filter);
        Assert.Equal(filter, StaffListFilter.FromAddress("members" + filter.ToQueryString()));
    }

    [Fact]
    public async Task List_SendsSearchAndFilters_AndLoadsMoreAfterTheCursor()
    {
        IStaffRecordSocketClient client = Substitute.For<IStaffRecordSocketClient>();
        StaffRecordRow an = new(Guid.CreateVersion7(), "An", "", "", "", 0, 0, false, 0, default);
        StaffRecordRow binh = an with { RecordId = Guid.CreateVersion7(), Name = "Binh" };
        _ = client.ListAsync(default!, default).ReturnsForAnyArgs(
            Task.FromResult((OpStatus.Ok, (StaffRecordPage?)new StaffRecordPage(default, [an], true, "An", an.RecordId))),
            Task.FromResult((OpStatus.Ok, (StaffRecordPage?)new StaffRecordPage(default, [an, binh], false, "", Guid.Empty))));
        StaffListScreen screen = new(() => client, this._can, this._time);

        await screen.ShowAsync(new StaffListFilter(StaffEmploymentFilter.Left, true, 30)).ConfigureAwait(true);
        Assert.True(screen.HasMore);
        await screen.LoadMoreAsync().ConfigureAwait(true);

        Assert.Equal(["An", "Binh"], screen.Rows.Select(static r => r.Name));
        Assert.False(screen.HasMore);
        _ = client.Received(1).ListAsync(new StaffRecordQuery("", StaffEmploymentFilter.Left, true, 30, false, "An", an.RecordId), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task List_AnOldAnswerDoesNotOverwriteANewQuestion_AndAClearedListTakesNone()
    {
        IStaffRecordSocketClient client = Substitute.For<IStaffRecordSocketClient>();
        TaskCompletionSource<(OpStatus, StaffRecordPage?)> old = new();
        TaskCompletionSource<(OpStatus, StaffRecordPage?)> late = new();
        StaffRecordRow row = new(Guid.CreateVersion7(), "New", "", "", "", 0, 0, false, 0, default);
        _ = client.ListAsync(default!, default).ReturnsForAnyArgs(
            old.Task,
            Task.FromResult((OpStatus.Ok, (StaffRecordPage?)new StaffRecordPage(default, [row], false, "", Guid.Empty))),
            late.Task);
        StaffListScreen screen = new(() => client, this._can, this._time);
        Task first = screen.LoadAsync();
        await screen.ShowAsync(new StaffListFilter(StaffEmploymentFilter.All)).ConfigureAwait(true);

        old.SetResult((OpStatus.Ok, new StaffRecordPage(default, [row with { RecordId = Guid.CreateVersion7(), Name = "Old" }], false, "", Guid.Empty)));
        await first.ConfigureAwait(true);
        Assert.Equal(["New"], screen.Rows.Select(static r => r.Name));

        Task third = screen.LoadAsync();
        screen.Clear();
        late.SetResult((OpStatus.Ok, new StaffRecordPage(default, [row], false, "", Guid.Empty)));
        await third.ConfigureAwait(true);
        Assert.Empty(screen.Rows);
    }

    [Fact]
    public async Task Records_AreAskedInPartsOfAHundred_AndAFailedPartIsUnknownUntilRetried()
    {
        IStaffRecordSocketClient client = Substitute.For<IStaffRecordSocketClient>();
        Guid[] ids = [.. Enumerable.Range(0, 250).Select(static _ => Guid.CreateVersion7())];
        List<int> sizes = [];
        bool fail = true;
        _ = client.FindByAccountsAsync(default!, default).ReturnsForAnyArgs(call =>
        {
            Guid[] part = call.ArgAt<Guid[]>(0);
            sizes.Add(part.Length);
            return Task.FromResult<(OpStatus, IReadOnlyList<StaffAccountRecord>)>(fail && sizes.Count == 2 ? (OpStatus.Fault, []) : (OpStatus.Ok, []));
        });
        StaffAccountRecords records = new(() => client, this._can);

        await records.EnsureAsync(ids).ConfigureAwait(true);

        Assert.Equal([100, 100, 50], sizes);
        Assert.True(records.HasFailures);
        Assert.Equal(StaffAccountState.None, records.StateOf(ids[0]));
        Assert.Equal(StaffAccountState.Unknown, records.StateOf(ids[150]));
        Assert.Equal(StaffAccountState.None, records.StateOf(ids[249]));

        fail = false;
        await records.RetryAsync().ConfigureAwait(true);

        Assert.False(records.HasFailures);
        Assert.Equal(StaffAccountState.None, records.StateOf(ids[150]));
    }

    [Fact]
    public async Task Records_HeldAnswersBringNothingBackAfterClear()
    {
        IStaffRecordSocketClient client = Substitute.For<IStaffRecordSocketClient>();
        TaskCompletionSource<(OpStatus, IReadOnlyList<StaffAccountRecord>)> held = new();
        _ = client.FindByAccountsAsync(default!, default).ReturnsForAnyArgs(held.Task);
        StaffAccountRecords records = new(() => client, this._can);
        Guid id = Guid.CreateVersion7();
        Task asked = records.EnsureAsync([id]);

        records.Clear();
        held.SetResult((OpStatus.Ok, [new StaffAccountRecord(id, Guid.CreateVersion7())]));
        await asked.ConfigureAwait(true);

        Assert.Equal(StaffAccountState.Unknown, records.StateOf(id));
    }

    [Fact]
    public async Task Create_ShowsTheNameakesFirst_ThenMakesOneRecordAndLinksIt()
    {
        _ = this._staff.Add("Lan");
        StaffCreateFlow flow = new(() => this._staff.Client, this._can);
        Guid account = Guid.CreateVersion7();
        flow.Open("Lan", account);

        Assert.Null(await flow.SubmitAsync().ConfigureAwait(true));
        _ = Assert.Single(flow.Matches);
        StaffCreated? created = await flow.SubmitAsync().ConfigureAwait(true);

        Assert.NotNull(created);
        Assert.Null(created.LinkErrorKey);
        Assert.Equal(2, this._staff.Records.Count);
        Assert.Equal(account, this._staff[created.RecordId].AccountMemberId);
    }

    [Fact]
    public async Task Create_WhoseLinkIsRefused_OpensTheRecord_AndNeverMakesASecond()
    {
        Guid account = Guid.CreateVersion7();
        _ = this._staff.Add("Binh", account);
        StaffCreateFlow flow = new(() => this._staff.Client, this._can);
        flow.Open("Lan", account);

        StaffCreated? created = await flow.SubmitAsync().ConfigureAwait(true);

        Assert.NotNull(created);
        Assert.Equal(StaffLinking.AccountTaken, created.LinkErrorKey);
        Assert.False(flow.IsOpen);
        Assert.Null(await flow.SubmitAsync().ConfigureAwait(true));
        _ = this._staff.Client.ReceivedWithAnyArgs(1).CreateAsync(default, default!, default);
        (Guid refused, string? why) = StaffAddresses.Refused(StaffAddresses.Created(created));
        Assert.Equal((account, StaffLinking.AccountTaken), (refused, why));
    }

    [Fact]
    public async Task Create_AfterAnAnswerWasLost_SendsTheSameId()
    {
        List<Guid> ids = [];
        _ = this._staff.Client.CreateAsync(default, default!, default).ReturnsForAnyArgs(call =>
        {
            ids.Add(call.ArgAt<Guid>(0));
            return Task.FromResult(ids.Count == 1 ? OpStatus.Fault : OpStatus.Ok);
        });
        StaffCreateFlow flow = new(() => this._staff.Client, this._can);
        flow.Open("Lan");

        Assert.Null(await flow.SubmitAsync().ConfigureAwait(true));
        Assert.NotNull(await flow.SubmitAsync().ConfigureAwait(true));

        Assert.Equal(2, ids.Count);
        Assert.Equal(ids[0], ids[1]);
    }

    [Fact]
    public async Task Create_RenamedAfterAnAnswerWasLost_LeavesOneRecordWithTheNewName()
    {
        int sends = 0;
        _ = this._staff.Client.CreateAsync(default, default!, default).ReturnsForAnyArgs(call =>
        {
            // The server stores the first send and its answer is lost; a repeat of the id changes nothing.
            if (++sends == 1 && call.ArgAt<string?>(1) is { } name)
            {
                Guid id = call.ArgAt<Guid>(0);
                this._staff[id] = StaffFake.Snapshot(id, name);
                return Task.FromResult(OpStatus.Fault);
            }

            return Task.FromResult(OpStatus.Ok);
        });
        StaffCreateFlow flow = new(() => this._staff.Client, this._can);
        flow.Open("Lan");
        Assert.Null(await flow.SubmitAsync().ConfigureAwait(true));

        flow.Name = "Mai";
        StaffCreated? created = await flow.SubmitAsync().ConfigureAwait(true);

        Assert.NotNull(created);
        Assert.Equal("Mai", Assert.Single(this._staff.Records).Personal.Name);
    }

    [Fact]
    public async Task List_AppliesNoAnswerThatArrivesAfterTheRightWent()
    {
        bool reads = true;
        TaskCompletionSource<(OpStatus, StaffRecordPage?)> held = new();
        _ = this._staff.Client.ListAsync(default!, default).ReturnsForAnyArgs(held.Task);
        StaffListScreen list = new(() => this._staff.Client, _ => reads, TimeProvider.System);
        Task loading = list.LoadAsync();

        reads = false;
        held.SetResult((OpStatus.Ok, new StaffRecordPage(
            default, [new StaffRecordRow(Guid.CreateVersion7(), "Lan", "", "", "", default, 0, false, 0, default)], false, string.Empty, Guid.Empty)));
        await loading.ConfigureAwait(true);

        Assert.Empty(list.Rows);
    }

    [Theory]
    [InlineData(OpStatus.Conflict, "Staff_Error_AccountTaken")]
    [InlineData(OpStatus.NotFound, "Staff_Error_LinkGone")]
    public async Task Linking_GivesEachRefusalItsOwnSentence(OpStatus answer, string key)
    {
        StaffRecordSnapshot record = this._staff.Add("Lan");
        _ = this._staff.Client.SetAccountAsync(default, default, default, default).ReturnsForAnyArgs(Task.FromResult(answer));

        Assert.Equal(key, await StaffLinking.LinkAsync(this._staff.Client, record.RecordId, Guid.CreateVersion7()).ConfigureAwait(true));
    }

    [Fact]
    public async Task Linking_ARecordThatHasAnotherAccount_SaysSo_AndSendsNothing()
    {
        StaffRecordSnapshot record = this._staff.Add("Lan", Guid.CreateVersion7());

        Assert.Equal("Staff_Error_RecordTaken", await StaffLinking.LinkAsync(this._staff.Client, record.RecordId, Guid.CreateVersion7()).ConfigureAwait(true));
        _ = this._staff.Client.DidNotReceiveWithAnyArgs().SetAccountAsync(default, default, default, default);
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
        StaffRecordScreen screen = new(() => this._staff.Client, this._can, this._time);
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
        StaffListScreen list = new(() => this._staff.Client, this._can, this._time);
        StaffRecordScreen record = new(() => this._staff.Client, this._can, this._time);
        StaffAccountRecords accounts = new(() => this._staff.Client, this._can);
        StaffCreateFlow flow = new(() => this._staff.Client, this._can);

        await list.LoadAsync().ConfigureAwait(true);
        await record.LoadAsync(Guid.CreateVersion7()).ConfigureAwait(true);
        await accounts.EnsureAsync([Guid.CreateVersion7()]).ConfigureAwait(true);
        flow.Open("Lan");
        _ = await flow.SubmitAsync().ConfigureAwait(true);

        Assert.Empty(this._staff.Client.ReceivedCalls());
    }

    private async Task<StaffRecordScreen> OpenAsync(Guid id)
    {
        StaffRecordScreen screen = new(() => this._staff.Client, this._can, this._time);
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

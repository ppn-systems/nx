// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Domain.Identity;
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests;

/// <summary>Protected values, rows, leaving and deletion of one person, as the screen holds them.</summary>
public sealed class StaffDetailsScreenTests
{
    private const string Number = "079000000001";

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 3, 10, 12, 0, 0, TimeSpan.Zero));
    private readonly StaffFake _staff = new(Substitute.For<IStaffRecordSocketClient>());
    private readonly System.Collections.Generic.HashSet<string> _rights = new(StringComparer.Ordinal)
    {
        AdminPermissions.StaffRecordRead, AdminPermissions.StaffRecordManage, AdminPermissions.StaffRecordReveal,
    };

    private bool _admin = true;

    [Theory]
    [InlineData("time")]
    [InlineData("hide")]
    [InlineData("form")]
    [InlineData("right")]
    [InlineData("forget")]
    public async Task AnOpenedValue_Goes_AndTheAnswerThatArrivesAfterIsDropped(string way)
    {
        Guid id = this.Person();
        StaffRecordScreen screen = await this.OpenAsync(id).ConfigureAwait(true);

        // Shown, then gone.
        await screen.RevealAsync(StaffProtectedField.IdNumber).ConfigureAwait(true);
        Assert.Equal(Number, screen.Revealed!.Value);
        this.Go(screen, way);
        Assert.Null(screen.Revealed);

        // Still on its way when the same happens.
        _ = this._rights.Add(AdminPermissions.StaffRecordReveal);
        await screen.LoadAsync(id).ConfigureAwait(true);
        TaskCompletionSource<StaffRevealOutcome> held = this.Hold();
        Task asked = screen.RevealAsync(StaffProtectedField.IdNumber);
        if (way == "time")
        {
            // The countdown starts with the answer, so a slow one is not cut short.
            this._time.Advance(TimeSpan.FromMinutes(5));
            held.SetResult(new StaffRevealOutcome(OpStatus.Ok, Number, []));
            await asked.ConfigureAwait(true);
            Assert.Equal(Number, screen.Revealed!.Value);
            return;
        }

        this.Go(screen, way);
        held.SetResult(new StaffRevealOutcome(OpStatus.Ok, Number, []));
        await asked.ConfigureAwait(true);

        Assert.Null(screen.Revealed);
        Assert.Equal(StaffProtectedField.NotGiven, screen.Revealing);
        _ = this._staff.Client.ReceivedWithAnyArgs(2).RevealAsync(default, default, default);
    }

    [Fact]
    public async Task TheCountdown_StandsOnTheTimeOfTheAnswer_EvenWhenNoTimerRuns()
    {
        StaffRecordScreen screen = new(() => this._staff.Client, this._rights.Contains, () => this._admin, new HeldTimers(this._time));
        await screen.LoadAsync(this.Person()).ConfigureAwait(true);
        await screen.RevealAsync(StaffProtectedField.IdNumber).ConfigureAwait(true);

        this._time.Advance(StaffRecordScreen.RevealDuration - TimeSpan.FromSeconds(1));
        Assert.NotNull(screen.Revealed);
        this._time.Advance(TimeSpan.FromSeconds(1));
        Assert.Null(screen.Revealed);
        Assert.Null(typeof(StaffRecordScreen).GetField("_revealed", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(screen));
    }

    [Fact]
    public async Task ASecondPress_AndAFailedAnswer_SendNothingMore()
    {
        StaffRecordScreen screen = await this.OpenAsync(this.Person()).ConfigureAwait(true);
        TaskCompletionSource<StaffRevealOutcome> held = this.Hold();

        Task first = screen.RevealAsync(StaffProtectedField.IdNumber);
        await screen.RevealAsync(StaffProtectedField.IdNumber).ConfigureAwait(true);
        held.SetException(new TimeoutException());
        await first.ConfigureAwait(true);
        this._time.Advance(TimeSpan.FromMinutes(10));

        Assert.NotNull(screen.RevealErrorKey);
        _ = this._staff.Client.ReceivedWithAnyArgs(1).RevealAsync(default, default, default);
    }

    [Fact]
    public async Task OnlyAnEnteredValue_OfThoseWhoMayReveal_CanBeAsked()
    {
        Guid id = this._staff.Add("Lan").RecordId;
        StaffRecordScreen screen = await this.OpenAsync(id).ConfigureAwait(true);
        Assert.False(screen.MayReveal(StaffProtectedField.IdNumber));

        this._staff.Enter(id, StaffProtectedField.IdNumber, Number);
        _ = this._rights.Remove(AdminPermissions.StaffRecordReveal);
        await screen.LoadAsync(id).ConfigureAwait(true);
        await screen.RevealAsync(StaffProtectedField.IdNumber).ConfigureAwait(true);

        _ = this._staff.Client.DidNotReceiveWithAnyArgs().RevealAsync(default, default, default);
    }

    [Theory]
    [InlineData(StaffProtectionState.NoKey)]
    [InlineData(StaffProtectionState.WrongKey)]
    public async Task WithoutProtection_NothingProtectedIsSent_AndTheRestIsSaved(StaffProtectionState state)
    {
        Guid id = this.Person();
        this._staff[id] = this._staff[id] with { Protection = state };
        StaffRecordScreen screen = await this.OpenAsync(id).ConfigureAwait(true);
        Assert.False(screen.MayReveal(StaffProtectedField.IdNumber));

        screen.EditPapers();
        screen.IdNumber!.Action = StaffValueAction.Set;
        screen.IdNumber.Text = "1";
        screen.Papers!.Draft = screen.Papers.Draft with { IssuePlace = "Đà Nẵng" };
        await screen.SaveAsync().ConfigureAwait(true);

        Assert.Equal(("Đà Nẵng", Number), (screen.Record!.Papers.IssuePlace, this._staff.Secret(id, StaffProtectedField.IdNumber)));
    }

    [Theory]
    [InlineData("keep")]
    [InlineData("set")]
    [InlineData("clear")]
    public async Task AProtectedField_ReachesTheServerAsChosen(string action)
    {
        Guid id = this.Person();
        this._staff.Enter(id, StaffProtectedField.TaxCode, "T1");
        this._staff.Enter(id, StaffProtectedField.AccountNumber, "A1");
        Guid row = this._staff.EnterSalary(id, 7_000_000);
        StaffRecordScreen screen = await this.OpenAsync(id).ConfigureAwait(true);
        StaffValueAction chosen = action == "set" ? StaffValueAction.Set : action == "clear" ? StaffValueAction.Clear : StaffValueAction.Keep;
        string typed = action == "set" ? "222" : string.Empty;

        screen.EditPapers();
        (screen.IdNumber!.Action, screen.IdNumber.Text) = (chosen, typed);
        await screen.SaveAsync().ConfigureAwait(true);
        screen.EditPayInsurance();
        (screen.TaxCode!.Action, screen.TaxCode.Text) = (chosen, typed);
        (screen.AccountNumber!.Action, screen.AccountNumber.Text) = (chosen, typed);
        await screen.SaveAsync().ConfigureAwait(true);
        screen.EditPay(row);
        StaffPayForm pay = Assert.IsType<StaffPayForm>(screen.Row);
        Assert.Equal(string.Empty, pay.Salary.Text);
        (pay.Salary.Action, pay.Salary.Text, pay.PayGrade) = (chosen, typed, "B2");
        await screen.SaveRowAsync().ConfigureAwait(true);

        string? expected = action == "set" ? "222" : action == "clear" ? null : Number;
        Assert.Equal(expected, this._staff.Secret(id, StaffProtectedField.IdNumber));
        Assert.Equal(action == "keep" ? "T1" : expected, this._staff.Secret(id, StaffProtectedField.TaxCode));
        Assert.Equal(action == "keep" ? "A1" : expected, this._staff.Secret(id, StaffProtectedField.AccountNumber));
        Assert.Equal(action != "clear", Assert.Single(screen.Record!.Pay).HasSalary);
        Assert.Equal(action == "set" ? 222 : 7_000_000, this._staff.Salary(row));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFormWithAProtectedField_ForgetsWhatWasTyped(bool cancelled)
    {
        StaffRecordScreen screen = await this.OpenAsync(this.Person()).ConfigureAwait(true);
        screen.EditPapers();
        StaffSecretForm typed = screen.IdNumber!;
        (typed.Action, typed.Text) = (StaffValueAction.Set, "999");

        if (cancelled)
        {
            screen.Cancel();
        }
        else
        {
            screen.Forget();
        }

        Assert.Equal(string.Empty, typed.Text);
        Assert.Null(screen.IdNumber);
    }

    [Fact]
    public async Task LosingTheRightToManage_EmptiesTheOpenForm()
    {
        StaffRecordScreen screen = await this.OpenAsync(this.Person()).ConfigureAwait(true);
        screen.EditPay();
        StaffSecretForm typed = Assert.IsType<StaffPayForm>(screen.Row).Salary;
        typed.Text = "5000000";

        _ = this._rights.Remove(AdminPermissions.StaffRecordManage);
        screen.FollowRights();

        Assert.Equal(string.Empty, typed.Text);
        Assert.Null(screen.Row);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AStaleAnswerOnAProtectedWrite_IsNotSentAgain_AndTheTypedValueStays(bool section)
    {
        Guid id = this.Person();
        StaffRecordScreen screen = await this.OpenAsync(id).ConfigureAwait(true);
        if (section)
        {
            screen.EditPapers();
            (screen.IdNumber!.Action, screen.IdNumber.Text) = (StaffValueAction.Set, "999");
        }
        else
        {
            screen.EditPay();
            StaffPayForm pay = Assert.IsType<StaffPayForm>(screen.Row);
            (pay.EffectiveDate, pay.Salary.Text) = (20260101, "999");
        }

        this._staff.Change(id, static r => r with { Work = r.Work with { Position = "Theirs" } });
        await (section ? screen.SaveAsync() : screen.SaveRowAsync()).ConfigureAwait(true);

        Assert.Equal("Staff_Error_StaleProtected", screen.ActionErrorKey);
        Assert.Equal("999", section ? screen.IdNumber!.Text : Assert.IsType<StaffPayForm>(screen.Row).Salary.Text);
        _ = this._staff.Client.ReceivedWithAnyArgs(section ? 1 : 0).SavePapersAsync(default, default, default!, default);
        _ = this._staff.Client.ReceivedWithAnyArgs(section ? 0 : 1).SavePayAsync(default, default, default!, default);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AStaleAnswerOnADeletion_IsNotSentAgain(bool record)
    {
        Guid id = this.Person();
        Guid row = this._staff.EnterSalary(id, 1);
        this._staff[id] = this._staff[id] with { RetentionOver = true };
        StaffRecordScreen screen = await this.OpenAsync(id).ConfigureAwait(true);
        if (record)
        {
            screen.AskDelete();
        }
        else
        {
            screen.AskDeleteRow(StaffRowKind.Pay, row);
        }

        this._staff.Change(id, static r => r with { Work = r.Work with { Position = "Theirs" } });
        await (record ? screen.DeleteAsync() : screen.DeleteRowAsync()).ConfigureAwait(true);

        Assert.Equal("Staff_Error_StaleRemoval", screen.ActionErrorKey);
        _ = Assert.Single(this._staff.Records);
        _ = Assert.Single(this._staff.Records.Single().Pay);
    }

    [Theory]
    [InlineData(StaffRowKind.Contract)]
    [InlineData(StaffRowKind.Pay)]
    [InlineData(StaffRowKind.Event)]
    [InlineData(StaffRowKind.Year)]
    public async Task ARow_IsAdded_Corrected_AndDeleted(StaffRowKind kind)
    {
        Guid id = this._staff.Add("Lan").RecordId;
        StaffRecordScreen screen = await this.OpenAsync(id).ConfigureAwait(true);

        this.Fill(screen, kind, default, "A");
        await screen.SaveRowAsync().ConfigureAwait(true);
        Guid row = Rows(screen.Record!, kind).Single();
        this.Fill(screen, kind, row, "B");
        await screen.SaveRowAsync().ConfigureAwait(true);
        Assert.Null(screen.ActionErrorKey);
        Assert.Equal(row, Rows(screen.Record!, kind).Single());

        screen.AskDeleteRow(kind, row);
        await screen.DeleteRowAsync().ConfigureAwait(true);

        Assert.Empty(Rows(screen.Record!, kind));
    }

    [Theory]
    [InlineData(StaffRowKind.Contract)]
    [InlineData(StaffRowKind.Pay)]
    [InlineData(StaffRowKind.Event)]
    [InlineData(StaffRowKind.Year)]
    public async Task AnAddedRowWhoseAnswerWasLost_IsOneRowAfterSavingAgain(StaffRowKind kind)
    {
        Guid id = this._staff.Add("Lan").RecordId;
        StaffRecordScreen screen = await this.OpenAsync(id).ConfigureAwait(true);
        this.Lose();

        this.Fill(screen, kind, default, "A");
        await screen.SaveRowAsync().ConfigureAwait(true);
        if (screen.Row is not null)
        {
            await screen.SaveRowAsync().ConfigureAwait(true);
        }

        _ = Assert.Single(Rows(this._staff[id], kind));
    }

    [Fact]
    public async Task AnAddedAnnexWhoseAnswerWasLost_IsOneRow()
    {
        Guid id = this._staff.Add("Lan").RecordId;
        StaffRecordScreen screen = await this.OpenAsync(id).ConfigureAwait(true);
        this.Fill(screen, StaffRowKind.Contract, default, "HĐ-1");
        await screen.SaveRowAsync().ConfigureAwait(true);
        this.Lose();

        screen.AddAnnex(screen.Record!.Contracts.Single().RowId);
        StaffContractForm annex = Assert.IsType<StaffContractForm>(screen.Row);
        (annex.Number, annex.SigningDate) = ("PL-1", 20260201);
        await screen.SaveRowAsync().ConfigureAwait(true);
        if (screen.Row is not null)
        {
            await screen.SaveRowAsync().ConfigureAwait(true);
        }

        Assert.Equal(2, this._staff[id].Contracts.Count);
    }

    [Fact]
    public async Task DeletingAContract_TakesItsAnnexes_AndTheQuestionNamesThem()
    {
        StaffRecordScreen screen = await this.OpenAsync(this._staff.Add("Lan").RecordId).ConfigureAwait(true);
        this.Fill(screen, StaffRowKind.Contract, default, "HĐ-1");
        await screen.SaveRowAsync().ConfigureAwait(true);
        Guid contract = screen.Record!.Contracts.Single().RowId;
        screen.AddAnnex(contract);
        StaffContractForm annex = Assert.IsType<StaffContractForm>(screen.Row);
        (annex.Number, annex.SigningDate) = ("PL-1", 20260201);
        await screen.SaveRowAsync().ConfigureAwait(true);

        screen.AskDeleteRow(StaffRowKind.Contract, contract);
        Assert.Equal("PL-1", Assert.Single(screen.RowDeletion!.Annexes(screen.Record!)).Number);
        await screen.DeleteRowAsync().ConfigureAwait(true);

        Assert.Empty(screen.Record!.Contracts);
    }

    [Fact]
    public async Task AnUnchosenTypeAndKind_AndEmptyFigures_AreNotSentAsZero()
    {
        StaffRecordScreen screen = await this.OpenAsync(this._staff.Add("Lan").RecordId).ConfigureAwait(true);

        screen.EditContract();
        Assert.IsType<StaffContractForm>(screen.Row).SigningDate = 20260101;
        await screen.SaveRowAsync().ConfigureAwait(true);
        Assert.Equal("Staff_Error_ContractType", screen.ActionErrorKey);
        screen.Cancel();
        screen.EditEvent();
        (Assert.IsType<StaffEventForm>(screen.Row).Date, ((StaffEventForm)screen.Row!).Text) = (20260101, "x");
        await screen.SaveRowAsync().ConfigureAwait(true);
        Assert.Equal("Staff_Error_EventKind", screen.ActionErrorKey);
        screen.Cancel();
        screen.EditYear();
        StaffYearForm year = Assert.IsType<StaffYearForm>(screen.Row);
        year.Year = "2025";
        await screen.SaveRowAsync().ConfigureAwait(true);
        Assert.Equal("Staff_Error_FiguresNeeded", screen.ActionErrorKey);

        _ = this._staff.Client.DidNotReceiveWithAnyArgs().SaveContractAsync(default, default, default!, default);
        _ = this._staff.Client.DidNotReceiveWithAnyArgs().SaveEventAsync(default, default, default!, default);
        _ = this._staff.Client.DidNotReceiveWithAnyArgs().SaveYearAsync(default, default, default!, default);

        // A typed zero is a figure.
        (year.DaysOff, year.Overtime) = ("0", "0");
        await screen.SaveRowAsync().ConfigureAwait(true);
        Assert.Equal(0, Assert.Single(screen.Record!.Years).DaysOffTenths);
    }

    [Theory]
    [InlineData("7,5")]
    [InlineData("7.5")]
    public async Task ACommaAndAPoint_AreTheSameDecimal(string typed)
    {
        StaffRecordScreen screen = await this.OpenAsync(this._staff.Add("Lan").RecordId).ConfigureAwait(true);
        screen.EditYear();
        StaffYearForm year = Assert.IsType<StaffYearForm>(screen.Row);
        (year.Year, year.DaysOff, year.Overtime) = ("2025", typed, typed);

        await screen.SaveRowAsync().ConfigureAwait(true);

        Assert.Equal((75, 75), (screen.Record!.Years[0].DaysOffTenths, screen.Record.Years[0].OvertimeTenths));
    }

    [Fact]
    public async Task AYearAlreadyThere_IsSaidBeforeItIsSent()
    {
        StaffRecordScreen screen = await this.OpenAsync(this._staff.Add("Lan").RecordId).ConfigureAwait(true);
        this.Fill(screen, StaffRowKind.Year, default, "A");
        await screen.SaveRowAsync().ConfigureAwait(true);

        this.Fill(screen, StaffRowKind.Year, default, "A");
        await screen.SaveRowAsync().ConfigureAwait(true);

        Assert.Equal("Staff_Error_YearThere", screen.ActionErrorKey);
        _ = this._staff.Client.ReceivedWithAnyArgs(1).SaveYearAsync(default, default, default!, default);
    }

    [Fact]
    public async Task AtTheLimit_NoRowIsSent()
    {
        Guid id = this._staff.Add("Lan").RecordId;
        this._staff[id] = this._staff[id] with
        {
            Events = [.. Enumerable.Range(0, StaffLimits.MaxEvents).Select(static _ => new StaffEvent(Guid.CreateVersion7(), StaffEventKind.Training, 20260101, "x"))],
        };
        StaffRecordScreen screen = await this.OpenAsync(id).ConfigureAwait(true);

        this.Fill(screen, StaffRowKind.Event, default, "A");
        await screen.SaveRowAsync().ConfigureAwait(true);

        Assert.Equal("Staff_Limit_Events", screen.ActionErrorKey);
        _ = this._staff.Client.DidNotReceiveWithAnyArgs().SaveEventAsync(default, default, default!, default);
    }

    [Fact]
    public void TheLimitsOfThePortal_AreThoseOfTheServer()
    {
        Assert.Equal(
            (StaffRecordPolicy.MaxCode, StaffRecordPolicy.MaxText, StaffRecordPolicy.MaxLongText, StaffRecordPolicy.MaxContracts, StaffRecordPolicy.MaxPayRows,
                StaffRecordPolicy.MaxEvents, StaffRecordPolicy.MaxYears),
            (StaffLimits.MaxCode, StaffLimits.MaxText, StaffLimits.MaxLongText, StaffLimits.MaxContracts, StaffLimits.MaxPayRows,
                StaffLimits.MaxEvents, StaffLimits.MaxYears));
        Assert.Equal(
            (StaffRecordPolicy.MaxSalary, StaffRecordPolicy.MaxDaysOffTenths, StaffRecordPolicy.MaxOvertimeTenths, StaffRecordPolicy.MinYear,
                StaffRecordPolicy.MaxYear, StaffRecordPolicy.MaxRetentionMonths),
            (StaffLimits.MaxSalary, StaffLimits.MaxDaysOffTenths, StaffLimits.MaxOvertimeTenths, StaffLimits.MinYear, StaffLimits.MaxYear,
                StaffLimits.MaxRetentionMonths));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Leaving_IsSet_Corrected_AndTakenBack_UnlessHeld(bool held)
    {
        Guid id = this._staff.Add("Lan").RecordId;
        StaffRecordScreen screen = await this.OpenAsync(id).ConfigureAwait(true);
        await LeaveAsync(screen, 20260301, "Chuyển nhà").ConfigureAwait(true);
        await LeaveAsync(screen, 20260302, "Chuyển nhà").ConfigureAwait(true);
        Assert.Equal(20260302, this._staff[id].Leaving.Date);

        this._staff.Held = held;
        await LeaveAsync(screen, 0, string.Empty).ConfigureAwait(true);

        Assert.Equal(held ? 20260302 : 0, this._staff[id].Leaving.Date);
        Assert.Equal(held ? "Staff_Error_Hold" : null, screen.ActionErrorKey);
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("keep")]
    [InlineData("held")]
    public async Task APersonWithoutAnAccountWhoLeft_HasTheContactDataEmptiedOnlyWhenAsked(string answer)
    {
        Guid id = this._staff.Add("Lan").RecordId;
        this._staff[id] = this._staff[id] with { Personal = this._staff[id].Personal with { Phone = "0900000000" } };
        StaffRecordScreen screen = await this.OpenAsync(id).ConfigureAwait(true);

        await LeaveAsync(screen, 20260301, string.Empty).ConfigureAwait(true);
        Assert.True(screen.OffersEmptyContacts);
        _ = this._staff.Client.DidNotReceiveWithAnyArgs().SavePersonalAsync(default, default, default!, default);
        if (answer == "keep")
        {
            screen.KeepContacts();
        }
        else
        {
            if (answer == "held")
            {
                _ = this._staff.Client.SavePersonalAsync(default, default, default!, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Conflict));
            }

            await screen.EmptyContactsAsync().ConfigureAwait(true);
        }

        Assert.Equal(answer == "empty" ? string.Empty : "0900000000", this._staff[id].Personal.Phone);
        Assert.Equal(answer == "held" ? "Staff_Error_Hold" : null, screen.ActionErrorKey);
    }

    [Theory]
    [InlineData("row")]
    [InlineData("insurance")]
    [InlineData("expiry")]
    public async Task ARemovalUnderALegalHold_SaysSo(string what)
    {
        Guid id = this._staff.Add("Lan").RecordId;
        Guid row = Guid.CreateVersion7();
        this._staff[id] = this._staff[id] with
        {
            PayInsurance = new StaffPayInsurance(StaffSocialInsurance.Yes, 20250101, false, string.Empty, false),
            Contracts = [new StaffContract(row, default, StaffContractType.FixedTerm, "HĐ-1", 20260101, 20261231)],
        };
        StaffRecordScreen screen = await this.OpenAsync(id).ConfigureAwait(true);
        _ = this._staff.Client.SavePayInsuranceAsync(default, default, default!, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Conflict));
        _ = this._staff.Client.SaveContractAsync(default, default, default!, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Conflict));
        this._staff.Held = true;

        if (what == "row")
        {
            screen.AskDeleteRow(StaffRowKind.Contract, row);
            await screen.DeleteRowAsync().ConfigureAwait(true);
        }
        else if (what == "insurance")
        {
            screen.EditPayInsurance();
            screen.PayInsurance!.Draft = screen.PayInsurance.Draft with { SocialInsurance = StaffSocialInsurance.No };
            await screen.SaveAsync().ConfigureAwait(true);
        }
        else
        {
            screen.EditContract(row);
            Assert.IsType<StaffContractForm>(screen.Row).Expiry = 0;
            await screen.SaveRowAsync().ConfigureAwait(true);
        }

        Assert.Equal(what == "row" ? "Staff_Error_HoldDelete" : "Staff_Error_Hold", screen.ActionErrorKey);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADeletionAllowed_RemovesTheRecord_AndOneAlreadyGoneCountsAsDone(bool gone)
    {
        Guid id = this._staff.Add("Lan").RecordId;
        this._staff[id] = this._staff[id] with { RetentionOver = true };
        StaffRecordScreen screen = await this.OpenAsync(id).ConfigureAwait(true);
        screen.AskDelete();
        if (gone)
        {
            this._staff.Remove(id);
        }

        Assert.True(await screen.DeleteAsync().ConfigureAwait(true));
        Assert.Empty(this._staff.Records);
    }

    [Theory]
    [InlineData(true, "Staff_Delete_Refused")]
    [InlineData(false, "Staff_Delete_NeedsAdmin")]
    public async Task ADeletionRefused_SaysWhy(bool held, string key)
    {
        Guid id = this._staff.Add("Lan").RecordId;
        this._staff[id] = this._staff[id] with { RetentionOver = true };
        StaffRecordScreen screen = await this.OpenAsync(id).ConfigureAwait(true);
        screen.AskDelete();
        this._staff.Held = held;
        if (!held)
        {
            _ = this._staff.Client.DeleteAsync(default, default, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Forbidden));
        }

        Assert.False(await screen.DeleteAsync().ConfigureAwait(true));
        Assert.Equal(key, screen.ActionErrorKey);
    }

    [Fact]
    public async Task WithoutTheRank_NothingCanBeDeleted()
    {
        this._admin = false;
        Guid id = this._staff.Add("Lan").RecordId;
        this._staff[id] = this._staff[id] with { RetentionOver = true };
        StaffRecordScreen screen = await this.OpenAsync(id).ConfigureAwait(true);

        screen.AskDelete();

        Assert.False(screen.CanDelete);
        Assert.False(screen.IsConfirmingDelete);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheRetentionFilter_StandsInTheAddressAsAKeyword(bool over)
    {
        StaffListFilter filter = StaffListFilter.FromAddress(over ? "members?retention=over" : "members");

        Assert.Equal(over, filter.RetentionOver);
        Assert.Equal(over, filter.ToQueryString().Contains("retention=over", StringComparison.Ordinal));
    }

    private static async Task LeaveAsync(StaffRecordScreen screen, int date, string reason)
    {
        screen.EditLeaving();
        screen.Leaving!.Draft = new StaffLeaving(date, reason);
        await screen.SaveAsync().ConfigureAwait(true);
    }

    private static System.Collections.Generic.IEnumerable<Guid> Rows(StaffRecordSnapshot record, StaffRowKind kind)
        => kind switch
        {
            StaffRowKind.Contract => record.Contracts.Select(static r => r.RowId),
            StaffRowKind.Pay => record.Pay.Select(static r => r.RowId),
            StaffRowKind.Event => record.Events.Select(static r => r.RowId),
            StaffRowKind.Year => record.Years.Select(static r => r.RowId),
            StaffRowKind.NotGiven or _ => throw new InvalidDataException(),
        };

    private void Fill(StaffRecordScreen screen, StaffRowKind kind, Guid row, string text)
    {
        switch (kind)
        {
            case StaffRowKind.Contract:
                screen.EditContract(row);
                StaffContractForm contract = (StaffContractForm)screen.Row!;
                (contract.Type, contract.Number, contract.SigningDate) = (StaffContractType.Indefinite, text, 20260101);
                break;
            case StaffRowKind.Pay:
                screen.EditPay(row);
                StaffPayForm pay = (StaffPayForm)screen.Row!;
                (pay.EffectiveDate, pay.PayGrade) = (20260101, text);
                break;
            case StaffRowKind.Event:
                screen.EditEvent(row);
                StaffEventForm entry = (StaffEventForm)screen.Row!;
                (entry.Kind, entry.Date, entry.Text) = (StaffEventKind.Training, 20260101, text);
                break;
            case StaffRowKind.Year:
                screen.EditYear(row);
                StaffYearForm year = (StaffYearForm)screen.Row!;
                (year.Year, year.DaysOff, year.Overtime) = ("2025", text == "A" ? "1" : "2", "0");
                break;
            case StaffRowKind.NotGiven:
            default:
                throw new InvalidDataException();
        }
    }

    // The write reaches the server, and its answer does not come back.
    private void Lose()
    {
        IStaffRecordSocketClient client = this._staff.Client;
        bool lost = false;
        Task<OpStatus> Once(NSubstitute.Core.CallInfo call, Guid recordId, long version, Func<StaffRecordSnapshot, StaffRecordSnapshot> write)
        {
            this._staff.Change(recordId, write);
            if (!lost)
            {
                lost = true;
                return Task.FromException<OpStatus>(new TimeoutException());
            }

            return Task.FromResult(OpStatus.Ok);
        }

        _ = client.SaveContractAsync(default, default, default!, default).ReturnsForAnyArgs(call => Once(call, call.ArgAt<Guid>(0), 0, r =>
            r with { Contracts = [.. r.Contracts.Where(x => x.RowId != call.ArgAt<StaffContract>(2).RowId), call.ArgAt<StaffContract>(2)] }));
        _ = client.SavePayAsync(default, default, default!, default).ReturnsForAnyArgs(call => Once(call, call.ArgAt<Guid>(0), 0, r =>
        {
            StaffPayEdit edit = call.ArgAt<StaffPayEdit>(2);
            return r with { Pay = [.. r.Pay.Where(x => x.RowId != edit.RowId), new StaffPayRow(edit.RowId, edit.EffectiveDate, false, edit.PayGrade)] };
        }));
        _ = client.SaveEventAsync(default, default, default!, default).ReturnsForAnyArgs(call => Once(call, call.ArgAt<Guid>(0), 0, r =>
            r with { Events = [.. r.Events.Where(x => x.RowId != call.ArgAt<StaffEvent>(2).RowId), call.ArgAt<StaffEvent>(2)] }));
        _ = client.SaveYearAsync(default, default, default!, default).ReturnsForAnyArgs(call => Once(call, call.ArgAt<Guid>(0), 0, r =>
            r with { Years = [.. r.Years.Where(x => x.RowId != call.ArgAt<StaffYear>(2).RowId), call.ArgAt<StaffYear>(2)] }));
    }

    /// <summary>A browser that holds every timer back.</summary>
    private sealed class HeldTimers(FakeTimeProvider clock) : TimeProvider
    {
        public override long TimestampFrequency => clock.TimestampFrequency;

        public override long GetTimestamp() => clock.GetTimestamp();

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
            => Substitute.For<ITimer>();
    }

    private Guid Person()
    {
        Guid id = this._staff.Add("Lan").RecordId;
        this._staff.Enter(id, StaffProtectedField.IdNumber, Number);
        return id;
    }

    private TaskCompletionSource<StaffRevealOutcome> Hold()
    {
        TaskCompletionSource<StaffRevealOutcome> held = new();
        _ = this._staff.Client.RevealAsync(default, default, default).ReturnsForAnyArgs(held.Task);
        return held;
    }

    private void Go(StaffRecordScreen screen, string way)
    {
        switch (way)
        {
            case "time":
                this._time.Advance(StaffRecordScreen.RevealDuration);
                break;
            case "form":
                screen.EditPersonal();
                screen.Cancel();
                break;
            case "right":
                _ = this._rights.Remove(AdminPermissions.StaffRecordReveal);
                screen.FollowRights();
                break;
            case "forget":
                screen.Forget();
                break;
            default:
                screen.Hide();
                break;
        }
    }

    private async Task<StaffRecordScreen> OpenAsync(Guid id)
    {
        StaffRecordScreen screen = new(() => this._staff.Client, this._rights.Contains, () => this._admin, this._time);
        await screen.LoadAsync(id).ConfigureAwait(true);
        return screen;
    }
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Abstractions;
using Nx.Socket.Omnichannel;
using Nx.Web.ViewModels.Text;

namespace Nx.Web.ViewModels.Screens;

/// <summary>A channel account the figures can be narrowed to.</summary>
public sealed record CareAccount(Guid ChannelAccountId, string Name);

/// <summary>
/// State of <c>/statistics</c>: one request for the figures of a period and, once, one for the channel accounts of the filter. Days are
/// cut at midnight of the viewer's present offset from UTC.
/// </summary>
public sealed class CareReportScreen
{
    /// <summary>Longest period the server answers, in days.</summary>
    public const int MaxDays = 92;

    private readonly Func<ICareReportSocketClient?> _reports;
    private readonly Func<IChannelAccountSocketClient?> _accountsClient;
    private readonly TimeProvider _time;
    private readonly LoadSequence _sequence = new();
    private bool _accountsRead;

    /// <summary>Initializes the screen.</summary>
    public CareReportScreen(Func<ICareReportSocketClient?> reports, Func<IChannelAccountSocketClient?> accounts, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(reports);
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(time);
        _reports = reports;
        _accountsClient = accounts;
        _time = time;
        this.OwnTo = this.Today;
        this.OwnFrom = this.Today.AddDays(-6);
    }

    /// <summary>Raised after any observable state change.</summary>
    public event Action? Changed;

    /// <summary>Gets the text key of the last failure.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Gets the figures of the current choice; null until they are read and while another choice is loading.</summary>
    public CareReportSnapshot? Report { get; private set; }

    /// <summary>Gets the channel accounts of the filter; empty when the member may not list them.</summary>
    public IReadOnlyList<CareAccount> Accounts { get; private set; } = [];

    /// <summary>Gets the chosen period.</summary>
    public CarePeriodChoice Period { get; private set; } = CarePeriodChoice.Week;

    /// <summary>Gets the chosen channel account; empty for all.</summary>
    public Guid AccountId { get; private set; }

    /// <summary>Gets the first day of the own range.</summary>
    public DateOnly OwnFrom { get; private set; }

    /// <summary>Gets the last day of the own range.</summary>
    public DateOnly OwnTo { get; private set; }

    /// <summary>Gets a value indicating whether the own range is one the server answers.</summary>
    public bool IsRangeValid => this.OwnTo >= this.OwnFrom && this.OwnTo.DayNumber - this.OwnFrom.DayNumber < MaxDays;

    /// <summary>Gets or sets the figure the chart shows.</summary>
    public CareMeasure Measure { get; set; } = CareMeasure.CustomerMessages;

    /// <summary>Gets the column the member table is sorted by.</summary>
    public CareMemberColumn SortColumn { get; private set; } = CareMemberColumn.Replies;

    /// <summary>Gets a value indicating whether the member table is sorted from the largest down.</summary>
    public bool SortDescending { get; private set; } = true;

    /// <summary>Gets today in the viewer's time zone.</summary>
    public DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(_time.GetUtcNow(), _time.LocalTimeZone).DateTime);

    /// <summary>Gets the present wait of the customer who has waited longest, or null.</summary>
    public TimeSpan? LongestWait
        => this.Report is { LongestWaitSinceAtUnixMs: > 0 } report
            ? TimeSpan.FromMilliseconds(Math.Max(0, _time.GetUtcNow().ToUnixTimeMilliseconds() - report.LongestWaitSinceAtUnixMs))
            : null;

    /// <summary>Gets the member rows in the chosen order.</summary>
    public IReadOnlyList<CareMemberSnapshot> Members
    {
        get
        {
            if (this.Report is not { } report)
            {
                return [];
            }

            IOrderedEnumerable<CareMemberSnapshot> sorted = this.SortColumn == CareMemberColumn.Name
                ? this.Order(report.Members, static m => m.DisplayName, StringComparer.CurrentCultureIgnoreCase)
                : this.Order(report.Members, this.SortValue, Comparer<long>.Default);
            return [.. sorted.ThenBy(static m => m.MemberId)];
        }
    }

    /// <summary>Sorts the member table by <paramref name="column"/>; the same column again turns the order round.</summary>
    public void Sort(CareMemberColumn column)
    {
        this.SortDescending = column == this.SortColumn ? !this.SortDescending : column != CareMemberColumn.Name;
        this.SortColumn = column;
        this.Changed?.Invoke();
    }

    /// <summary>Reads the accounts once and the figures.</summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        if (this.Period == CarePeriodChoice.Own && !this.IsRangeValid)
        {
            return;
        }

        await _sequence.RunAsync(
            static _ => { },
            error =>
            {
                this.ErrorKey = error;
                if (error is not null)
                {
                    // Older figures would pass for the answer of this reading.
                    this.Report = null;
                }
            },
            async ticket =>
            {
                this.Changed?.Invoke();
                if (!_accountsRead)
                {
                    await this.ReadAccountsAsync(ct).ConfigureAwait(false);
                }

                ICareReportSocketClient client = _reports() ?? throw new InvalidOperationException("not_connected");
                (long from, long to, int offset) = this.Bounds();
                CareReportOutcome outcome = await client.GetCareReportAsync(from, to, offset, this.AccountId, ct).ConfigureAwait(false);
                if (!_sequence.IsCurrent(ticket))
                {
                    return;
                }

                this.Report = outcome.Report;
                this.ErrorKey = outcome.Status == OpStatus.Ok ? null : ScreenErrors.ForStatus(outcome.Status);
            },
            ct).ConfigureAwait(false);
        this.Changed?.Invoke();
    }

    /// <summary>Chooses a period and reads its figures.</summary>
    public Task SetPeriodAsync(CarePeriodChoice period)
    {
        this.Period = period;
        return this.ReloadForChoiceAsync();
    }

    /// <summary>Chooses the days of the own range and reads them when the range is valid.</summary>
    public Task SetOwnRangeAsync(DateOnly from, DateOnly to)
    {
        this.OwnFrom = from;
        this.OwnTo = to;
        if (!this.IsRangeValid)
        {
            // No figures belong to such a range, and an answer still out is for another one.
            _ = _sequence.Begin();
            this.Report = null;
            this.ErrorKey = null;
            this.Changed?.Invoke();
            return Task.CompletedTask;
        }

        return this.ReloadForChoiceAsync();
    }

    /// <summary>Narrows the figures to one channel account, or to all with <see cref="Guid.Empty"/>.</summary>
    public Task SetAccountAsync(Guid channelAccountId)
    {
        this.AccountId = channelAccountId;
        return this.ReloadForChoiceAsync();
    }

    /// <summary>The value of one day for the chosen measure.</summary>
    public long ValueOf(CareFiguresSnapshot figures)
    {
        ArgumentNullException.ThrowIfNull(figures);
        return this.Measure switch
        {
            CareMeasure.Replies => figures.Replies,
            CareMeasure.NewConversations => figures.NewConversations,
            CareMeasure.AnsweredWaits => figures.AnsweredWaits,
            CareMeasure.MedianWait => figures.MedianWaitMs,
            CareMeasure.CustomerMessages => figures.CustomerMessages,
            _ => figures.CustomerMessages,
        };
    }

    /// <summary>The calendar day of a day row, at the offset the figures were asked with.</summary>
    public DateOnly DayOf(CareDaySnapshot day)
    {
        ArgumentNullException.ThrowIfNull(day);
        return DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeMilliseconds(day.DayStartAtUnixMs).UtcDateTime.AddMinutes(this.OffsetMinutes()));
    }

    /// <summary>
    /// The shown figures as CSV text: the present state, the period, every day and every member in the shown order.
    /// <paramref name="text"/> resolves a resource key. Waits are whole seconds.
    /// </summary>
    public string ToCsv(Func<string, string> text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (this.Report is not { } report)
        {
            return string.Empty;
        }

        List<IReadOnlyList<string>> rows =
        [
            [text("Stats_Open"), Number(report.OpenNow)],
            [text("Stats_Unassigned"), Number(report.UnassignedNow)],
            [text("Stats_Waiting"), Number(report.WaitingNow)],
            [text("Stats_LongestSeconds"), Number((long)(this.LongestWait?.TotalSeconds ?? 0))],
            [],
            [
                text("Stats_Col_Day"), text("Stats_NewConversations"), text("Stats_CustomerMessages"), text("Stats_Replies"),
                text("Stats_AnsweredWaits"), text("Stats_MedianSeconds"), text("Stats_P90Seconds"), text("Stats_Within5"),
                text("Stats_Within15"), text("Stats_Within60"),
            ],
        ];
        foreach (CareDaySnapshot day in report.Days)
        {
            rows.Add(Line(this.DayOf(day).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), day.Figures));
        }

        rows.Add(Line(text("Stats_Total"), report.Totals));
        rows.Add([]);
        rows.Add([text("Stats_Col_Member"), text("Stats_Replies"), text("Stats_AnsweredWaits"), text("Stats_MedianSeconds"), text("Stats_AssignedNow")]);
        foreach (CareMemberSnapshot member in this.Members)
        {
            rows.Add(
            [
                member.IsErased ? text("Stats_ErasedMember") : member.DisplayName,
                Number(member.Replies),
                Number(member.AnsweredWaits),
                Number(member.MedianWaitMs / 1000),
                Number(member.AssignedNow),
            ]);
        }

        return CsvText.Write(rows, ',');
    }

    private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static IReadOnlyList<string> Line(string label, CareFiguresSnapshot f)
        =>
        [
            label, Number(f.NewConversations), Number(f.CustomerMessages), Number(f.Replies), Number(f.AnsweredWaits),
            Number(f.MedianWaitMs / 1000), Number(f.P90WaitMs / 1000), Number(f.Within5Minutes), Number(f.Within15Minutes),
            Number(f.Within60Minutes),
        ];

    private IOrderedEnumerable<CareMemberSnapshot> Order<TKey>(
        IReadOnlyList<CareMemberSnapshot> rows,
        Func<CareMemberSnapshot, TKey> key,
        IComparer<TKey> comparer)
        => this.SortDescending ? rows.OrderByDescending(key, comparer) : rows.OrderBy(key, comparer);

    private long SortValue(CareMemberSnapshot member)
        => this.SortColumn switch
        {
            CareMemberColumn.AnsweredWaits => member.AnsweredWaits,
            CareMemberColumn.MedianWait => member.MedianWaitMs,
            CareMemberColumn.AssignedNow => member.AssignedNow,
            CareMemberColumn.Replies => member.Replies,
            CareMemberColumn.Name => 0,
            _ => 0,
        };

    // Whole quarter hours, as the server counts.
    private int OffsetMinutes()
        => (int)Math.Round(_time.LocalTimeZone.GetUtcOffset(_time.GetUtcNow()).TotalMinutes / 15) * 15;

    private (long From, long To, int Offset) Bounds()
    {
        DateOnly today = this.Today;
        (DateOnly first, DateOnly last) = this.Period switch
        {
            CarePeriodChoice.Today => (today, today),
            CarePeriodChoice.Month => (today.AddDays(-29), today),
            CarePeriodChoice.Quarter => (today.AddDays(-89), today),
            CarePeriodChoice.Own => (this.OwnFrom, this.OwnTo),
            CarePeriodChoice.Week => (today.AddDays(-6), today),
            _ => (today.AddDays(-6), today),
        };
        int offset = this.OffsetMinutes();
        return (Midnight(first, offset), Midnight(last.AddDays(1), offset), offset);
    }

    private static long Midnight(DateOnly day, int offsetMinutes)
        => new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), TimeSpan.FromMinutes(offsetMinutes)).ToUnixTimeMilliseconds();

    private Task ReloadForChoiceAsync()
    {
        // The figures of the previous choice must not stand under the new one.
        this.Report = null;
        return this.LoadAsync();
    }

    private async Task ReadAccountsAsync(CancellationToken ct)
    {
        IChannelAccountSocketClient accounts = _accountsClient() ?? throw new InvalidOperationException("not_connected");
        try
        {
            ListChannelAccountsOutcome outcome = await accounts.ListChannelAccountsAsync(ct).ConfigureAwait(false);
            if (outcome.IsOk)
            {
                this.Accounts = [.. outcome.Accounts.Select(static a => new CareAccount(a.ChannelAccountId, a.DisplayName))];
                _accountsRead = true;
            }
            else
            {
                _accountsRead = outcome.Status == OpStatus.Forbidden;
            }
        }
        catch (Exception ex) when (ScreenErrors.IsForbidden(ex))
        {
            _accountsRead = true;
        }
    }
}

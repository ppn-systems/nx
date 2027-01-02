// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using Nx.UI.Core.Localization;

namespace Nx.UI.ViewModels.Workspace.Filters;

/// <summary>
/// The filter of dates: any time, today, 7 days, 30 days, from a day to a day. The two days as they are picked and the
/// two the list asks with are apart: the list that holds the filter hears of a picked day and says which are taken,
/// so that each answers a range that runs backwards in its own way.
/// </summary>
public sealed partial class DateRangeFilter : ObservableObject
{
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly string[] _keys;
    private readonly FilterChoiceViewModel[] _choices;
    private Period _period;
    private DateTime? _first;
    private DateTime? _last;

    // The keys are the five periods' in their order. The argument of chosen says whether another period is chosen.
    internal DateRangeFilter(
        LocalizationService localization,
        TimeProvider time,
        string[] keys,
        Func<Action, FilterChoiceViewModel> choice,
        Action<bool> chosen)
    {
        _loc = localization;
        _time = time;
        _keys = keys;
        _choices = new FilterChoiceViewModel[keys.Length];
        for (int i = 0; i < keys.Length; i++)
        {
            Period period = (Period)i;
            _choices[i] = choice(() =>
            {
                bool differs = _period != period;
                _period = period;
                this.Show();
                this.OnPropertyChanged(nameof(this.IsRange));
                chosen(differs);
            });
        }

        this.Show();
    }

    /// <summary>Raised when a picked day changed.</summary>
    internal event Action? DaysPicked;

    /// <summary>The five periods.</summary>
    public IReadOnlyList<FilterChoiceViewModel> Choices => _choices;

    /// <summary>First day as picked.</summary>
    [ObservableProperty]
    public partial DateTime? FromDate { get; set; }

    /// <summary>Last day as picked.</summary>
    [ObservableProperty]
    public partial DateTime? ToDate { get; set; }

    /// <summary>True when the two days of a range are asked for.</summary>
    public bool IsRange => _period == Period.Range;

    /// <summary>True when the picked last day is before the picked first.</summary>
    internal bool IsBackwards => this.FromDate > this.ToDate;

    /// <summary>True when any other than "any time" is chosen.</summary>
    internal bool IsChosen => _period != Period.Any;

    /// <summary>True when the filter narrows the list: a range with no day does not.</summary>
    internal bool IsSet => this.IsChosen && (!this.IsRange || _first is not null || _last is not null);

    /// <summary>The days the list asks with from now on.</summary>
    /// <returns>True when a range is chosen, so that the days change the question.</returns>
    internal bool Take(DateTime? first, DateTime? last)
    {
        (_first, _last) = (first, last);
        return this.IsRange;
    }

    /// <summary>
    /// Whole days of the device's calendar: from the midnight that begins the first to the one after the last, which the
    /// server leaves out. Zero where there is no bound.
    /// </summary>
    internal (long From, long To) Bounds()
    {
        TimeZoneInfo zone = _time.LocalTimeZone;
        DateTime today = LocalDays.Of(_time.GetUtcNow(), zone);
        (DateTime? first, DateTime? last) = _period switch
        {
            Period.Any => (null, null),
            Period.Today => (today, today),
            Period.Week => (today.AddDays(-6), today),
            Period.Month => (today.AddDays(-29), today),
            Period.Range => (_first, _last),
            _ => (null, null),
        };
        return (
            first is { } from ? LocalDays.Start(from, zone).ToUnixTimeMilliseconds() : 0,
            last is { } to ? LocalDays.Start(to.Date.AddDays(1), zone).ToUnixTimeMilliseconds() : 0);
    }

    /// <summary>Back to any time, with no day picked. Nobody is told.</summary>
    internal void Reset()
    {
        _period = Period.Any;
        this.FromDate = null;
        this.ToDate = null;
        this.Show();
        this.OnPropertyChanged(nameof(this.IsRange));
    }

    /// <summary>Writes the words and the chosen one.</summary>
    internal void Show()
    {
        for (int i = 0; i < _choices.Length; i++)
        {
            _choices[i].Text = _loc.Get(_keys[i]);
            _choices[i].IsSelected = i == (int)_period;
        }
    }

    partial void OnFromDateChanged(DateTime? value) => this.DaysPicked?.Invoke();

    partial void OnToDateChanged(DateTime? value) => this.DaysPicked?.Invoke();

    private enum Period
    {
        Any,
        Today,
        Week,
        Month,
        Range,
    }
}

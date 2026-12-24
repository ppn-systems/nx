// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Text;
using Nx.UI.ViewModels.Collections;

namespace Nx.UI.ViewModels.Workspace.SharedMedia;

/// <summary>Filtered, date-grouped view over one shared-media list (photos/videos, files or links).</summary>
public sealed partial class SharedMediaTabViewModel : ObservableObject
{
    // The days a filter can ask for. A picker takes typed dates: before 1970 an instant is negative on the wire, which
    // reads as no bound, and at the ends of the calendar the day arithmetic throws.
    private static readonly DateTime s_firstDay = new(1970, 1, 2);
    private static readonly DateTime s_lastDay = new(9999, 1, 1);

    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly SharedMediaSenderOption _allSenders;
    private readonly SharedMediaTimeOption _allTime;
    private readonly SharedMediaTypeOption _allTypes;
    private IReadOnlyList<SharedMediaEntryViewModel> _source = [];
    private readonly bool _initialized;

    /// <summary>Initializes a new <see cref="SharedMediaTabViewModel"/>.</summary>
    public SharedMediaTabViewModel(LocalizationService localization, TimeProvider time, bool supportsSearch, bool supportsTypeFilter = false)
    {
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(time);
        _loc = localization;
        _time = time;
        this.SupportsSearch = supportsSearch;
        this.SupportsTypeFilter = supportsTypeFilter;
        _allTypes = new SharedMediaTypeOption(null, localization.MediaStorageTypeAllOption);
        this.TypeOptions =
        [
            _allTypes,
            new SharedMediaTypeOption(SharedMediaKind.Pdf, localization.MediaStorageTypePdfOption),
            new SharedMediaTypeOption(SharedMediaKind.Word, localization.MediaStorageTypeWordOption),
            new SharedMediaTypeOption(SharedMediaKind.PowerPoint, localization.MediaStorageTypePowerPointOption),
            new SharedMediaTypeOption(SharedMediaKind.Excel, localization.MediaStorageTypeExcelOption),
        ];
        _allSenders = new SharedMediaSenderOption(null, localization.MediaStorageSenderAllOption, false);
        _allTime = new SharedMediaTimeOption(SharedMediaTimeRange.All, localization.MediaStorageTimeAllOption);
        this.TimeOptions =
        [
            _allTime,
            new SharedMediaTimeOption(SharedMediaTimeRange.Last7Days, localization.MediaStorageTimeLast7DaysOption),
            new SharedMediaTimeOption(SharedMediaTimeRange.Last30Days, localization.MediaStorageTimeLast30DaysOption),
            new SharedMediaTimeOption(SharedMediaTimeRange.Last3Months, localization.MediaStorageTimeLast3MonthsOption),
            new SharedMediaTimeOption(SharedMediaTimeRange.Custom, localization.MediaStorageTimeCustomOption),
        ];
        this.SenderOptions.ReplaceAll([_allSenders]);
        this.SelectedSender = _allSenders;
        this.SelectedTime = _allTime;
        this.SelectedType = _allTypes;
        _initialized = true;
        this.ApplySenderSearch();
        this.Apply();
    }

    /// <summary>True when the tab shows a search box.</summary>
    public bool SupportsSearch { get; }

    /// <summary>True when the tab shows the file Type filter.</summary>
    public bool SupportsTypeFilter { get; }

    /// <summary>Type filter choices (all, PDF, Word, PowerPoint, Excel).</summary>
    public IReadOnlyList<SharedMediaTypeOption> TypeOptions { get; }

    /// <summary>Selected type filter (never null; ignored when <see cref="SupportsTypeFilter"/> is false).</summary>
    [ObservableProperty]
    public partial SharedMediaTypeOption SelectedType { get; set; }

    /// <summary>First local calendar day kept by the custom time range (null = open start).</summary>
    [ObservableProperty]
    public partial DateTime? CustomFrom { get; set; }

    /// <summary>Last local calendar day kept by the custom time range (null = open end).</summary>
    [ObservableProperty]
    public partial DateTime? CustomTo { get; set; }

    /// <summary>True when the custom date range option is selected.</summary>
    public bool IsCustomRange => this.SelectedTime.Range == SharedMediaTimeRange.Custom;

    /// <summary>Text typed into the Sender picker search box.</summary>
    [ObservableProperty]
    public partial string SenderQuery { get; set; } = string.Empty;

    /// <summary>Sender options matching <see cref="SenderQuery"/> (all options when blank).</summary>
    public ObservableRangeList<SharedMediaSenderOption> VisibleSenderOptions { get; } = [];

    /// <summary>True when the Sender picker search matches nobody.</summary>
    [ObservableProperty]
    public partial bool HasNoVisibleSenders { get; set; }

    /// <summary>Accessible name of the Type filter.</summary>
    public string TypeFilterLabel => _loc.MediaStorageTypeFilterLabel;

    /// <summary>Hint of the custom range start picker.</summary>
    public string CustomFromPlaceholder => _loc.MediaStorageCustomFromPlaceholder;

    /// <summary>Hint of the custom range end picker.</summary>
    public string CustomToPlaceholder => _loc.MediaStorageCustomToPlaceholder;

    /// <summary>Placeholder of the Sender picker search box.</summary>
    public string SenderSearchPlaceholder => _loc.MediaStorageSenderSearchPlaceholder;

    /// <summary>Text shown when the Sender picker search matches nobody.</summary>
    public string SenderNoMatchesText => _loc.MediaStorageSenderNoMatchesText;

    /// <summary>Search text (file name, link URL or host).</summary>
    [ObservableProperty]
    public partial string Query { get; set; } = string.Empty;

    /// <summary>Selected sender filter (never null).</summary>
    [ObservableProperty]
    public partial SharedMediaSenderOption SelectedSender { get; set; }

    /// <summary>Selected time filter (never null).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustomRange))]
    public partial SharedMediaTimeOption SelectedTime { get; set; }

    /// <summary>Sender filter choices.</summary>
    public ObservableRangeList<SharedMediaSenderOption> SenderOptions { get; } = [];

    /// <summary>Time filter choices.</summary>
    public IReadOnlyList<SharedMediaTimeOption> TimeOptions { get; }

    /// <summary>Date-grouped rows that pass the active filters.</summary>
    public ObservableRangeList<SharedMediaDateGroupViewModel> Groups { get; } = [];

    /// <summary>True when the unfiltered source is non-empty.</summary>
    [ObservableProperty]
    public partial bool HasItems { get; set; }

    /// <summary>True when at least one row passes the filters.</summary>
    [ObservableProperty]
    public partial bool HasMatches { get; set; }

    /// <summary>True when rows exist but none passes the filters.</summary>
    [ObservableProperty]
    public partial bool HasNoMatches { get; set; }

    /// <summary>True when a query, sender or time filter is active.</summary>
    [ObservableProperty]
    public partial bool IsFiltered { get; set; }

    partial void OnQueryChanged(string value) => this.Apply();

    partial void OnSelectedSenderChanged(SharedMediaSenderOption value) => this.Apply();

    partial void OnSelectedTimeChanged(SharedMediaTimeOption value) => this.Apply();

    partial void OnSelectedTypeChanged(SharedMediaTypeOption value) => this.Apply();

    partial void OnCustomFromChanged(DateTime? value) => this.Apply();

    partial void OnCustomToChanged(DateTime? value) => this.Apply();

    partial void OnSenderQueryChanged(string value) => this.ApplySenderSearch();

    /// <summary>Replaces the newest-first source rows and re-applies the filters.</summary>
    public void SetSource(IReadOnlyList<SharedMediaEntryViewModel> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        _source = entries;

        SharedMediaSenderOption? me = null;
        SharedMediaEntryViewModel? mine = entries.FirstOrDefault(static e => e.IsMine);
        HashSet<Guid> seen = [];
        if (mine is not null)
        {
            me = new SharedMediaSenderOption(
                mine.SenderId,
                _loc.MediaStorageSenderYouOption,
                true,
                VietnameseTextFolder.ExtractInitials(mine.SenderName),
                mine.SenderColorIndex);
            _ = seen.Add(mine.SenderId);
        }

        List<SharedMediaSenderOption> others = [];
        foreach (SharedMediaEntryViewModel e in entries)
        {
            if (!e.IsMine && seen.Add(e.SenderId))
            {
                others.Add(new SharedMediaSenderOption(
                    e.SenderId,
                    e.SenderName,
                    false,
                    VietnameseTextFolder.ExtractInitials(e.SenderName),
                    e.SenderColorIndex));
            }
        }

        this.SetSenders(me, others);
        this.Apply();
    }

    /// <summary>
    /// Replaces the Sender choices: all, then <paramref name="mine"/>, then <paramref name="others"/> by name. A selected
    /// sender who is not among them falls back to all.
    /// </summary>
    public void SetSenders(SharedMediaSenderOption? mine, IEnumerable<SharedMediaSenderOption> others)
    {
        ArgumentNullException.ThrowIfNull(others);
        List<SharedMediaSenderOption> options = [_allSenders];
        if (mine is not null)
        {
            options.Add(mine);
        }

        options.AddRange(others.OrderBy(static o => o.Label, StringComparer.CurrentCultureIgnoreCase));
        this.SenderOptions.ReplaceAll(options);
        this.ApplySenderSearch();

        Guid? selectedId = this.SelectedSender.SenderId;
        SharedMediaSenderOption? kept = selectedId is null
            ? null
            : options.FirstOrDefault(o => o.SenderId == selectedId);
        SharedMediaSenderOption next = kept ?? _allSenders;
        if (!ReferenceEquals(next, this.SelectedSender))
        {
            // Setter re-applies through the changed hook.
            this.SelectedSender = next;
        }
    }

    /// <summary>
    /// The Time filter as instants, both inclusive, for a search the server runs: a picked day reaches from its start to
    /// its last millisecond in the local time zone.
    /// </summary>
    public (DateTimeOffset? FromUtc, DateTimeOffset? ToUtc) TimeWindow()
    {
        if (this.SelectedTime.Range != SharedMediaTimeRange.Custom)
        {
            return (this.Cutoff(_time.GetUtcNow()), null);
        }

        (DateTime? from, DateTime? to) = this.CustomDays();
        return (
            from is { } first ? this.StartOfDay(first) : null,
            to is { } last ? this.StartOfDay(last.AddDays(1)).AddMilliseconds(-1) : null);
    }

    /// <summary>Selects a sender from the picker and clears the picker search.</summary>
    [RelayCommand]
    private void SelectSender(SharedMediaSenderOption? option)
    {
        if (option is null)
        {
            return;
        }

        this.SelectedSender = option;
        this.SenderQuery = string.Empty;
    }

    /// <summary>Resets the query, sender, type and time filters.</summary>
    [RelayCommand]
    private void ClearFilters()
    {
        this.Query = string.Empty;
        this.SenderQuery = string.Empty;
        this.SelectedSender = _allSenders;
        this.SelectedType = _allTypes;
        this.CustomFrom = null;
        this.CustomTo = null;
        this.SelectedTime = _allTime;
    }

    private void ApplySenderSearch()
    {
        string trimmed = this.SenderQuery.Trim();
        if (trimmed.Length == 0)
        {
            this.VisibleSenderOptions.ReplaceAll([.. this.SenderOptions]);
        }
        else
        {
            string foldedQuery = VietnameseTextFolder.Fold(trimmed);
            this.VisibleSenderOptions.ReplaceAll(
                [.. this.SenderOptions.Where(o => VietnameseTextFolder.ContainsPrefolded(o.Label, foldedQuery))]);
        }

        this.HasNoVisibleSenders = this.VisibleSenderOptions.Count == 0;
    }

    private DateTime LocalDate(DateTimeOffset utc) => TimeZoneInfo.ConvertTime(utc, _time.LocalTimeZone).Date;

    private DateTimeOffset? Cutoff(DateTimeOffset now)
        => this.SelectedTime.Range switch
        {
            SharedMediaTimeRange.Last7Days => now.AddDays(-7),
            SharedMediaTimeRange.Last30Days => now.AddDays(-30),
            SharedMediaTimeRange.Last3Months => now.AddMonths(-3),
            SharedMediaTimeRange.All => null,
            SharedMediaTimeRange.Custom => null,
            _ => null,
        };

    // The picked days within the range a filter can ask for, swapped when they were picked in reverse.
    private (DateTime? From, DateTime? To) CustomDays()
    {
        DateTime? from = Clamp(this.CustomFrom);
        DateTime? to = Clamp(this.CustomTo);
        return from > to ? (to, from) : (from, to);

        static DateTime? Clamp(DateTime? picked)
            => picked?.Date is not { } day ? null : day < s_firstDay ? s_firstDay : day > s_lastDay ? s_lastDay : day;
    }

    private DateTimeOffset StartOfDay(DateTime day)
    {
        TimeZoneInfo zone = _time.LocalTimeZone;
        DateTime local = DateTime.SpecifyKind(day.Date, DateTimeKind.Unspecified);

        // Where the clock jumps over midnight the day starts when it lands; where midnight comes twice, at the first.
        while (zone.IsInvalidTime(local))
        {
            local = local.AddMinutes(30);
        }

        TimeSpan offset = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset).ToUniversalTime();
    }

    private void Apply()
    {
        if (!_initialized)
        {
            return;
        }

        DateTimeOffset now = _time.GetUtcNow();
        DateTimeOffset? cutoff = this.Cutoff(now);

        bool custom = this.SelectedTime.Range == SharedMediaTimeRange.Custom;
        (DateTime? from, DateTime? to) = custom ? this.CustomDays() : (null, null);

        SharedMediaKind? wantedKind = this.SupportsTypeFilter ? this.SelectedType.Kind : null;

        Guid? senderId = this.SelectedSender.SenderId;
        string trimmed = this.Query.Trim();
        bool searching = this.SupportsSearch && trimmed.Length > 0;
        string folded = searching ? VietnameseTextFolder.Fold(trimmed) : string.Empty;

        List<SharedMediaDateGroupViewModel> groups = [];
        List<SharedMediaEntryViewModel> current = [];
        DateTime currentDate = default;
        foreach (SharedMediaEntryViewModel e in _source)
        {
            if (senderId is not null && e.SenderId != senderId)
            {
                continue;
            }

            if (cutoff is not null && e.CreatedAtUtc < cutoff)
            {
                continue;
            }

            if (wantedKind is { } wanted && e.Kind != wanted)
            {
                continue;
            }

            if (custom)
            {
                DateTime day = this.LocalDate(e.CreatedAtUtc);
                if ((from is not null && day < from) || (to is not null && day > to))
                {
                    continue;
                }
            }

            if (searching
                && !VietnameseTextFolder.ContainsPrefolded(e.FileName, folded)
                && !VietnameseTextFolder.ContainsPrefolded(e.SizeLabel, folded))
            {
                continue;
            }

            DateTime date = this.LocalDate(e.CreatedAtUtc);
            if (current.Count > 0 && date != currentDate)
            {
                groups.Add(Group(current, now));
                current = [];
            }

            currentDate = date;
            current.Add(e);
        }

        if (current.Count > 0)
        {
            groups.Add(Group(current, now));
        }

        this.Groups.ReplaceAll(groups);
        this.HasItems = _source.Count > 0;
        this.HasMatches = groups.Count > 0;
        this.HasNoMatches = this.HasItems && !this.HasMatches;
        bool timeFiltered = custom
            ? this.CustomFrom is not null || this.CustomTo is not null
            : this.SelectedTime.Range != SharedMediaTimeRange.All;
        this.IsFiltered = trimmed.Length > 0 || senderId is not null || wantedKind is not null || timeFiltered;

        SharedMediaDateGroupViewModel Group(List<SharedMediaEntryViewModel> items, DateTimeOffset nowUtc)
            => new(RelativeTimeFormatter.FormatDateHeader(items[0].CreatedAtUtc, nowUtc, _loc), items);
    }
}

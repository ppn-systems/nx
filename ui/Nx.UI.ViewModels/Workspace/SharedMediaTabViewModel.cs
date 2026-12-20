// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Text;
using Nx.UI.ViewModels.Collections;

namespace Nx.UI.ViewModels.Workspace;

/// <summary>Filtered, date-grouped view over one shared-media list (photos/videos, files or links).</summary>
public sealed partial class SharedMediaTabViewModel : ObservableObject
{
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly SharedMediaSenderOption _allSenders;
    private readonly SharedMediaTimeOption _allTime;
    private IReadOnlyList<SharedMediaEntryViewModel> _source = [];
    private readonly bool _initialized;

    /// <summary>Initializes a new <see cref="SharedMediaTabViewModel"/>.</summary>
    public SharedMediaTabViewModel(LocalizationService localization, TimeProvider time, bool supportsSearch)
    {
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(time);
        _loc = localization;
        _time = time;
        this.SupportsSearch = supportsSearch;
        _allSenders = new SharedMediaSenderOption(null, localization.MediaStorageSenderAllOption, false);
        _allTime = new SharedMediaTimeOption(SharedMediaTimeRange.All, localization.MediaStorageTimeAllOption);
        this.TimeOptions =
        [
            _allTime,
            new SharedMediaTimeOption(SharedMediaTimeRange.Last7Days, localization.MediaStorageTimeLast7DaysOption),
            new SharedMediaTimeOption(SharedMediaTimeRange.Last30Days, localization.MediaStorageTimeLast30DaysOption),
            new SharedMediaTimeOption(SharedMediaTimeRange.Last3Months, localization.MediaStorageTimeLast3MonthsOption),
        ];
        this.SenderOptions.ReplaceAll([_allSenders]);
        this.SelectedSender = _allSenders;
        this.SelectedTime = _allTime;
        _initialized = true;
        this.Apply();
    }

    /// <summary>True when the tab shows a search box.</summary>
    public bool SupportsSearch { get; }

    /// <summary>Search text (file name, link URL or host).</summary>
    [ObservableProperty]
    public partial string Query { get; set; } = string.Empty;

    /// <summary>Selected sender filter (never null).</summary>
    [ObservableProperty]
    public partial SharedMediaSenderOption SelectedSender { get; set; }

    /// <summary>Selected time filter (never null).</summary>
    [ObservableProperty]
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

    /// <summary>Replaces the newest-first source rows and re-applies the filters.</summary>
    public void SetSource(IReadOnlyList<SharedMediaEntryViewModel> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        _source = entries;

        List<SharedMediaSenderOption> options = [_allSenders];
        SharedMediaEntryViewModel? mine = entries.FirstOrDefault(static e => e.IsMine);
        HashSet<Guid> seen = [];
        if (mine is not null)
        {
            options.Add(new SharedMediaSenderOption(mine.SenderId, _loc.MediaStorageSenderYouOption, true));
            _ = seen.Add(mine.SenderId);
        }

        List<SharedMediaSenderOption> others = [];
        foreach (SharedMediaEntryViewModel e in entries)
        {
            if (!e.IsMine && seen.Add(e.SenderId))
            {
                others.Add(new SharedMediaSenderOption(e.SenderId, e.SenderName, false));
            }
        }

        others.Sort(static (a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Label, b.Label));
        options.AddRange(others);
        this.SenderOptions.ReplaceAll(options);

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

        this.Apply();
    }

    /// <summary>Resets the query, sender and time filters.</summary>
    [RelayCommand]
    private void ClearFilters()
    {
        this.Query = string.Empty;
        this.SelectedSender = _allSenders;
        this.SelectedTime = _allTime;
    }

    private void Apply()
    {
        if (!_initialized)
        {
            return;
        }

        DateTimeOffset now = _time.GetUtcNow();
        DateTimeOffset? cutoff = this.SelectedTime.Range switch
        {
            SharedMediaTimeRange.Last7Days => now.AddDays(-7),
            SharedMediaTimeRange.Last30Days => now.AddDays(-30),
            SharedMediaTimeRange.Last3Months => now.AddMonths(-3),
            SharedMediaTimeRange.All => null,
            _ => null,
        };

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

            if (searching
                && !VietnameseTextFolder.ContainsPrefolded(e.FileName, folded)
                && !VietnameseTextFolder.ContainsPrefolded(e.SizeLabel, folded))
            {
                continue;
            }

            DateTime date = e.CreatedAtUtc.ToLocalTime().Date;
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
        this.IsFiltered = trimmed.Length > 0 || senderId is not null || this.SelectedTime.Range != SharedMediaTimeRange.All;

        SharedMediaDateGroupViewModel Group(List<SharedMediaEntryViewModel> items, DateTimeOffset nowUtc)
            => new(RelativeTimeFormatter.FormatDateHeader(items[0].CreatedAtUtc, nowUtc, _loc), items);
    }
}

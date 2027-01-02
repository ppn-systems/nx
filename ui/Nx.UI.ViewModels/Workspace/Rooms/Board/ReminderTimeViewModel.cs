// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using CommunityToolkit.Mvvm.ComponentModel;
using Nx.UI.Core.Localization;

namespace Nx.UI.ViewModels.Workspace.Rooms.Board;

/// <summary>The date and time fields of a reminder, in the device's time zone.</summary>
public sealed partial class ReminderTimeViewModel : ObservableObject
{
    private static readonly TimeSpan s_presetLead = TimeSpan.FromMinutes(30);

    private readonly TimeProvider _clock;
    private readonly LocalizationService _loc;

    // What a stored reminder put into the fields, and the instant it stands for.
    private (DateTimeOffset Instant, DateTime Date, TimeSpan Time)? _stored;

    internal ReminderTimeViewModel(TimeProvider clock, LocalizationService localization)
    {
        _clock = clock;
        _loc = localization;
    }

    /// <summary>The chosen day.</summary>
    [ObservableProperty]
    public partial DateTime? Date { get; set; }

    /// <summary>The chosen time of that day.</summary>
    [ObservableProperty]
    public partial TimeSpan? Time { get; set; }

    /// <summary>Fills in the first full hour at least half an hour ahead.</summary>
    internal void Preset()
    {
        TimeZoneInfo zone = _clock.LocalTimeZone;
        DateTime earliest = TimeZoneInfo.ConvertTime(_clock.GetUtcNow(), zone).DateTime + s_presetLead;
        DateTime hour = new(earliest.Year, earliest.Month, earliest.Day, earliest.Hour, 0, 0, DateTimeKind.Unspecified);
        while (hour < earliest || zone.IsInvalidTime(hour))
        {
            hour = hour.AddHours(1);
        }

        _stored = null;
        this.Date = hour.Date;
        this.Time = hour.TimeOfDay;
    }

    /// <summary>Shows the time of a stored reminder; while the fields stay as they are, it is sent back unchanged.</summary>
    internal void Load(DateTimeOffset instant)
    {
        DateTime local = TimeZoneInfo.ConvertTime(instant, _clock.LocalTimeZone).DateTime;
        TimeSpan time = new(local.Hour, local.Minute, 0);
        _stored = (instant, local.Date, time);
        this.Date = local.Date;
        this.Time = time;
    }

    /// <summary>The instant the fields name, or why they name none that can be sent.</summary>
    internal bool TryRead(out DateTimeOffset instant, out string refusal)
    {
        instant = default;
        refusal = string.Empty;
        if (this.Date is not { } date || this.Time is not { } time)
        {
            refusal = _loc.BoardReminderTimeRequired;
            return false;
        }

        if (_stored is { } stored && stored.Date == date.Date && stored.Time == time)
        {
            instant = stored.Instant;
            return true;
        }

        DateTime local = DateTime.SpecifyKind(date.Date + time, DateTimeKind.Unspecified);
        TimeZoneInfo zone = _clock.LocalTimeZone;
        if (zone.IsInvalidTime(local))
        {
            refusal = _loc.BoardReminderTimeSkipped;
            return false;
        }

        instant = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, zone), TimeSpan.Zero);
        if (instant <= _clock.GetUtcNow())
        {
            refusal = _loc.BoardReminderTimePast;
            return false;
        }

        return true;
    }

    /// <summary>A reminder's instant as this device's date and time.</summary>
    internal static string Text(DateTimeOffset instant, TimeProvider clock, LocalizationService localization)
        => localization.Format(nameof(LocalizationService.BoardDueFormat), TimeZoneInfo.ConvertTime(instant, clock.LocalTimeZone).DateTime);
}

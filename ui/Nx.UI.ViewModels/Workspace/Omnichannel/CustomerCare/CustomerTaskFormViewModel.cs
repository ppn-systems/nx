// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Omnichannel.FollowUps;
using Nx.UI.Core.Contacts.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace.Conversations.NewChat;
using Nx.UI.ViewModels.Workspace.Rooms.Board;

namespace Nx.UI.ViewModels.Workspace.Omnichannel.CustomerCare;

/// <summary>The small form that sets the next task: kind, note, member and a time.</summary>
public sealed partial class CustomerTaskFormViewModel : ObservableObject
{
    /// <summary>Longest note.</summary>
    public const int MaxNoteLength = 200;

    private static readonly TimeSpan s_afternoon = TimeSpan.FromHours(15);
    private static readonly TimeSpan s_morning = TimeSpan.FromHours(9);

    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly Func<CustomerTaskDraft, Task> _save;
    private readonly Func<DateTimeOffset, bool> _isReplyClosedAt;
    private Guid _memberId;
    private bool _hasDraft;

    internal CustomerTaskFormViewModel(
        IMemberDirectoryWorkspaceSession directory,
        LocalizationService localization,
        TimeProvider time,
        Func<CustomerTaskDraft, Task> save,
        Func<DateTimeOffset, bool> isReplyClosedAt)
    {
        _loc = localization;
        _time = time;
        _save = save;
        _isReplyClosedAt = isReplyClosedAt;
        this.Own = new ReminderTimeViewModel(time, localization);
        this.Own.PropertyChanged += (_, _) => this.NotifyWindow();
        this.Search = new MemberSearch(directory, localization, time, this.ShowMembers);
    }

    /// <summary>True while the form is on screen.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>True when the form follows a finished task, so that "no new task" is an answer.</summary>
    [ObservableProperty]
    public partial bool IsOfferingNext { get; private set; }

    /// <summary>The four kinds.</summary>
    public ObservableRangeList<CustomerChoice> Kinds { get; } = [];

    /// <summary>The one-tap times that have not passed.</summary>
    public ObservableRangeList<CustomerChoice> Times { get; } = [];

    /// <summary>The note.</summary>
    [ObservableProperty]
    public partial string Note { get; set; } = string.Empty;

    /// <summary>The own date and time.</summary>
    public ReminderTimeViewModel Own { get; }

    /// <summary>Why the own date and time cannot be saved.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRefusal))]
    public partial string Refusal { get; private set; } = string.Empty;

    /// <summary>True when <see cref="Refusal"/> is shown.</summary>
    public bool HasRefusal => this.Refusal.Length > 0;

    /// <summary>True when the chosen own time is after the platform stops accepting replies.</summary>
    public bool IsAfterReplyWindow => this.Own.TryRead(out DateTimeOffset at, out _) && _isReplyClosedAt(at);

    /// <summary>True when the caller may give the task to another member.</summary>
    [ObservableProperty]
    public partial bool CanChooseMember { get; private set; }

    /// <summary>Who the task is for.</summary>
    [ObservableProperty]
    public partial string MemberName { get; private set; } = string.Empty;

    /// <summary>True while the colleagues are listed.</summary>
    [ObservableProperty]
    public partial bool IsChoosingMember { get; private set; }

    /// <summary>Text the colleagues are searched by.</summary>
    [ObservableProperty]
    public partial string MemberQuery { get; set; } = string.Empty;

    /// <summary>Colleagues that match.</summary>
    public ObservableRangeList<ConversationMemberItem> Members { get; } = [];

    internal MemberSearch Search { get; }

    /// <summary>Opens an empty form. With <paramref name="preset"/> the own date and time hold that time.</summary>
    internal void Open(bool canChooseMember, bool offeringNext = false, DateTimeOffset? preset = null)
    {
        // A tap beside the form hides it: what was typed is there the next time.
        if (_hasDraft && !offeringNext && preset is null)
        {
            this.CanChooseMember = canChooseMember;
            this.IsOfferingNext = false;
            this.Refill();
            this.IsOpen = true;
            return;
        }

        this.Close();
        _hasDraft = true;
        this.IsOfferingNext = offeringNext;
        this.CanChooseMember = canChooseMember;
        this.Refill();
        if (preset is { } at)
        {
            this.Own.Load(at);
        }
        else
        {
            this.Own.Preset();
        }

        this.IsOpen = true;
    }

    /// <summary>Closes the form and drops what was typed.</summary>
    internal void Close()
    {
        _hasDraft = false;
        this.IsOpen = false;
        this.IsOfferingNext = false;
        this.Note = string.Empty;
        this.Refusal = string.Empty;
        _memberId = Guid.Empty;
        this.IsChoosingMember = false;
        this.Search.Close();
        foreach (CustomerChoice kind in this.Kinds)
        {
            kind.IsSelected = false;
        }
    }

    /// <summary>Writes the choices again, in the language and at the time it is now.</summary>
    internal void Refill()
    {
        FollowUpKind chosen = this.ChosenKind;
        this.Kinds.ReplaceAll(Enum.GetValues<FollowUpKind>().Select(
            kind => new CustomerChoice(kind, CustomerCareText.Kind(kind, _loc)) { IsSelected = kind == chosen }));
        this.Times.ReplaceAll(this.QuickTimes());
        this.MemberName = _memberId == Guid.Empty ? _loc.CareTaskForMe : this.MemberName;
    }

    /// <summary>The day <paramref name="days"/> from today at 9:00 local.</summary>
    internal DateTimeOffset MorningIn(int days) => this.At(days, s_morning);

    private FollowUpKind ChosenKind
        => this.Kinds.FirstOrDefault(static k => k.IsSelected)?.Value is FollowUpKind kind ? kind : FollowUpKind.Call;

    private IEnumerable<CustomerChoice> QuickTimes()
    {
        (string Key, int Days, TimeSpan Time)[] choices =
        [
            (nameof(LocalizationService.CareTimeAfternoon), 0, s_afternoon),
            (nameof(LocalizationService.CareTimeMorning), 1, s_morning),
            (nameof(LocalizationService.CareTimeThreeDays), 3, s_morning),
            (nameof(LocalizationService.CareTimeNextWeek), 7, s_morning),
        ];
        DateTimeOffset now = _time.GetUtcNow();
        return choices
            .Select(c => new CustomerChoice(this.At(c.Days, c.Time), _loc.Get(c.Key)))
            .Where(c => (DateTimeOffset)c.Value > now);
    }

    private DateTimeOffset At(int days, TimeSpan time)
    {
        TimeZoneInfo zone = _time.LocalTimeZone;
        DateTime local = DateTime.SpecifyKind(
            TimeZoneInfo.ConvertTime(_time.GetUtcNow(), zone).Date.AddDays(days) + time, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(local))
        {
            local = local.AddHours(1);
        }

        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, zone), TimeSpan.Zero);
    }

    [RelayCommand]
    private void ChooseKind(CustomerChoice? choice)
    {
        foreach (CustomerChoice kind in this.Kinds)
        {
            kind.IsSelected = ReferenceEquals(kind, choice);
        }
    }

    [RelayCommand]
    private Task ChooseTimeAsync(CustomerChoice? choice)
        => choice?.Value is DateTimeOffset at ? this.SaveAtAsync(at) : Task.CompletedTask;

    [RelayCommand]
    private Task SaveOwnAsync()
    {
        if (!this.Own.TryRead(out DateTimeOffset at, out _))
        {
            this.Refusal = _loc.Get(this.UnreadableKey());
            return Task.CompletedTask;
        }

        return this.SaveAtAsync(at);
    }

    private string UnreadableKey()
    {
        if (this.Own.Date is not { } date || this.Own.Time is not { } time)
        {
            return nameof(LocalizationService.CareTaskTimeRequired);
        }

        DateTime local = DateTime.SpecifyKind(date.Date + time, DateTimeKind.Unspecified);
        return _time.LocalTimeZone.IsInvalidTime(local) ? nameof(LocalizationService.CareTaskTimeSkipped) : nameof(LocalizationService.CareTaskTimePast);
    }

    // A one-tap time may have passed while the form was open.
    private Task SaveAtAsync(DateTimeOffset at)
    {
        if (at <= _time.GetUtcNow())
        {
            this.Refusal = _loc.CareTaskTimePast;
            this.Times.ReplaceAll(this.QuickTimes());
            return Task.CompletedTask;
        }

        this.Refusal = string.Empty;
        return _save(new CustomerTaskDraft(this.ChosenKind, this.Note.Trim(), at, _memberId));
    }

    [RelayCommand]
    private Task ToggleMembersAsync()
    {
        this.IsChoosingMember = !this.IsChoosingMember;
        if (!this.IsChoosingMember)
        {
            this.Search.Close();
            return Task.CompletedTask;
        }

        this.MemberQuery = string.Empty;
        return this.Search.OpenAsync();
    }

    [RelayCommand]
    private void ChooseMember(ConversationMemberItem? member)
    {
        _memberId = member?.MemberId ?? Guid.Empty;
        this.MemberName = member?.DisplayName ?? _loc.CareTaskForMe;
        this.IsChoosingMember = false;
        this.Search.Close();
    }

    [RelayCommand]
    private void Dismiss() => this.Close();

    partial void OnMemberQueryChanged(string value) => this.Search.SetQuery(value);

    private void ShowMembers() => this.Members.ReplaceAll(this.Search.Results);

    private void NotifyWindow() => this.OnPropertyChanged(nameof(this.IsAfterReplyWindow));
}

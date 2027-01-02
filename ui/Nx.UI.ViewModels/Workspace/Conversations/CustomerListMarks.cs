// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.ViewModels.Workspace.Omnichannel.CustomerCare;

namespace Nx.UI.ViewModels.Workspace.Conversations;

/// <summary>
/// The step dot and the task bell of the customer rows, from what each conversation carries: no request for a row.
/// One timer turns a row red when its task becomes overdue, and at midnight gives today's tasks their bell.
/// </summary>
internal sealed class CustomerListMarks : IDisposable
{
    private readonly CustomerStageCatalog _stages;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly Func<IReadOnlyList<ConversationListItemViewModel>> _rows;
    private readonly Func<Guid, ConversationRoomItem?> _room;
    private readonly DeadlineTimer _clock;

    public CustomerListMarks(
        CustomerStageCatalog stages,
        LocalizationService localization,
        TimeProvider time,
        Action<Action> post,
        Func<IReadOnlyList<ConversationListItemViewModel>> rows,
        Func<Guid, ConversationRoomItem?> room)
    {
        _stages = stages;
        _loc = localization;
        _time = time;
        _rows = rows;
        _room = room;
        _clock = new DeadlineTimer(time, post, this.NextChange, this.ShowAll, TimeSpan.FromHours(1));
        _stages.Changed += this.ShowAll;
    }

    public void Apply(ConversationListItemViewModel row, ConversationRoomItem room)
    {
        bool customer = room is { Section: WorkspaceSection.Omnichannel, IsGroup: false };
        Guid stageId = customer ? room.OpenDealStageId : Guid.Empty;
        if (stageId != Guid.Empty)
        {
            _stages.EnsureLoaded();
        }

        CustomerDealStage? stage = stageId == Guid.Empty ? null : _stages.Find(stageId);
        row.StageColorArgb = stage?.ColorArgb ?? 0;
        row.StageText = stage is null ? string.Empty : _loc.Format(nameof(LocalizationService.CareListStepFormat), stage.Name);
        row.StageName = stage?.Name ?? string.Empty;
        row.HasStage = stage is not null;

        DateTimeOffset now = _time.GetUtcNow();
        DateTimeOffset? due = customer ? room.TaskDueUtc : null;
        bool overdue = due <= now;
        bool today = due is { } at && this.LocalDate(at) == this.LocalDate(now);
        row.IsTaskOverdue = overdue;
        row.TaskDueText = overdue ? _loc.CareListTaskOverdue : today ? _loc.CareListTaskToday : string.Empty;
        row.TaskDueLine = due is { } time && (overdue || today)
            ? _loc.Format(overdue ? nameof(LocalizationService.CareListDueOverdueFormat) : nameof(LocalizationService.CareListDueTodayFormat), this.DueText(time, now))
            : string.Empty;
        row.HasTaskBell = overdue || today;
    }

    /// <summary>Arms the timer for the rows as they are now.</summary>
    public void Rearm() => _clock.Rearm();

    public void Dispose()
    {
        _stages.Changed -= this.ShowAll;
        _clock.Dispose();
    }

    // The hour of a task of today, the day of an older one.
    private string DueText(DateTimeOffset due, DateTimeOffset now)
        => TimeZoneInfo.ConvertTime(due, _time.LocalTimeZone)
            .ToString(this.LocalDate(due) == this.LocalDate(now) ? "HH:mm" : "dd/MM", CultureInfo.InvariantCulture);

    private DateTime LocalDate(DateTimeOffset instant) => TimeZoneInfo.ConvertTime(instant, _time.LocalTimeZone).Date;

    private void ShowAll()
    {
        foreach (ConversationListItemViewModel row in _rows())
        {
            if (_room(row.RoomId) is { } room)
            {
                this.Apply(row, room);
            }
        }
    }

    // The next task to pass its time, or else the next midnight while a row waits for a later day.
    private DateTimeOffset? NextChange()
    {
        DateTimeOffset now = _time.GetUtcNow();
        DateTimeOffset? next = null;
        foreach (ConversationListItemViewModel row in _rows())
        {
            if (_room(row.RoomId)?.TaskDueUtc is { } due && due > now)
            {
                DateTimeOffset change = this.LocalDate(due) == this.LocalDate(now) ? due : this.NextMidnight(now);
                next = next is { } held && held <= change ? held : change;
            }
        }

        return next;
    }

    private DateTimeOffset NextMidnight(DateTimeOffset now)
    {
        DateTime midnight = DateTime.SpecifyKind(this.LocalDate(now).AddDays(1), DateTimeKind.Unspecified);
        return _time.LocalTimeZone.IsInvalidTime(midnight)
            ? now.AddHours(1)
            : new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(midnight, _time.LocalTimeZone), TimeSpan.Zero);
    }
}

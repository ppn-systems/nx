// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Operations;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Workspace.Omnichannel;

namespace Nx.UI.ViewModels.Workspace.Omnichannel.Groups;

/// <summary>One row in the omnichannel group board (note, reminder, or pinned message).</summary>
public sealed class ChannelGroupBoardRowViewModel
{
    internal ChannelGroupBoardRowViewModel(
        string title,
        string subtitle,
        string badgeText,
        string timestampText,
        bool canEdit,
        bool canRemove,
        IRelayCommand? editCommand,
        IRelayCommand? removeCommand)
    {
        this.Title = title;
        this.Subtitle = subtitle;
        this.BadgeText = badgeText;
        this.TimestampText = timestampText;
        this.CanEdit = canEdit;
        this.CanRemove = canRemove;
        this.EditCommand = editCommand;
        this.RemoveCommand = removeCommand;
    }

    /// <summary>Primary display text.</summary>
    public string Title { get; }

    /// <summary>Secondary display text.</summary>
    public string Subtitle { get; }

    /// <summary>Optional badge text.</summary>
    public string BadgeText { get; }

    /// <summary>Formatted timestamp text.</summary>
    public string TimestampText { get; }

    /// <summary>Whether the edit button is visible.</summary>
    public bool CanEdit { get; }

    /// <summary>Whether the remove/unpin button is visible.</summary>
    public bool CanRemove { get; }

    /// <summary>Whether <see cref="BadgeText"/> is non-empty.</summary>
    public bool HasBadge => !string.IsNullOrWhiteSpace(this.BadgeText);

    /// <summary>Starts editing this row.</summary>
    public IRelayCommand? EditCommand { get; }

    /// <summary>Removes or unpins this row.</summary>
    public IRelayCommand? RemoveCommand { get; }
}

/// <summary>Manages notes, reminders, and pinned messages for an external channel conversation.</summary>
public sealed partial class ChannelGroupBoardViewModel : ObservableObject, IDisposable
{
    private readonly ChannelGroupOperationAwaiter _awaiter;
    private readonly LocalizationService _loc;
    private readonly Func<bool> _canHandle;
    private readonly Func<Guid> _roomId;
    private readonly Func<bool> _isGroup;
    private CancellationTokenSource? _cts;
    private string _editingId = string.Empty;

    internal ChannelGroupBoardViewModel(
        ChannelGroupOperationAwaiter awaiter,
        LocalizationService loc,
        Func<bool> canHandle,
        Func<Guid> roomId,
        Func<bool> isGroup)
    {
        _awaiter = awaiter;
        _loc = loc;
        _canHandle = canHandle;
        _roomId = roomId;
        _isGroup = isGroup;

        DateTimeOffset now = DateTimeOffset.Now.AddHours(1);
        this.ReminderDate = now.Date;
        this.ReminderTime = new TimeSpan(now.Hour, now.Minute, 0);
    }

    /// <summary>Loaded board items for the active tab.</summary>
    public ObservableCollection<ChannelGroupBoardRowViewModel> Items { get; } = [];

    /// <summary>Active board tab.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotesTab))]
    [NotifyPropertyChangedFor(nameof(IsRemindersTab))]
    [NotifyPropertyChangedFor(nameof(IsPinsTab))]
    [NotifyPropertyChangedFor(nameof(CanCompose))]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial ChannelGroupBoardTab SelectedTab { get; set; } = ChannelGroupBoardTab.Notes;

    /// <summary>True when viewing group notes.</summary>
    public bool IsNotesTab => this.SelectedTab == ChannelGroupBoardTab.Notes;

    /// <summary>True when viewing reminders.</summary>
    public bool IsRemindersTab => this.SelectedTab == ChannelGroupBoardTab.Reminders;

    /// <summary>True when viewing pinned messages.</summary>
    public bool IsPinsTab => this.SelectedTab == ChannelGroupBoardTab.Pins;

    /// <summary>True when a create/edit form is available on the active tab.</summary>
    public bool CanCompose => _canHandle() && !this.IsPinsTab;

    /// <summary>True while loading or executing a board operation.</summary>
    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    /// <summary>True when the active tab has no items and is not loading.</summary>
    public bool IsEmpty => !this.IsBusy && this.Items.Count == 0;

    /// <summary>Draft note or reminder text.</summary>
    [ObservableProperty]
    public partial string DraftText { get; set; } = string.Empty;

    /// <summary>Whether to pin a created/edited group note to top.</summary>
    [ObservableProperty]
    public partial bool PinToTop { get; set; }

    /// <summary>Selected due date for reminders.</summary>
    [ObservableProperty]
    public partial DateTimeOffset? ReminderDate { get; set; }

    /// <summary>Selected due time for reminders.</summary>
    [ObservableProperty]
    public partial TimeSpan? ReminderTime { get; set; }

    /// <summary>True while editing an existing note or reminder.</summary>
    [ObservableProperty]
    public partial bool IsEditing { get; set; }

    /// <summary>Status or failure message.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatusText))]
    public partial string StatusText { get; set; } = string.Empty;

    /// <summary>Whether <see cref="StatusText"/> is non-empty.</summary>
    public bool HasStatusText => !string.IsNullOrWhiteSpace(this.StatusText);

    [RelayCommand]
    private Task SelectNotesTabAsync() => this.SwitchTabAsync(ChannelGroupBoardTab.Notes);

    [RelayCommand]
    private Task SelectRemindersTabAsync() => this.SwitchTabAsync(ChannelGroupBoardTab.Reminders);

    [RelayCommand]
    private Task SelectPinsTabAsync() => this.SwitchTabAsync(ChannelGroupBoardTab.Pins);

    [RelayCommand]
    private Task RefreshAsync() => this.LoadAsync();

    [RelayCommand]
    private void CancelEdit()
    {
        _editingId = string.Empty;
        this.IsEditing = false;
        this.DraftText = string.Empty;
        this.PinToTop = false;
    }

    [RelayCommand]
    private async Task SubmitAsync()
    {
        Guid roomId = _roomId();
        string text = this.DraftText.Trim();
        if (roomId == Guid.Empty || string.IsNullOrEmpty(text) || this.IsBusy || !this.CanCompose)
        {
            return;
        }

        this.IsBusy = true;
        this.StatusText = string.Empty;
        try
        {
            ChannelToolExecutionRequest request;
            if (this.IsNotesTab)
            {
                ChannelWorkspaceOperationKind kind = this.IsEditing
                    ? ChannelWorkspaceOperationKind.EditGroupNote
                    : ChannelWorkspaceOperationKind.CreateGroupNote;
                request = new ChannelToolExecutionRequest(roomId, Guid.Empty, Guid.Empty, kind, _editingId, string.Empty, text, 0, 0, this.PinToTop, Guid.Empty, []);
            }
            else
            {
                DateTimeOffset date = this.ReminderDate ?? DateTimeOffset.Now;
                TimeSpan time = this.ReminderTime ?? TimeSpan.Zero;
                long startMs = new DateTimeOffset(date.Date.Add(time), TimeZoneInfo.Local.GetUtcOffset(date.Date)).ToUnixTimeMilliseconds();
                ChannelWorkspaceOperationKind kind = this.IsEditing
                    ? ChannelWorkspaceOperationKind.EditReminder
                    : ChannelWorkspaceOperationKind.CreateReminder;
                request = new ChannelToolExecutionRequest(roomId, Guid.Empty, Guid.Empty, kind, _editingId, string.Empty, text, startMs, 0, false, Guid.Empty, []);
            }

            ChannelToolResult result = await _awaiter.ExecuteAsync(request, this.NextToken()).ConfigureAwait(true);
            if (result.Status == OpStatus.Ok && result.State == ChannelOperationState.Succeeded)
            {
                this.CancelEdit();
                await this.LoadCoreAsync().ConfigureAwait(true);
            }
            else
            {
                this.StatusText = string.IsNullOrWhiteSpace(result.FailureReason)
                    ? _loc.ChannelToolsRequestFailed
                    : result.FailureReason;
            }
        }
        finally
        {
            this.IsBusy = false;
            this.OnPropertyChanged(nameof(this.IsEmpty));
        }
    }

    internal void Clear()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
        this.CancelEdit();
        this.Items.Clear();
        this.StatusText = string.Empty;
        this.IsBusy = false;
        this.OnPropertyChanged(nameof(this.IsEmpty));
        this.OnPropertyChanged(nameof(this.CanCompose));
    }

    internal Task LoadAsync() => this.LoadCoreAsync();

    private Task SwitchTabAsync(ChannelGroupBoardTab tab)
    {
        this.SelectedTab = tab;
        if (tab == ChannelGroupBoardTab.Notes && !_isGroup())
        {
            this.SelectedTab = ChannelGroupBoardTab.Reminders;
        }

        this.CancelEdit();
        return this.LoadCoreAsync();
    }

    private async Task LoadCoreAsync()
    {
        Guid roomId = _roomId();
        if (roomId == Guid.Empty)
        {
            return;
        }

        if (this.SelectedTab == ChannelGroupBoardTab.Notes && !_isGroup())
        {
            this.SelectedTab = ChannelGroupBoardTab.Reminders;
        }

        this.IsBusy = true;
        this.StatusText = string.Empty;
        this.OnPropertyChanged(nameof(this.IsEmpty));
        try
        {
            ChannelWorkspaceOperationKind kind = this.SelectedTab switch
            {
                ChannelGroupBoardTab.Notes => ChannelWorkspaceOperationKind.ListGroupBoard,
                ChannelGroupBoardTab.Reminders => ChannelWorkspaceOperationKind.ListReminders,
                ChannelGroupBoardTab.Pins => ChannelWorkspaceOperationKind.ListPinnedMessages,
                _ => ChannelWorkspaceOperationKind.ListGroupBoard,
            };

            CancellationToken ct = this.NextToken();
            ChannelToolResult result = await _awaiter.ExecuteAsync(
                new ChannelToolExecutionRequest(roomId, Guid.Empty, Guid.Empty, kind, string.Empty, string.Empty, string.Empty, 1, 20, false, Guid.Empty, []),
                ct).ConfigureAwait(true);

            if (ct.IsCancellationRequested || roomId != _roomId())
            {
                return;
            }

            this.Items.Clear();
            if (result.Status == OpStatus.Ok && result.State == ChannelOperationState.Succeeded)
            {
                bool canHandle = _canHandle();
                for (int i = 0; i < result.Items.Count; i++)
                {
                    ChannelToolItem item = result.Items[i];
                    string ts = item.TimestampUnixMs > 0
                        ? DateTimeOffset.FromUnixTimeMilliseconds(item.TimestampUnixMs).ToLocalTime().ToString("g", CultureInfo.CurrentCulture)
                        : string.Empty;

                    IRelayCommand? editCmd = canHandle && !this.IsPinsTab
                        ? new RelayCommand(() => this.BeginEdit(item))
                        : null;
                    IRelayCommand? removeCmd = canHandle && !this.IsNotesTab
                        ? new AsyncRelayCommand(() => this.RemoveItemAsync(item.Id))
                        : null;

                    this.Items.Add(new ChannelGroupBoardRowViewModel(
                        item.Title,
                        item.Subtitle,
                        item.Badge,
                        ts,
                        editCmd is not null,
                        removeCmd is not null,
                        editCmd,
                        removeCmd));
                }
            }
            else if (!string.IsNullOrWhiteSpace(result.FailureReason))
            {
                this.StatusText = result.FailureReason;
            }
        }
        finally
        {
            this.IsBusy = false;
            this.OnPropertyChanged(nameof(this.IsEmpty));
            this.OnPropertyChanged(nameof(this.CanCompose));
        }
    }

    private void BeginEdit(ChannelToolItem item)
    {
        _editingId = item.Id;
        this.DraftText = item.Title;
        if (this.IsRemindersTab && item.TimestampUnixMs > 0)
        {
            DateTimeOffset dt = DateTimeOffset.FromUnixTimeMilliseconds(item.TimestampUnixMs).ToLocalTime();
            this.ReminderDate = dt.Date;
            this.ReminderTime = dt.TimeOfDay;
        }

        this.IsEditing = true;
    }

    private async Task RemoveItemAsync(string targetId)
    {
        Guid roomId = _roomId();
        if (roomId == Guid.Empty || string.IsNullOrEmpty(targetId) || this.IsBusy || !_canHandle())
        {
            return;
        }

        this.IsBusy = true;
        this.StatusText = string.Empty;
        try
        {
            ChannelWorkspaceOperationKind kind = this.IsPinsTab
                ? ChannelWorkspaceOperationKind.UnpinMessage
                : ChannelWorkspaceOperationKind.RemoveReminder;
            ChannelToolResult result = await _awaiter.ExecuteAsync(
                new ChannelToolExecutionRequest(roomId, Guid.Empty, Guid.Empty, kind, targetId, string.Empty, string.Empty, 0, 0, false, Guid.Empty, []),
                this.NextToken()).ConfigureAwait(true);

            if (result.Status == OpStatus.Ok && result.State == ChannelOperationState.Succeeded)
            {
                await this.LoadCoreAsync().ConfigureAwait(true);
            }
            else
            {
                this.StatusText = string.IsNullOrWhiteSpace(result.FailureReason)
                    ? _loc.ChannelToolsRequestFailed
                    : result.FailureReason;
            }
        }
        finally
        {
            this.IsBusy = false;
            this.OnPropertyChanged(nameof(this.IsEmpty));
        }
    }

    /// <summary>Cancels and disposes pending board load operations.</summary>
    public void Dispose()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
    }

    private CancellationToken NextToken()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        return _cts.Token;
    }
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Omnichannel.Operations;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Core.Workspace.Omnichannel;
using Nx.UI.ViewModels.Abstractions;

namespace Nx.UI.ViewModels.Workspace.Omnichannel;

/// <summary>One formatted item row displayed by <see cref="ChannelToolsDialogViewModel"/>.</summary>
public sealed record ChannelToolResultRow(string PrimaryText, string SecondaryText, string DetailText, string BadgeText);

/// <summary>Dialog view model for running extended channel workspace operations on an omnichannel conversation.</summary>
public sealed partial class ChannelToolsDialogViewModel : ObservableObject, IDisposable
{
    private readonly IChannelToolsWorkspaceSession _tools;
    private readonly LocalizationService _loc;
    private readonly IActiveRoomContext _room;
    private readonly Func<Guid, ConversationRoomItem?> _findRoom;
    private readonly Func<bool> _canRead;
    private Guid _activeCommandId;
    private Guid _lastRoomId;
    private bool _disposed;

    /// <summary>Initializes a new <see cref="ChannelToolsDialogViewModel"/>.</summary>
    public ChannelToolsDialogViewModel(
        IChannelToolsWorkspaceSession tools,
        LocalizationService loc,
        IActiveRoomContext room,
        Func<Guid, ConversationRoomItem?> findRoom,
        Func<bool> canRead)
    {
        ArgumentNullException.ThrowIfNull(tools);
        ArgumentNullException.ThrowIfNull(loc);
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(findRoom);
        ArgumentNullException.ThrowIfNull(canRead);
        _tools = tools;
        _loc = loc;
        _room = room;
        _findRoom = findRoom;
        _canRead = canRead;

        _tools.OperationFinished += this.OnOperationFinished;
        _tools.LiveSignalReceived += this.OnLiveSignalReceived;
        if (room is INotifyPropertyChanged notifier)
        {
            notifier.PropertyChanged += this.OnRoomPropertyChanged;
        }

        this.RefreshCapabilities();
    }

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L => _loc;

    /// <summary>Available operations for the active omnichannel conversation.</summary>
    public ObservableCollection<ChannelWorkspaceOperationDescriptor> Operations { get; } = [];

    /// <summary>Formatted result items returned by the last operation.</summary>
    public ObservableCollection<ChannelToolResultRow> ResultRows { get; } = [];

    /// <summary>Whether the channel tools entry button is shown.</summary>
    [ObservableProperty]
    public partial bool CanOpen { get; set; }

    /// <summary>Whether the dialog is open.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>Whether a command is currently executing.</summary>
    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    /// <summary>Selected operation descriptor.</summary>
    [ObservableProperty]
    public partial ChannelWorkspaceOperationDescriptor? SelectedOperation { get; set; }

    /// <summary>Localized category + name label for the selected operation.</summary>
    [ObservableProperty]
    public partial string SelectedOperationLabel { get; set; } = string.Empty;

    /// <summary>Target id input.</summary>
    [ObservableProperty]
    public partial string TargetId { get; set; } = string.Empty;

    /// <summary>Secondary value input.</summary>
    [ObservableProperty]
    public partial string SecondaryValue { get; set; } = string.Empty;

    /// <summary>Text input.</summary>
    [ObservableProperty]
    public partial string TextValue { get; set; } = string.Empty;

    /// <summary>Primary numeric input text.</summary>
    [ObservableProperty]
    public partial string NumberText { get; set; } = string.Empty;

    /// <summary>Secondary numeric input text.</summary>
    [ObservableProperty]
    public partial string SecondNumberText { get; set; } = string.Empty;

    /// <summary>Boolean flag input.</summary>
    [ObservableProperty]
    public partial bool FlagValue { get; set; }

    /// <summary>Comma or newline separated target id list.</summary>
    [ObservableProperty]
    public partial string ItemsText { get; set; } = string.Empty;

    /// <summary>Current status or summary text.</summary>
    [ObservableProperty]
    public partial string StatusText { get; set; } = string.Empty;

    /// <summary>Latest live signal text for the active conversation.</summary>
    [ObservableProperty]
    public partial string LiveSignalText { get; set; } = string.Empty;

    /// <summary>Whether <see cref="LiveSignalText"/> is non-empty.</summary>
    public bool HasLiveSignal => !string.IsNullOrWhiteSpace(this.LiveSignalText);

    /// <summary>Whether an active command can be polled.</summary>
    public bool CanRefresh => _activeCommandId != Guid.Empty && !this.IsBusy;

    /// <summary>Whether target id input is shown.</summary>
    public bool UsesTargetId => this.SelectedOperation?.UsesTargetId ?? false;

    /// <summary>Whether secondary value input is shown.</summary>
    public bool UsesSecondaryValue => this.SelectedOperation?.UsesSecondaryValue ?? false;

    /// <summary>Whether text input is shown.</summary>
    public bool UsesTextValue => this.SelectedOperation?.UsesTextValue ?? false;

    /// <summary>Whether primary number input is shown.</summary>
    public bool UsesNumberValue => this.SelectedOperation?.UsesNumberValue ?? false;

    /// <summary>Whether secondary number input is shown.</summary>
    public bool UsesSecondNumberValue => this.SelectedOperation?.UsesSecondNumberValue ?? false;

    /// <summary>Whether flag input is shown.</summary>
    public bool UsesFlagValue => this.SelectedOperation?.UsesFlagValue ?? false;

    /// <summary>Whether items list input is shown.</summary>
    public bool UsesItems => this.SelectedOperation?.UsesItems ?? false;

    partial void OnSelectedOperationChanged(ChannelWorkspaceOperationDescriptor? value)
    {
        this.SelectedOperationLabel = value is null
            ? string.Empty
            : $"{ChannelWorkspaceOperationCatalog.FormatCategory(value.Category, _loc)} · {value.DisplayName}";
        this.OnPropertyChanged(nameof(this.UsesTargetId));
        this.OnPropertyChanged(nameof(this.UsesSecondaryValue));
        this.OnPropertyChanged(nameof(this.UsesTextValue));
        this.OnPropertyChanged(nameof(this.UsesNumberValue));
        this.OnPropertyChanged(nameof(this.UsesSecondNumberValue));
        this.OnPropertyChanged(nameof(this.UsesFlagValue));
        this.OnPropertyChanged(nameof(this.UsesItems));
    }

    partial void OnLiveSignalTextChanged(string value)
        => this.OnPropertyChanged(nameof(this.HasLiveSignal));

    /// <summary>Opens the channel tools dialog for the active conversation.</summary>
    [RelayCommand]
    public void Open()
    {
        this.RefreshCapabilities();
        if (!this.CanOpen)
        {
            return;
        }

        this.StatusText = string.Empty;
        this.ResultRows.Clear();
        this.IsOpen = true;
    }

    /// <summary>Closes the dialog.</summary>
    [RelayCommand]
    public void Close()
    {
        this.IsOpen = false;
        this.IsBusy = false;
    }

    /// <summary>Runs the selected channel operation.</summary>
    [RelayCommand]
    public async Task RunAsync()
    {
        if (this.IsBusy || this.SelectedOperation is null)
        {
            return;
        }

        ConversationRoomItem? room = _findRoom(_room.ActiveRoomId);
        if (room is null || room.Section != WorkspaceSection.Omnichannel)
        {
            return;
        }

        _ = long.TryParse(this.NumberText, NumberStyles.Integer, CultureInfo.InvariantCulture, out long numberValue);
        _ = long.TryParse(this.SecondNumberText, NumberStyles.Integer, CultureInfo.InvariantCulture, out long secondNumberValue);
        string[] items = string.IsNullOrWhiteSpace(this.ItemsText)
            ? []
            : [.. this.ItemsText.Split([',', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];

        this.IsBusy = true;
        this.StatusText = ChannelWorkspaceOperationCatalog.FormatState(ChannelOperationState.Pending, _loc);
        this.ResultRows.Clear();
        this.OnPropertyChanged(nameof(this.CanRefresh));

        ChannelToolResult result = await _tools.RunOperationAsync(
            new ChannelToolExecutionRequest(
                room.RoomId,
                Guid.Empty,
                Guid.Empty,
                this.SelectedOperation.Kind,
                this.TargetId.Trim(),
                this.SecondaryValue.Trim(),
                this.TextValue,
                numberValue,
                secondNumberValue,
                this.FlagValue,
                Guid.Empty,
                items)).ConfigureAwait(true);

        _activeCommandId = result.CommandId;
        this.OnPropertyChanged(nameof(this.CanRefresh));
        this.ApplyResult(result);
    }

    /// <summary>Polls the active command result.</summary>
    [RelayCommand]
    public async Task RefreshAsync()
    {
        if (_activeCommandId == Guid.Empty || this.IsBusy)
        {
            return;
        }

        this.IsBusy = true;
        this.OnPropertyChanged(nameof(this.CanRefresh));
        ChannelToolResult result = await _tools.GetOperationResultAsync(_activeCommandId).ConfigureAwait(true);
        this.ApplyResult(result);
    }

    /// <summary>Refreshes capability state when the active room changes.</summary>
    public void RefreshCapabilities()
    {
        this.Operations.Clear();
        ConversationRoomItem? room = _room.ActiveRoom ?? _findRoom(_room.ActiveRoomId);
        Guid roomId = room?.RoomId ?? Guid.Empty;
        if (roomId != _lastRoomId)
        {
            _lastRoomId = roomId;
            _activeCommandId = Guid.Empty;
            this.LiveSignalText = string.Empty;
            this.StatusText = string.Empty;
            this.ResultRows.Clear();
            this.IsOpen = false;
            this.IsBusy = false;
            this.OnPropertyChanged(nameof(this.CanRefresh));
        }

        if (room is null || room.Section != WorkspaceSection.Omnichannel || room.ExternalChannel is not { } kind || !_canRead())
        {
            this.CanOpen = false;
            this.SelectedOperation = null;
            return;
        }

        ChannelCapabilities caps = ChannelCapabilitiesTable.For(kind);
        List<ChannelWorkspaceOperationDescriptor> ops = ChannelWorkspaceOperationCatalog.ForCapabilities(caps);
        for (int i = 0; i < ops.Count; i++)
        {
            this.Operations.Add(ops[i]);
        }

        this.CanOpen = ChannelWorkspaceOperationCatalog.SupportsAny(caps) && this.Operations.Count > 0;
        this.SelectedOperation = this.Operations.Count > 0 ? this.Operations[0] : null;
    }

    private void OnRoomPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(IActiveRoomContext.ActiveRoomId) or nameof(IActiveRoomContext.ActiveRoom) or null)
        {
            this.RefreshCapabilities();
        }
    }

    private void OnOperationFinished(ChannelToolResult result)
    {
        if (result.CommandId == Guid.Empty || result.CommandId != _activeCommandId)
        {
            return;
        }

        this.ApplyResult(result);
    }

    private void OnLiveSignalReceived(ChannelToolLiveSignal signal)
    {
        if (signal.ConversationId != Guid.Empty && signal.ConversationId != _room.ActiveRoomId)
        {
            return;
        }

        string label = ChannelWorkspaceOperationCatalog.FormatLiveSignal(signal.Kind, _loc);
        string accountTag = signal.ChannelAccountId == Guid.Empty ? string.Empty : $" [{signal.ChannelAccountId:N}]";
        this.LiveSignalText = string.IsNullOrWhiteSpace(signal.SummaryCode)
            ? $"{label} ({signal.OccurredAtUnixMs.ToString(CultureInfo.InvariantCulture)}){accountTag}"
            : $"{label}: {signal.SummaryCode} ({signal.OccurredAtUnixMs.ToString(CultureInfo.InvariantCulture)}){accountTag}";
    }

    private void ApplyResult(ChannelToolResult result)
    {
        if (result.Status != OpStatus.Ok)
        {
            this.IsBusy = false;
            this.StatusText = _loc.ChannelToolsRequestFailed;
            this.OnPropertyChanged(nameof(this.CanRefresh));
            return;
        }

        if (result.State == ChannelOperationState.Pending)
        {
            this.StatusText = ChannelWorkspaceOperationCatalog.FormatState(result.State, _loc);
            return;
        }

        this.IsBusy = false;
        this.OnPropertyChanged(nameof(this.CanRefresh));

        string stateLabel = ChannelWorkspaceOperationCatalog.FormatState(result.State, _loc);
        if (result.State != ChannelOperationState.Succeeded)
        {
            this.StatusText = string.IsNullOrWhiteSpace(result.FailureReason)
                ? stateLabel
                : $"{stateLabel}: {result.FailureReason}";
            return;
        }

        string acct = result.AccountId == Guid.Empty ? string.Empty : $" [{result.AccountId:N}]";
        this.StatusText = string.IsNullOrWhiteSpace(result.TextResult)
            ? $"{stateLabel} · {result.SummaryCode} ({result.NumberResult.ToString(CultureInfo.InvariantCulture)}){acct}"
            : $"{stateLabel} · {result.SummaryCode}: {result.TextResult} ({result.NumberResult.ToString(CultureInfo.InvariantCulture)}){acct}";

        this.ResultRows.Clear();
        for (int i = 0; i < result.Items.Count; i++)
        {
            ChannelToolItem item = result.Items[i];
            string primary = string.IsNullOrWhiteSpace(item.Title) ? item.Id : $"{item.Title} ({item.Id})";
            string secondary = string.IsNullOrWhiteSpace(item.SecondaryId)
                ? item.Subtitle
                : $"{item.Subtitle} [{item.SecondaryId}]";
            string detail = $"{item.Detail} · {item.Count.ToString(CultureInfo.InvariantCulture)} · {item.TimestampUnixMs.ToString(CultureInfo.InvariantCulture)} · {item.Enabled}";
            this.ResultRows.Add(new ChannelToolResultRow(primary, secondary, detail, item.Badge));
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _tools.OperationFinished -= this.OnOperationFinished;
        _tools.LiveSignalReceived -= this.OnLiveSignalReceived;
        if (_room is INotifyPropertyChanged notifier)
        {
            notifier.PropertyChanged -= this.OnRoomPropertyChanged;
        }
    }
}

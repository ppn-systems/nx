// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Rooms.Abstractions;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace.Composer;
using Nx.UI.ViewModels.Workspace.Notices;

namespace Nx.UI.ViewModels.Workspace.Conversations.Labels;

/// <summary>
/// Manages conversation labels, sidebar multi-label filtering, and the Manage / Add / Edit Label dialog.
/// </summary>
public sealed partial class ConversationLabelManagerViewModel : ObservableObject
{
    private readonly IConversationLabelWorkspaceSession _session;
    private readonly LocalizationService _loc;
    private readonly Func<IReadOnlyList<ConversationRoomItem>> _getRooms;
    private readonly Action _onLabelsOrFiltersChanged;
    private readonly HashSet<Guid> _checkedFilterLabelIds = [];
    private Guid _editingLabelId;
    private readonly Func<OpStatus, string>? _saveFailureText;
    private bool _suppressFilterCallback;

    /// <summary>Initializes a new <see cref="ConversationLabelManagerViewModel"/>.</summary>
    public ConversationLabelManagerViewModel(
        IConversationLabelWorkspaceSession session,
        LocalizationService localization,
        Func<IReadOnlyList<ConversationRoomItem>> getRooms,
        Action onLabelsOrFiltersChanged,
        bool isOrganizationScoped = false,
        Func<OpStatus, string>? saveFailureText = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(getRooms);
        ArgumentNullException.ThrowIfNull(onLabelsOrFiltersChanged);

        _session = session;
        _loc = localization;
        _getRooms = getRooms;
        _onLabelsOrFiltersChanged = onLabelsOrFiltersChanged;
        this.IsOrganizationScoped = isOrganizationScoped;
        _saveFailureText = saveFailureText;
        this.FormNotice = new ActionNotice(localization);
        this.ListNotice = new ActionNotice(localization);

        for (byte i = 0; i < 8; i++)
        {
            this.ColorSwatches.Add(new LabelColorSwatchViewModel(i, this.SelectColor));
        }

        this.SelectColor(0);
    }

    /// <summary>Carries the result of a save to the form it was made in.</summary>
    internal ActionNotice FormNotice { get; }

    /// <summary>Carries the result of a delete to the list it was made in.</summary>
    internal ActionNotice ListNotice { get; }

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L => _loc;

    /// <summary>True when managing organization-shared omnichannel labels rather than personal chat labels.</summary>
    public bool IsOrganizationScoped { get; }

    /// <summary>Localized Manage Labels dialog title for the active scope.</summary>
    public string DialogTitle => this.IsOrganizationScoped
        ? _loc.ManageOrganizationLabelsDialogTitle
        : _loc.ManageLabelsDialogTitle;

    /// <summary>Localized Manage Labels dialog subtitle for the active scope.</summary>
    public string DialogSubtitle => this.IsOrganizationScoped
        ? _loc.OrganizationLabelsSubtitle
        : _loc.YourLabelsSubtitle;

    /// <summary>Localized Manage Labels button text shown in filter and quick-assign flyouts.</summary>
    public string ManageButtonLabel => this.IsOrganizationScoped
        ? _loc.ManageOrganizationLabelsButton
        : _loc.ManageLabelsButton;

    /// <summary>Ordered personal conversation labels for this workspace scope.</summary>
    public ObservableRangeList<ConversationLabelOptionViewModel> Items { get; } = [];

    /// <summary>Eight selectable label palette color swatches (<c>0..7</c>).</summary>
    public ObservableRangeList<LabelColorSwatchViewModel> ColorSwatches { get; } = [];

    /// <summary>All workspace rooms available to assign when creating/editing a label.</summary>
    public ObservableRangeList<LabelRoomOptionViewModel> AssignableRooms { get; } = [];

    /// <summary>Subset of <see cref="AssignableRooms"/> currently assigned to the label being edited.</summary>
    public ObservableRangeList<LabelRoomOptionViewModel> AssignedRooms { get; } = [];

    /// <summary>The most labels the sidebar filter takes at once.</summary>
    internal int MaxCheckedFilters { get; set; } = int.MaxValue;

    /// <summary>Raised when a label too many was checked; it is unchecked again.</summary>
    internal event Action? FilterRefused;

    /// <summary>The labels checked in the sidebar filter.</summary>
    internal IReadOnlyCollection<Guid> CheckedFilterLabelIds => _checkedFilterLabelIds;

    /// <summary>True when one or more labels are checked in the sidebar filter flyout.</summary>
    [ObservableProperty]
    public partial bool HasActiveFilter { get; set; }

    /// <summary>True when the Manage / Add / Edit Labels dialog is visible.</summary>
    [ObservableProperty]
    public partial bool IsDialogOpen { get; set; }

    /// <summary>True when viewing the Add or Edit Label sub-page instead of the Manage Labels list.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EditorTitle))]
    [NotifyPropertyChangedFor(nameof(SubmitButtonText))]
    public partial bool IsEditing { get; set; }

    /// <summary>True when editing an existing label; false when creating a new label.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EditorTitle))]
    [NotifyPropertyChangedFor(nameof(SubmitButtonText))]
    public partial bool IsExistingLabel { get; set; }

    /// <summary>Label name text bound in the Add/Edit form.</summary>
    [ObservableProperty]
    public partial string DraftName { get; set; } = string.Empty;

    /// <summary>Selected color index (<c>0..7</c>) in the Add/Edit form.</summary>
    [ObservableProperty]
    public partial int SelectedColorIndex { get; set; }

    /// <summary>True when the inline room assignment picker is expanded.</summary>
    [ObservableProperty]
    public partial bool IsRoomPickerExpanded { get; set; }

    /// <summary>Localized validation or server error shown in the Add/Edit form.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasValidationError))]
    public partial string ValidationError { get; set; } = string.Empty;

    /// <summary>Whether the member may create, edit and archive labels. Defaults to <see langword="true"/> for personal labels.</summary>
    [ObservableProperty]
    public partial bool CanManage { get; set; } = true;

    /// <summary>Neutral localized error from the last list action (archive), or empty.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActionError))]
    public partial string ActionError { get; set; } = string.Empty;

    /// <summary>True when <see cref="ActionError"/> is non-empty.</summary>
    public bool HasActionError => !string.IsNullOrEmpty(this.ActionError);

    /// <summary>True when <see cref="ValidationError"/> is non-empty.</summary>
    public bool HasValidationError => !string.IsNullOrEmpty(this.ValidationError);

    /// <summary>Localized header title for the Add/Edit form.</summary>
    public string EditorTitle => this.IsExistingLabel
        ? _loc.Get("EditLabelDialogTitle")
        : _loc.Get("AddNewLabelDialogTitle");

    /// <summary>Localized primary action button label for the Add/Edit form.</summary>
    public string SubmitButtonText => this.IsExistingLabel
        ? _loc.Get("SaveLabelButton")
        : _loc.Get("AddLabelButton");

    /// <summary>Replaces the current label list from server state.</summary>
    public void ApplyLabels(IReadOnlyList<ConversationLabelItem> labels)
    {
        ArgumentNullException.ThrowIfNull(labels);

        HashSet<Guid> validIds = [];
        List<ConversationLabelOptionViewModel> options = new(labels.Count);
        for (int i = 0; i < labels.Count; i++)
        {
            ConversationLabelItem item = labels[i];
            _ = validIds.Add(item.LabelId);
            options.Add(new ConversationLabelOptionViewModel(
                item.LabelId,
                item.Name,
                item.ColorIndex,
                item.SortOrder,
                item.RoomIds,
                _checkedFilterLabelIds.Contains(item.LabelId),
                this.OnItemFilterChanged,
                this.StartEditLabel,
                this.DeleteLabelAsync));
        }

        _ = _checkedFilterLabelIds.RemoveWhere(id => !validIds.Contains(id));
        _suppressFilterCallback = true;
        this.Items.ReplaceAll(options);
        _suppressFilterCallback = false;

        this.HasActiveFilter = _checkedFilterLabelIds.Count > 0;
        _onLabelsOrFiltersChanged();
    }

    /// <summary>
    /// Returns the union of room IDs matching checked label filters, or <see langword="null"/> when no label filter is active.
    /// </summary>
    public HashSet<Guid>? GetActiveFilterRoomSet()
    {
        if (_checkedFilterLabelIds.Count == 0)
        {
            return null;
        }

        HashSet<Guid> matchingRooms = [];
        for (int i = 0; i < this.Items.Count; i++)
        {
            ConversationLabelOptionViewModel option = this.Items[i];
            if (!option.IsFilterChecked)
            {
                continue;
            }

            for (int r = 0; r < option.RoomIds.Count; r++)
            {
                _ = matchingRooms.Add(option.RoomIds[r]);
            }
        }

        return matchingRooms;
    }

    /// <summary>Builds a room-id to primary-label-colour map for one list refresh; the first label in <c>Items</c> order that lists a room wins.</summary>
    public Dictionary<Guid, int> BuildPrimaryLabelColorIndex()
    {
        Dictionary<Guid, int> index = [];
        for (int i = 0; i < this.Items.Count; i++)
        {
            ConversationLabelOptionViewModel option = this.Items[i];
            for (int r = 0; r < option.RoomIds.Count; r++)
            {
                _ = index.TryAdd(option.RoomIds[r], option.ColorIndex);
            }
        }

        return index;
    }

    /// <summary>Refreshes localized computed properties when the app locale changes.</summary>
    public void NotifyLocaleChanged()
    {
        this.OnPropertyChanged(nameof(this.DialogTitle));
        this.OnPropertyChanged(nameof(this.DialogSubtitle));
        this.OnPropertyChanged(nameof(this.ManageButtonLabel));
        this.OnPropertyChanged(nameof(this.EditorTitle));
        this.OnPropertyChanged(nameof(this.SubmitButtonText));
    }

    /// <summary>Opens the Manage Labels dialog at the label list view.</summary>
    [RelayCommand]
    private void OpenManageDialog()
    {
        this.IsEditing = false;
        this.IsExistingLabel = false;
        this.ValidationError = string.Empty;
        this.ActionError = string.Empty;
        this.FormNotice.Clear();
        this.ListNotice.Clear();
        this.IsDialogOpen = true;
    }

    /// <summary>Closes the Manage / Add / Edit Labels dialog.</summary>
    [RelayCommand]
    private void CloseDialog()
    {
        this.FormNotice.Clear();
        this.ListNotice.Clear();
        this.IsDialogOpen = false;
        this.IsEditing = false;
        this.ValidationError = string.Empty;
    }

    /// <summary>Switches to the Add New Label form.</summary>
    [RelayCommand]
    private void StartCreateLabel()
    {
        _editingLabelId = Guid.Empty;
        this.IsExistingLabel = false;
        this.DraftName = string.Empty;
        this.SelectColor(0);
        this.IsRoomPickerExpanded = false;
        this.ValidationError = string.Empty;
        this.RebuildRoomOptions([]);
        this.FormNotice.Clear();
        this.IsEditing = true;
        this.IsDialogOpen = true;
    }

    /// <summary>Returns from Add/Edit form back to the Manage Labels list.</summary>
    [RelayCommand]
    private void BackToList()
    {
        this.FormNotice.Clear();
        this.IsEditing = false;
        this.ValidationError = string.Empty;
    }

    /// <summary>Toggles the inline room selection checklist inside Add/Edit Label.</summary>
    [RelayCommand]
    private void ToggleRoomPicker() => this.IsRoomPickerExpanded = !this.IsRoomPickerExpanded;

    /// <summary>Clears all checked sidebar label filters.</summary>
    [RelayCommand]
    private void ClearFilters()
    {
        if (_checkedFilterLabelIds.Count == 0)
        {
            return;
        }

        _suppressFilterCallback = true;
        _checkedFilterLabelIds.Clear();
        for (int i = 0; i < this.Items.Count; i++)
        {
            this.Items[i].IsFilterChecked = false;
        }

        _suppressFilterCallback = false;
        this.HasActiveFilter = false;
        _onLabelsOrFiltersChanged();
    }

    /// <summary>Validates and persists the created or edited label to the server/session.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task SaveLabelAsync(CancellationToken ct)
    {
        if (!this.CanManage)
        {
            return;
        }

        string trimmed = (this.DraftName ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            this.ValidationError = _loc.Get("LabelNameRequiredError");
            return;
        }

        List<Guid> roomIds = [];
        for (int i = 0; i < this.AssignableRooms.Count; i++)
        {
            if (this.AssignableRooms[i].IsAssigned)
            {
                roomIds.Add(this.AssignableRooms[i].RoomId);
            }
        }

        if (!ComposerLimits.SelectionFits(roomIds.Count, ComposerLimits.MaxRoomsPerLabel))
        {
            this.ValidationError = string.Format(System.Globalization.CultureInfo.CurrentCulture, _loc.Get("LabelRoomLimitExceededFormat"), ComposerLimits.MaxRoomsPerLabel);
            return;
        }

        int sortOrder = this.IsExistingLabel
            ? this.FindExistingSortOrder(_editingLabelId)
            : this.Items.Count;

        this.ValidationError = string.Empty;
        int turn = this.FormNotice.Turn;
        Guid labelId = _editingLabelId;
        (bool done, (OpStatus Status, ConversationLabelItem? Label) reply) = await this.FormNotice
            .RunAsync(
                () => _session.UpsertLabelAsync(labelId, trimmed, (byte)Math.Clamp(this.SelectedColorIndex, 0, 7), sortOrder, roomIds, ct),
                static answer => answer.Status == OpStatus.Ok && answer.Label is null ? OpStatus.Fault : answer.Status,
                this.SaveRefusalText)
            .ConfigureAwait(true);

        if (!done)
        {
            if (turn == this.FormNotice.Turn)
            {
                if (reply.Label is { } partly && labelId == Guid.Empty)
                {
                    // A create that was only partly applied: retry updates the same tag.
                    _editingLabelId = partly.LabelId;
                    this.IsExistingLabel = true;
                }

                this.ValidationError = this.FormNotice.Text;
            }

            return;
        }

        await this.ReloadStoredAsync(ct).ConfigureAwait(true);
        if (turn == this.FormNotice.Turn)
        {
            this.IsEditing = false;
        }
    }

    private void StartEditLabel(Guid labelId)
    {
        ConversationLabelOptionViewModel? target = null;
        for (int i = 0; i < this.Items.Count; i++)
        {
            if (this.Items[i].LabelId == labelId)
            {
                target = this.Items[i];
                break;
            }
        }

        if (target is null)
        {
            return;
        }

        _editingLabelId = target.LabelId;
        this.IsExistingLabel = true;
        this.DraftName = target.Name;
        this.SelectColor((byte)Math.Clamp(target.ColorIndex, 0, 7));
        this.IsRoomPickerExpanded = false;
        this.ValidationError = string.Empty;
        this.RebuildRoomOptions(target.RoomIds);
        this.IsEditing = true;
        this.IsDialogOpen = true;
    }

    private async Task DeleteLabelAsync(Guid labelId)
    {
        if (!this.CanManage)
        {
            return;
        }

        // Optimistic removal; the exact previous items are restored when the server refuses.
        List<ConversationLabelOptionViewModel> previous = [.. this.Items];
        this.ActionError = string.Empty;
        _suppressFilterCallback = true;
        this.Items.ReplaceAll([.. previous.Where(o => o.LabelId != labelId)]);
        _suppressFilterCallback = false;

        int turn = this.ListNotice.Turn;
        if (!await this.ListNotice.RunAsync(() => _session.DeleteLabelAsync(labelId), _saveFailureText).ConfigureAwait(true))
        {
            _suppressFilterCallback = true;
            this.Items.ReplaceAll(previous);
            _suppressFilterCallback = false;
            if (turn == this.ListNotice.Turn)
            {
                this.ActionError = this.ListNotice.Text;
            }

            return;
        }

        _ = _checkedFilterLabelIds.Remove(labelId);
        await this.ReloadStoredAsync(CancellationToken.None).ConfigureAwait(true);
    }

    private string SaveRefusalText(OpStatus status)
    {
        if (_saveFailureText is not null)
        {
            return _saveFailureText(status);
        }

        return status is OpStatus.Forbidden or OpStatus.Unauthorized
            ? _loc.OmnichannelErrorNoPermission
            : _loc.Get("LabelDuplicateOrFailedError");
    }

    // The change is stored: a list that cannot be read again is not a refused change.
    private async Task ReloadStoredAsync(CancellationToken ct)
        => _ = await SessionCallGuard
            .RunAsync(
                async () =>
                {
                    this.ApplyLabels(await _session.LoadLabelsAsync(ct).ConfigureAwait(true));
                    return true;
                },
                false)
            .ConfigureAwait(true);

    private void SelectColor(byte colorIndex)
    {
        byte clamped = Math.Min(colorIndex, (byte)7);
        this.SelectedColorIndex = clamped;
        for (int i = 0; i < this.ColorSwatches.Count; i++)
        {
            this.ColorSwatches[i].IsSelected = this.ColorSwatches[i].ColorIndex == clamped;
        }
    }

    private void RebuildRoomOptions(IReadOnlyList<Guid> assignedRoomIds)
    {
        HashSet<Guid> assignedSet = [.. assignedRoomIds];
        IReadOnlyList<ConversationRoomItem> rooms = _getRooms();
        List<LabelRoomOptionViewModel> options = new(rooms.Count);
        for (int i = 0; i < rooms.Count; i++)
        {
            ConversationRoomItem room = rooms[i];
            options.Add(new LabelRoomOptionViewModel(
                room.RoomId,
                room.Title,
                assignedSet.Contains(room.RoomId),
                this.RefreshAssignedRooms));
        }

        this.AssignableRooms.ReplaceAll(options);
        this.RefreshAssignedRooms();
    }

    private void RefreshAssignedRooms()
    {
        List<LabelRoomOptionViewModel> assigned = [];
        for (int i = 0; i < this.AssignableRooms.Count; i++)
        {
            if (this.AssignableRooms[i].IsAssigned)
            {
                assigned.Add(this.AssignableRooms[i]);
            }
        }

        this.AssignedRooms.ReplaceAll(assigned);
    }

    private void OnItemFilterChanged()
    {
        if (_suppressFilterCallback)
        {
            return;
        }

        if (this.Items.Count(static i => i.IsFilterChecked) > this.MaxCheckedFilters)
        {
            _suppressFilterCallback = true;
            foreach (ConversationLabelOptionViewModel item in this.Items)
            {
                item.IsFilterChecked = _checkedFilterLabelIds.Contains(item.LabelId);
            }

            _suppressFilterCallback = false;
            this.FilterRefused?.Invoke();
            return;
        }

        _checkedFilterLabelIds.Clear();
        for (int i = 0; i < this.Items.Count; i++)
        {
            if (this.Items[i].IsFilterChecked)
            {
                _ = _checkedFilterLabelIds.Add(this.Items[i].LabelId);
            }
        }

        this.HasActiveFilter = _checkedFilterLabelIds.Count > 0;
        _onLabelsOrFiltersChanged();
    }

    private int FindExistingSortOrder(Guid labelId)
    {
        for (int i = 0; i < this.Items.Count; i++)
        {
            if (this.Items[i].LabelId == labelId)
            {
                return this.Items[i].SortOrder;
            }
        }

        return 0;
    }
}

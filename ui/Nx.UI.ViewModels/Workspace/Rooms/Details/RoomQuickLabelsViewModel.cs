// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace.Composer;
using Nx.UI.ViewModels.Workspace.Conversations.Labels;
using Nx.UI.ViewModels.Workspace.Notices;

namespace Nx.UI.ViewModels.Workspace.Rooms.Details;

/// <summary>
/// The quick-assign label toggles of the active room: personal labels for an internal room, organization tags for a
/// customer conversation.
/// </summary>
public sealed partial class RoomQuickLabelsViewModel : ObservableObject
{
    private readonly IWorkspaceSession _session;
    private readonly Func<ConversationRoomItem?> _activeRoom;
    private readonly ConversationLabelManagerViewModel _labels;
    private readonly ConversationLabelManagerViewModel _omnichannelLabels;
    private readonly Func<bool> _canHandleOmnichannel;
    private readonly Action<Guid> _clearOmnichannelError;
    private readonly Action<Guid> _refuseOmnichannel;
    private readonly Action<Guid, OpStatus> _failOmnichannelSave;

    /// <summary>Initializes a new <see cref="RoomQuickLabelsViewModel"/>.</summary>
    /// <param name="session">Stores the labels of a room.</param>
    /// <param name="localization">Texts of a refused or unanswered save.</param>
    /// <param name="activeRoom">Returns the open room, if any.</param>
    /// <param name="labels">The personal labels.</param>
    /// <param name="omnichannelLabels">The organization tags of customer conversations.</param>
    /// <param name="canHandleOmnichannel">True when the member may handle customer conversations.</param>
    /// <param name="clearOmnichannelError">Clears the omnichannel error notice.</param>
    /// <param name="refuseOmnichannel">Shows that the member may not change the tags.</param>
    /// <param name="failOmnichannelSave">Shows that saving the tags failed.</param>
    public RoomQuickLabelsViewModel(
        IWorkspaceSession session,
        LocalizationService localization,
        Func<ConversationRoomItem?> activeRoom,
        ConversationLabelManagerViewModel labels,
        ConversationLabelManagerViewModel omnichannelLabels,
        Func<bool> canHandleOmnichannel,
        Action<Guid> clearOmnichannelError,
        Action<Guid> refuseOmnichannel,
        Action<Guid, OpStatus> failOmnichannelSave)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(activeRoom);
        ArgumentNullException.ThrowIfNull(labels);
        ArgumentNullException.ThrowIfNull(omnichannelLabels);
        ArgumentNullException.ThrowIfNull(canHandleOmnichannel);
        ArgumentNullException.ThrowIfNull(clearOmnichannelError);
        ArgumentNullException.ThrowIfNull(refuseOmnichannel);
        ArgumentNullException.ThrowIfNull(failOmnichannelSave);

        _session = session;
        _activeRoom = activeRoom;
        _labels = labels;
        _omnichannelLabels = omnichannelLabels;
        _canHandleOmnichannel = canHandleOmnichannel;
        _clearOmnichannelError = clearOmnichannelError;
        _refuseOmnichannel = refuseOmnichannel;
        _failOmnichannelSave = failOmnichannelSave;
        this.Manager = labels;
        this.Notice = new ActionNotice(localization);
    }

    /// <summary>Why the personal labels of the room were not saved.</summary>
    public ActionNotice Notice { get; }

    /// <summary>The manager of the labels the room takes: what "manage labels" opens, in whatever section.</summary>
    [ObservableProperty]
    public partial ConversationLabelManagerViewModel Manager { get; private set; }

    /// <summary>One toggle for each label that fits the room.</summary>
    public ObservableRangeList<QuickLabelAssignmentItemViewModel> Items { get; } = [];

    /// <summary>Builds the toggles of <paramref name="room"/>.</summary>
    public void Rebuild(ConversationRoomItem room)
    {
        ArgumentNullException.ThrowIfNull(room);
        ConversationLabelManagerViewModel manager = room.Section == WorkspaceSection.Omnichannel
            ? _omnichannelLabels
            : _labels;
        this.Manager = manager;

        List<QuickLabelAssignmentItemViewModel> allOptions = new(manager.Items.Count);
        for (int i = 0; i < manager.Items.Count; i++)
        {
            ConversationLabelOptionViewModel label = manager.Items[i];
            bool assigned = ContainsGuid(label.RoomIds, room.RoomId);
            allOptions.Add(new QuickLabelAssignmentItemViewModel(
                label.LabelId,
                label.Name,
                label.ColorIndex,
                assigned,
                this.ToggleAsync));
        }

        this.Items.ReplaceAll(allOptions);
    }

    private static bool ContainsGuid(IReadOnlyList<Guid> list, Guid target)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i] == target)
            {
                return true;
            }
        }

        return false;
    }

    private async Task ToggleAsync(Guid labelId)
    {
        ConversationRoomItem? room = _activeRoom();
        if (room is null)
        {
            return;
        }

        bool isOmnichannel = room.Section == WorkspaceSection.Omnichannel;
        if (isOmnichannel && !_canHandleOmnichannel())
        {
            _refuseOmnichannel(room.RoomId);
            this.Rebuild(room);
            return;
        }

        List<Guid> assignedIds = [];
        List<(QuickLabelAssignmentItemViewModel Item, bool WasAssigned)> previous = new(this.Items.Count);
        for (int i = 0; i < this.Items.Count; i++)
        {
            QuickLabelAssignmentItemViewModel item = this.Items[i];
            previous.Add((item, item.IsAssigned));
            if (item.LabelId == labelId)
            {
                item.IsAssigned = !item.IsAssigned;
            }

            if (item.IsAssigned)
            {
                assignedIds.Add(item.LabelId);
            }
        }

        if (isOmnichannel)
        {
            _clearOmnichannelError(room.RoomId);
            // A refusal is shown by the inbox strip; a call without an answer by the notice of this place.
            OpStatus? status = null;
            _ = await this.Notice
                .RunAsync(async () =>
                {
                    status = await _session.SetOmnichannelRoomTagsAsync(room.RoomId, assignedIds).ConfigureAwait(true);
                    return OpStatus.Ok;
                })
                .ConfigureAwait(true);
            if (status == OpStatus.Ok)
            {
                IReadOnlyList<ConversationLabelItem> refreshed = await _session.LoadOmnichannelTagsAsync().ConfigureAwait(true);
                _omnichannelLabels.ApplyLabels(refreshed);
            }
            else
            {
                RestoreAssignments(previous);
                if (status is { } refused)
                {
                    _failOmnichannelSave(room.RoomId, refused);
                }
            }
        }
        else
        {
            bool saved = await this.Notice
                .RunAsync(() => ComposerLimits.SelectionFits(assignedIds.Count, ComposerLimits.MaxLabelsPerRoom)
                    ? _session.Labels.SetRoomLabelsAsync(room.RoomId, assignedIds)
                    : Task.FromResult(OpStatus.Invalid))
                .ConfigureAwait(true);
            if (saved)
            {
                IReadOnlyList<ConversationLabelItem> refreshed = await _session.Labels.LoadLabelsAsync().ConfigureAwait(true);
                _labels.ApplyLabels(refreshed);
            }
            else
            {
                RestoreAssignments(previous);
            }
        }
    }

    private static void RestoreAssignments(List<(QuickLabelAssignmentItemViewModel Item, bool WasAssigned)> previous)
    {
        for (int i = 0; i < previous.Count; i++)
        {
            previous[i].Item.IsAssigned = previous[i].WasAssigned;
        }
    }
}

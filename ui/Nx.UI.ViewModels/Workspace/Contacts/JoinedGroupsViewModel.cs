// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Text.Search;
using Nx.UI.Core.Workspace;
using Nx.UI.ViewModels.Collections;

namespace Nx.UI.ViewModels.Workspace.Contacts;

/// <summary>Joined groups tab projection of the Contacts workspace: label filter, search and sort.</summary>
public sealed partial class JoinedGroupsViewModel : ObservableObject
{
    private readonly LocalizationService _loc;
    private readonly ContactLabelLookup _labels;
    private readonly ContactAvatarSource _avatars;
    private readonly Func<IReadOnlyList<ConversationRoomItem>> _roomsProvider;
    private readonly Func<Guid, Task> _onOpenGroupRoom;
    private readonly Func<Guid, Task> _onLeaveGroupRoom;

    internal JoinedGroupsViewModel(
        LocalizationService localization,
        ContactLabelLookup labels,
        ContactAvatarSource avatars,
        Func<IReadOnlyList<ConversationRoomItem>> roomsProvider,
        Func<Guid, Task> onOpenGroupRoom,
        Func<Guid, Task> onLeaveGroupRoom)
    {
        _loc = localization;
        _labels = labels;
        _avatars = avatars;
        _roomsProvider = roomsProvider;
        _onOpenGroupRoom = onOpenGroupRoom;
        _onLeaveGroupRoom = onLeaveGroupRoom;
    }

    /// <summary>Joined groups and channels.</summary>
    public ObservableRangeList<JoinedGroupContactItemViewModel> JoinedGroups { get; } = [];

    /// <summary>Search query in Joined groups.</summary>
    [ObservableProperty]
    public partial string GroupsSearchQuery { get; set; } = string.Empty;

    /// <summary>When true, sorts joined groups by Name (A-Z) instead of Last updated.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GroupsSortLabel))]
    public partial bool IsGroupsSortByName { get; set; }

    /// <summary>Selected label filter for Joined groups, or <see langword="null"/> for All.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GroupsFilterLabel))]
    public partial Guid? SelectedGroupsLabelFilterId { get; set; }

    /// <summary>Total joined groups count.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GroupsHeaderText))]
    public partial int TotalGroupsCount { get; set; }

    /// <summary>True when there are no matching joined groups.</summary>
    public bool HasNoFilteredGroups => this.JoinedGroups.Count == 0;

    /// <summary>True when the member is in no group.</summary>
    public bool HasNoGroups => this.TotalGroupsCount == 0;

    /// <summary>True when there are groups and the search or the label filter matches none.</summary>
    public bool IsNothingFound => this.TotalGroupsCount > 0 && this.HasNoFilteredGroups;

    /// <summary>Localized groups section header with count.</summary>
    public string GroupsHeaderText => _loc.Format("ContactsGroupsCountFormat", this.TotalGroupsCount);

    /// <summary>Localized active groups sort button label.</summary>
    public string GroupsSortLabel => this.IsGroupsSortByName ? _loc.ContactsSortNameAsc : _loc.ContactsSortActivityDesc;

    /// <summary>Localized active groups filter button label.</summary>
    public string GroupsFilterLabel => _labels.ResolveFilterLabel(this.SelectedGroupsLabelFilterId);

    /// <summary>Rebuilds the projection and re-raises its localized labels.</summary>
    internal void Rebuild()
    {
        this.RebuildJoinedGroups();

        this.OnPropertyChanged(nameof(this.GroupsHeaderText));
        this.OnPropertyChanged(nameof(this.GroupsSortLabel));
        this.OnPropertyChanged(nameof(this.GroupsFilterLabel));
    }

    partial void OnGroupsSearchQueryChanged(string value)
    {
        _ = value;
        this.RebuildJoinedGroups();
    }

    [RelayCommand]
    private void ToggleGroupsSort()
    {
        this.IsGroupsSortByName = !this.IsGroupsSortByName;
        this.RebuildJoinedGroups();
    }

    [RelayCommand]
    private void SelectGroupsLabelFilter(Guid? labelId)
    {
        this.SelectedGroupsLabelFilterId = labelId;
        this.RebuildJoinedGroups();
    }

    private void RebuildJoinedGroups()
    {
        IReadOnlyList<ConversationRoomItem> rooms = _roomsProvider();
        IReadOnlyList<ConversationLabelItem> labels = _labels.Labels;

        HashSet<Guid>? labelRoomFilter = null;
        if (this.SelectedGroupsLabelFilterId is { } filterLabelId)
        {
            for (int i = 0; i < labels.Count; i++)
            {
                if (labels[i].LabelId == filterLabelId)
                {
                    labelRoomFilter = [.. labels[i].RoomIds];
                    break;
                }
            }
        }

        FoldedQuery groupsQuery = FoldedQuery.Create(this.GroupsSearchQuery);
        bool sortByName = this.IsGroupsSortByName;
        List<(ConversationRoomItem Room, string NameKey)> groups = [];
        int totalGroups = 0;
        for (int i = 0; i < rooms.Count; i++)
        {
            ConversationRoomItem r = rooms[i];
            if (r.Section != WorkspaceSection.InternalChat
                || r.Kind is not (ConversationKind.PublicChannel or ConversationKind.PrivateChannel))
            {
                continue;
            }

            totalGroups++;
            if (labelRoomFilter is not null && !labelRoomFilter.Contains(r.RoomId))
            {
                continue;
            }

            if (!groupsQuery.Matches(r.Title))
            {
                continue;
            }

            groups.Add((r, sortByName ? VietnameseTextFolder.Fold(r.Title) : string.Empty));
        }

        this.TotalGroupsCount = totalGroups;

        groups.Sort((a, b) => sortByName
            ? string.Compare(a.NameKey, b.NameKey, StringComparison.OrdinalIgnoreCase)
            : b.Room.LastActivityAtUtc.CompareTo(a.Room.LastActivityAtUtc));

        List<JoinedGroupContactItemViewModel> items = new(groups.Count);
        for (int i = 0; i < groups.Count; i++)
        {
            ConversationRoomItem g = groups[i].Room;
            bool hasLabel = ContactLabelLookup.TryFindPrimaryLabel(g.RoomId, labels, out int labelColor, out string labelName);
            JoinedGroupContactItemViewModel groupItem = new(
                g.RoomId,
                g.Title,
                _loc.FormatMemberCount(g.MemberCount),
                g.AvatarColorIndex,
                g.AvatarBytes ?? _avatars.TryGetCached(g.AvatarObjectId),
                hasLabel,
                labelColor,
                labelName,
                g.ManagedUnitKind == OrganizationUnitKind.None,
                _loc,
                _onOpenGroupRoom,
                _onLeaveGroupRoom);
            if (groupItem.AvatarBytes is null)
            {
                _avatars.RequestInto(g.AvatarObjectId, b => groupItem.AvatarBytes = b);
            }

            items.Add(groupItem);
        }

        this.JoinedGroups.ReplaceAll(items);
        this.OnPropertyChanged(nameof(this.HasNoFilteredGroups));
        this.OnPropertyChanged(nameof(this.HasNoGroups));
        this.OnPropertyChanged(nameof(this.IsNothingFound));
    }
}

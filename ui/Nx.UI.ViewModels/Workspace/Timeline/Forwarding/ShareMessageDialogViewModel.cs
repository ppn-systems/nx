// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Omnichannel;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Text.MessageText;
using Nx.UI.Core.Text.Search;
using Nx.UI.ViewModels.Collections;

namespace Nx.UI.ViewModels.Workspace.Timeline.Forwarding;

/// <summary>
/// ViewModel for the Zalo-style multi-destination Forward / Share message dialog.
/// </summary>
public sealed partial class ShareMessageDialogViewModel : ObservableObject
{
    private readonly LocalizationService _loc;
    private readonly Func<ChatMessageItem, IReadOnlyList<Guid>, string, Task> _onConfirmShare;
    private readonly List<ShareTargetItemViewModel> _allTargets = [];
    private ChatMessageItem? _sourceMessage;
    private ChannelKind? _sourceChannel;
    private bool _keepOpen;

    /// <summary>Initializes a new <see cref="ShareMessageDialogViewModel"/>.</summary>
    public ShareMessageDialogViewModel(
        LocalizationService localization,
        Func<ChatMessageItem, IReadOnlyList<Guid>, string, Task> onConfirmShare)
    {
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(onConfirmShare);
        _loc = localization;
        _onConfirmShare = onConfirmShare;
    }

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L => _loc;

    /// <summary>Filtered destination conversations matching the search query, tab, and label filters.</summary>
    public ObservableRangeList<ShareTargetItemViewModel> FilteredTargets { get; } = [];

    /// <summary>Available conversation label filter options.</summary>
    public ObservableRangeList<ShareLabelFilterOptionViewModel> LabelFilters { get; } = [];

    /// <summary>True when the dialog overlay is open.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>Search keyword filtering destination conversations.</summary>
    [ObservableProperty]
    public partial string SearchQuery { get; set; } = string.Empty;

    /// <summary>Active target category filter tab.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRecentTab))]
    [NotifyPropertyChangedFor(nameof(IsGroupsTab))]
    [NotifyPropertyChangedFor(nameof(IsContactsTab))]
    public partial ShareTargetFilterTab ActiveTab { get; set; } = ShareTargetFilterTab.Recent;

    /// <summary>True when the Recent tab is active.</summary>
    public bool IsRecentTab => this.ActiveTab == ShareTargetFilterTab.Recent;

    /// <summary>True when the Groups tab is active.</summary>
    public bool IsGroupsTab => this.ActiveTab == ShareTargetFilterTab.Groups;

    /// <summary>True when the Contacts tab is active.</summary>
    public bool IsContactsTab => this.ActiveTab == ShareTargetFilterTab.Contacts;

    /// <summary>Preview snippet of the message being forwarded.</summary>
    [ObservableProperty]
    public partial string SourcePreviewText { get; set; } = string.Empty;

    /// <summary>Optional accompanying message typed by the user.</summary>
    [ObservableProperty]
    public partial string DescriptionText { get; set; } = string.Empty;

    /// <summary>True when a forward operation is currently in flight.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanConfirmShare))]
    public partial bool IsSharing { get; set; }

    /// <summary>True when no destination conversations match the current filter.</summary>
    [ObservableProperty]
    public partial bool HasNoTargets { get; set; }

    /// <summary>True when at least one conversation label filter is available.</summary>
    [ObservableProperty]
    public partial bool HasLabelFilters { get; set; }

    /// <summary>True when at least one destination is selected and no share is in flight.</summary>
    public bool CanConfirmShare => !this.IsSharing && this.CountSelected() > 0;

    /// <summary>Opens the share dialog for <paramref name="sourceMessage"/>.</summary>
    public void Open(
        ChatMessageItem sourceMessage,
        IReadOnlyList<ConversationRoomItem> rooms,
        List<ConversationLabelItem> labels)
    {
        ArgumentNullException.ThrowIfNull(sourceMessage);
        ArgumentNullException.ThrowIfNull(rooms);
        ArgumentNullException.ThrowIfNull(labels);

        _sourceMessage = sourceMessage;
        this.SearchQuery = string.Empty;
        this.DescriptionText = string.Empty;
        this.ActiveTab = ShareTargetFilterTab.Recent;
        this.IsSharing = false;
        ChannelKind? sourceChannel = null;
        for (int r = 0; r < rooms.Count; r++)
        {
            if (rooms[r].RoomId == sourceMessage.RoomId)
            {
                sourceChannel = rooms[r].ExternalChannel;
                break;
            }
        }

        _sourceChannel = sourceChannel;
        this.ShowPreview(sourceMessage);

        _allTargets.Clear();
        for (int i = 0; i < rooms.Count; i++)
        {
            ConversationRoomItem r = rooms[i];
            if (r.IsOverseeReadOnly || !GroupConversationPolicy.AllowsSend(r) || !RoomPostingRule.MayPost(r))
            {
                continue;
            }

            _allTargets.Add(new ShareTargetItemViewModel(
                r.RoomId,
                r.Kind,
                r.Title,
                VietnameseTextFolder.ExtractInitials(r.Title),
                r.AvatarColorIndex,
                this.OnTargetSelectionChanged));
        }

        List<ShareLabelFilterOptionViewModel> labelOptions = new(labels.Count);
        for (int i = 0; i < labels.Count; i++)
        {
            ConversationLabelItem label = labels[i];
            labelOptions.Add(new ShareLabelFilterOptionViewModel(
                label.Name,
                label.ColorIndex,
                label.RoomIds,
                this.ApplyFilters));
        }

        this.LabelFilters.ReplaceAll(labelOptions);
        this.HasLabelFilters = labelOptions.Count > 0;
        this.ApplyFilters();
        this.OnPropertyChanged(nameof(this.CanConfirmShare));
        this.IsOpen = true;
    }

    // The message the dialog was opened for, as it was then; null when the dialog is closed.
    internal ChatMessageItem? Source => _sourceMessage;

    internal void ShowPreview(ChatMessageItem message)
    {
        string shown = MessageBodyDisplay.Resolve(message.Body, _sourceChannel, _loc);
        this.SourcePreviewText = !string.IsNullOrWhiteSpace(shown)
            ? shown
            : (message.Attachment?.FileName ?? string.Empty);
    }

    // Closes the dialog and keeps nothing of the message on it.
    internal void Dismiss()
    {
        this.Close();
        this.SourcePreviewText = string.Empty;
    }

    // Nothing was sent: the dialog stays with what the member chose and typed.
    internal void KeepOpen() => _keepOpen = true;

    partial void OnSearchQueryChanged(string value)
    {
        _ = value;
        this.ApplyFilters();
    }

    partial void OnActiveTabChanged(ShareTargetFilterTab value)
    {
        _ = value;
        this.ApplyFilters();
    }

    [RelayCommand]
    private void Close()
    {
        this.IsOpen = false;
        _sourceMessage = null;
    }

    [RelayCommand]
    private void SelectRecentTab() => this.ActiveTab = ShareTargetFilterTab.Recent;

    [RelayCommand]
    private void SelectGroupsTab() => this.ActiveTab = ShareTargetFilterTab.Groups;

    [RelayCommand]
    private void SelectContactsTab() => this.ActiveTab = ShareTargetFilterTab.Contacts;

    [RelayCommand]
    private void ClearLabelFilters()
    {
        for (int i = 0; i < this.LabelFilters.Count; i++)
        {
            this.LabelFilters[i].IsSelected = false;
        }

        this.ApplyFilters();
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task ConfirmShareAsync()
    {
        if (_sourceMessage is not { } source || this.IsSharing)
        {
            return;
        }

        List<Guid> targetRoomIds = [];
        for (int i = 0; i < _allTargets.Count; i++)
        {
            if (_allTargets[i].IsSelected)
            {
                targetRoomIds.Add(_allTargets[i].RoomId);
            }
        }

        if (targetRoomIds.Count == 0)
        {
            return;
        }

        this.IsSharing = true;
        _keepOpen = false;
        try
        {
            await _onConfirmShare(source, targetRoomIds, (this.DescriptionText ?? string.Empty).Trim()).ConfigureAwait(true);

            // The member can have closed the dialog and opened it for another message meanwhile.
            if (!_keepOpen && ReferenceEquals(_sourceMessage, source))
            {
                this.Close();
            }
        }
        finally
        {
            this.IsSharing = false;
        }
    }

    private void OnTargetSelectionChanged() => this.OnPropertyChanged(nameof(this.CanConfirmShare));

    private int CountSelected()
    {
        int count = 0;
        for (int i = 0; i < _allTargets.Count; i++)
        {
            if (_allTargets[i].IsSelected)
            {
                count++;
            }
        }

        return count;
    }

    private void ApplyFilters()
    {
        HashSet<Guid>? allowedByLabels = null;
        for (int i = 0; i < this.LabelFilters.Count; i++)
        {
            ShareLabelFilterOptionViewModel lf = this.LabelFilters[i];
            if (!lf.IsSelected)
            {
                continue;
            }

            allowedByLabels ??= [];
            for (int j = 0; j < lf.RoomIds.Count; j++)
            {
                _ = allowedByLabels.Add(lf.RoomIds[j]);
            }
        }

        string query = (this.SearchQuery ?? string.Empty).Trim();
        FoldedQuery foldedQuery = FoldedQuery.Create(query);
        List<ShareTargetItemViewModel> matches = [];
        for (int i = 0; i < _allTargets.Count; i++)
        {
            ShareTargetItemViewModel target = _allTargets[i];
            if (this.ActiveTab == ShareTargetFilterTab.Groups && target.Kind == ConversationKind.Direct)
            {
                continue;
            }

            if (this.ActiveTab == ShareTargetFilterTab.Contacts && target.Kind != ConversationKind.Direct)
            {
                continue;
            }

            if (allowedByLabels is not null && !allowedByLabels.Contains(target.RoomId))
            {
                continue;
            }

            if (!string.IsNullOrEmpty(query) && !foldedQuery.Matches(target.Title))
            {
                continue;
            }

            matches.Add(target);
        }

        this.FilteredTargets.ReplaceAll(matches);
        this.HasNoTargets = matches.Count == 0;
    }
}

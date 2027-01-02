// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Text.Search;
using Nx.UI.Core.Workspace;
using Nx.UI.ViewModels.Abstractions;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace.Composer;
using Nx.UI.ViewModels.Workspace.Notices;

namespace Nx.UI.ViewModels.Workspace.Omnichannel.Contacts;

/// <summary>
/// "Merge customers" flow of the omnichannel details pane: the open customer is the survivor, the agent picks up to ten
/// other customers from the loaded conversations, or takes the picks it was opened with, confirms, and the server folds them in.
/// </summary>
public sealed partial class OmnichannelMergeViewModel : ObservableObject
{
    /// <summary>Most customers one merge may fold in.</summary>
    public const int MaxSources = ComposerLimits.MaxMergeSources;

    private readonly ICustomerContactWorkspaceSession _session;
    private readonly LocalizationService _loc;

    private readonly IActiveRoomContext _room;
    private readonly Func<bool> _canHandle;
    private readonly Func<IReadOnlyList<ConversationRoomItem>> _rooms;
    private List<OmnichannelMergeCandidateViewModel> _all = [];
    private Guid _openedFor;

    // Customers it was opened with: listed first and picked, also when their conversations are not loaded.
    private IReadOnlyList<PhoneDuplicateItem> _suggested = [];

    /// <summary>Creates the flow over the active room and the loaded omnichannel conversations.</summary>
    public OmnichannelMergeViewModel(
        ICustomerContactWorkspaceSession session,
        LocalizationService localization,
        IActiveRoomContext room,
        Func<bool> canHandle,
        Func<IReadOnlyList<ConversationRoomItem>> rooms)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(canHandle);
        ArgumentNullException.ThrowIfNull(rooms);
        _session = session;
        _loc = localization;
        _room = room;
        _canHandle = canHandle;
        _rooms = rooms;
        this.Attempt = new ActionNotice(localization);
    }

    // Raised after a merge the server took.
    internal event Action? Merged;

    // A group's contact is never merged, so neither is a contact that has a group conversation among the loaded ones.
    internal bool OffersOpenCustomer
        => _room.ActiveRoom is not { ChannelContactId: var contact } || !_rooms().Any(r => r.IsGroup && r.ChannelContactId == contact);

    // Its turn is the dialog on screen; a failure that arrives after it was left is raised to the workspace.
    internal ActionNotice Attempt { get; }

    /// <summary>Customers matching <see cref="MergeSearchText"/>, from the picks it was opened with and the loaded conversations.</summary>
    public ObservableRangeList<OmnichannelMergeCandidateViewModel> MergeCandidates { get; } = [];

    /// <summary>Accent-insensitive search over the candidate names.</summary>
    [ObservableProperty]
    public partial string MergeSearchText { get; set; } = string.Empty;

    /// <summary>True while the picker (or the confirm step) is shown.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>True on the confirm step, after the agent picked customers.</summary>
    [ObservableProperty]
    public partial bool IsConfirming { get; set; }

    /// <summary>True while the merge request is in flight.</summary>
    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    /// <summary>Localized error of the last failed merge; empty when there is none.</summary>
    [ObservableProperty]
    public partial string ErrorText { get; set; } = string.Empty;

    /// <summary>Number of picked customers.</summary>
    public int SelectedCount => _all.Count(static c => c.IsSelected);

    /// <summary>True when 1..10 customers are picked, no request is running and the member may handle conversations.</summary>
    public bool CanConfirmMerge => _canHandle() && !this.IsBusy && this.SelectedCount is >= 1 and <= MaxSources;

    /// <summary>True when a picked customer shares a channel account with the open customer (text-only, non-blocking warning).</summary>
    public bool HasSameAccountWarning => _all.Any(static c => c.IsSelected && c.IsSameAccount);

    /// <summary>True when <see cref="ErrorText"/> is non-empty.</summary>
    public bool HasError => this.ErrorText.Length > 0;

    /// <summary>Re-reads the localized candidate texts after a language change.</summary>
    public void RefreshLocalizedText()
    {
        if (this.IsOpen)
        {
            this.Rebuild();
        }
    }

    // The panel is about the customer of one conversation: another one on screen closes it and drops the picks.
    internal void ShowConversation(Guid roomId)
    {
        if (this.IsOpen && roomId != _openedFor)
        {
            this.Close();
        }
    }

    partial void OnMergeSearchTextChanged(string value)
    {
        _ = value;
        this.ApplyFilter();
    }

    partial void OnIsBusyChanged(bool value)
    {
        _ = value;
        this.ConfirmMergeCustomersCommand.NotifyCanExecuteChanged();
    }

    partial void OnErrorTextChanged(string value)
    {
        _ = value;
        this.OnPropertyChanged(nameof(this.HasError));
    }

    [RelayCommand]
    private void OpenMergeCustomer() => this.Open([]);

    internal void Open(IReadOnlyList<PhoneDuplicateItem> suggested)
    {
        if (this.IsBusy || !_canHandle() || !this.OffersOpenCustomer || _room.ActiveRoom is not { ChannelContactId: var contact } || contact == Guid.Empty)
        {
            return;
        }

        this.Attempt.Clear();
        this.ErrorText = string.Empty;
        this.IsConfirming = false;
        this.MergeSearchText = string.Empty;
        _openedFor = _room.ActiveRoomId;
        _suggested = suggested;
        _all = [];
        this.Rebuild();
        this.IsOpen = true;
    }

    [RelayCommand]
    private void ToggleMergeCandidate(OmnichannelMergeCandidateViewModel? candidate)
    {
        if (candidate is null || this.IsBusy || this.IsConfirming)
        {
            return;
        }

        if (!candidate.IsSelected && this.SelectedCount >= MaxSources)
        {
            return;
        }

        candidate.IsSelected = !candidate.IsSelected;
        this.NotifySelectionChanged();
    }

    /// <summary>First call moves to the confirm step; the next call sends the merge.</summary>
    [RelayCommand(AllowConcurrentExecutions = false, CanExecute = nameof(CanConfirmMerge))]
    private async Task ConfirmMergeCustomersAsync()
    {
        if (!this.CanConfirmMerge || _room.ActiveRoomId == Guid.Empty)
        {
            return;
        }

        if (_room.ActiveRoomId != _openedFor)
        {
            this.Close();
            return;
        }

        if (!this.IsConfirming)
        {
            this.IsConfirming = true;
            return;
        }

        Guid roomId = _openedFor;
        Guid[] sources = [.. _all.Where(static c => c.IsSelected).Select(static c => c.ContactId)];
        this.ErrorText = string.Empty;
        this.IsBusy = true;
        int turn = this.Attempt.Turn;
        bool done;
        try
        {
            done = await this.Attempt
                .RunAsync(() => _session.MergeOmnichannelCustomersAsync(roomId, sources), this.ErrorFor)
                .ConfigureAwait(true);
        }
        finally
        {
            this.IsBusy = false;
        }

        if (turn != this.Attempt.Turn)
        {
            return;
        }

        if (done)
        {
            this.Merged?.Invoke();
            this.Close();
            return;
        }

        this.IsConfirming = false;
        this.ErrorText = this.Attempt.Text;
    }

    private string ErrorFor(OpStatus status)
    {
        if (status == OpStatus.Forbidden)
        {
            return _loc.OmnichannelMergeErrorForbidden;
        }

        if (status == OpStatus.RateLimited)
        {
            return _loc.RateLimitedNotice;
        }

        if (status == OpStatus.NotFound)
        {
            return _loc.OmnichannelMergeErrorNotFound;
        }

        return status == OpStatus.Invalid ? _loc.OmnichannelMergeErrorInvalid : _loc.OmnichannelErrorGeneric;
    }

    [RelayCommand]
    private void CancelMergeCustomers()
    {
        if (!this.IsBusy)
        {
            this.Close();
        }
    }

    private void Close()
    {
        this.Attempt.Clear();
        this.IsOpen = false;
        this.IsConfirming = false;
        this.ErrorText = string.Empty;
        this.MergeCandidates.ReplaceAll([]);
        _all = [];
        this.NotifySelectionChanged();
    }

    private void Rebuild()
    {
        ConversationRoomItem? current = _room.ActiveRoom;
        Guid currentContact = current?.ChannelContactId ?? Guid.Empty;
        HashSet<Guid> selected = _all.Count == 0
            ? [.. _suggested.Select(static s => s.ContactId)]
            : [.. _all.Where(static c => c.IsSelected).Select(static c => c.ContactId)];
        List<IGrouping<Guid, ConversationRoomItem>> loaded =
        [
            .. _rooms()
                .Where(r => r.Section == WorkspaceSection.Omnichannel && r.ChannelContactId != Guid.Empty && r.ChannelContactId != currentContact)
                .GroupBy(static r => r.ChannelContactId)
                .Where(static g => !g.Any(static r => r.IsGroup)),
        ];
        _all =
        [
            .. _suggested.Select(s =>
            {
                IGrouping<Guid, ConversationRoomItem>? held = loaded.Find(g => g.Key == s.ContactId);
                return new OmnichannelMergeCandidateViewModel(
                    s.ContactId,
                    s.Name,
                    this.ChannelName(s.Channel),
                    current is not null && (s.ChannelAccountId == current.ChannelAccountId || held?.Any(r => r.ChannelAccountId == current.ChannelAccountId) == true),
                    held is null ? string.Empty : this.CountText(held.Count()))
                {
                    IsSelected = selected.Contains(s.ContactId),
                };
            }),
            .. loaded
                .Where(g => !_suggested.Any(s => s.ContactId == g.Key))
                .Select(g => new OmnichannelMergeCandidateViewModel(
                    g.Key,
                    g.First().Title,
                    this.ChannelName(g.First().ExternalChannel),
                    current is not null && g.Any(r => r.ChannelAccountId == current.ChannelAccountId),
                    this.CountText(g.Count()))
                {
                    IsSelected = selected.Contains(g.Key),
                })
                .OrderBy(static c => c.DisplayName, StringComparer.CurrentCultureIgnoreCase),
        ];
        this.ApplyFilter();
        this.NotifySelectionChanged();
    }

    private string CountText(int count)
        => string.Format(System.Globalization.CultureInfo.CurrentCulture, _loc.OmnichannelMergeConversationCount, count);

    private string ChannelName(ChannelKind? channel)
    {
        string key = ChannelPresentationTable.For(channel).NameKey;
        return key.Length == 0 ? string.Empty : _loc.Get(key);
    }

    private void ApplyFilter()
    {
        FoldedQuery foldedQuery = FoldedQuery.Create(this.MergeSearchText);
        this.MergeCandidates.ReplaceAll(_all.Where(c => string.IsNullOrWhiteSpace(this.MergeSearchText) || foldedQuery.Matches(c.DisplayName)));
    }

    private void NotifySelectionChanged()
    {
        this.OnPropertyChanged(nameof(this.SelectedCount));
        this.OnPropertyChanged(nameof(this.CanConfirmMerge));
        this.OnPropertyChanged(nameof(this.HasSameAccountWarning));
        this.ConfirmMergeCustomersCommand.NotifyCanExecuteChanged();
    }
}

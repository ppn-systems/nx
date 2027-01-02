// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Rooms;

namespace Nx.UI.ViewModels.Workspace.Omnichannel.Contacts;

/// <summary>
/// The line saying that other customers have the same phone number. It follows one contact and its number: it asks when
/// the card showing it opens and when either of them changes.
/// </summary>
public sealed partial class PhoneDuplicateViewModel : ObservableObject
{
    private readonly ICustomerContactWorkspaceSession _session;
    private readonly LocalizationService _loc;
    private readonly Func<bool> _canMerge;
    private readonly Func<PhoneDuplicateItem, Task> _openCustomer;
    private readonly OmnichannelMergeViewModel _merge;
    private IReadOnlyList<PhoneDuplicateItem> _duplicates = [];
    private Guid _contact;
    private string _phone = string.Empty;
    private bool _shown;

    // Counts the questions; an answer to any but the latest is dropped.
    private int _turn;

    internal PhoneDuplicateViewModel(
        ICustomerContactWorkspaceSession session,
        LocalizationService localization,
        Func<bool> canMerge,
        Func<PhoneDuplicateItem, Task> openCustomer,
        OmnichannelMergeViewModel merge)
    {
        _session = session;
        _loc = localization;
        _canMerge = canMerge;
        _openCustomer = openCustomer;
        _merge = merge;
        merge.Merged += this.Refresh;
    }

    /// <summary>The localized texts.</summary>
    public LocalizationService L => _loc;

    /// <summary>True on the compact layout, where the buttons take touch height.</summary>
    [ObservableProperty]
    public partial bool IsCompact { get; set; }

    /// <summary>True when there is another customer with the number.</summary>
    public bool HasLine => _duplicates.Count > 0;

    /// <summary>The line; it names the one other customer or counts several, and never holds the number.</summary>
    public string Text => _duplicates.Count switch
    {
        0 => string.Empty,
        1 => _loc.Format(nameof(LocalizationService.PhoneDuplicateOneFormat), _duplicates[0].Name),
        _ => _loc.Format(nameof(LocalizationService.PhoneDuplicateManyFormat), _duplicates.Count),
    };

    /// <summary>True when the line names one customer, whose conversation a tap opens, or without one their record.</summary>
    public bool CanOpen => _duplicates.Count == 1;

    /// <summary>True when the line counts several customers.</summary>
    public bool IsCount => _duplicates.Count > 1;

    /// <summary>True when the member may merge these customers into the followed one.</summary>
    public bool CanMerge => this.HasLine && _canMerge();

    internal void Follow(Guid contactId, string phone)
    {
        if (contactId == _contact && string.Equals(phone, _phone, StringComparison.Ordinal))
        {
            return;
        }

        _contact = contactId;
        _phone = phone;
        _turn++;
        this.Show([]);
        _ = this.AskAsync();
    }

    internal void Clear() => this.Follow(Guid.Empty, string.Empty);

    /// <summary>Says whether the card holding the line is on screen; each time it comes on screen the question is asked.</summary>
    internal void SetShown(bool shown)
    {
        if (shown == _shown)
        {
            return;
        }

        _shown = shown;
        _ = this.AskAsync();
    }

    /// <summary>Asks again, as after a merge.</summary>
    internal void Refresh() => _ = this.AskAsync();

    /// <summary>A conversation arrived: when it was one of a listed customer and now is not, that customer was merged.</summary>
    internal void FollowPushed(ConversationRoomItem room)
    {
        foreach (PhoneDuplicateItem duplicate in _duplicates)
        {
            if (duplicate.RoomId == room.RoomId && duplicate.ContactId != room.ChannelContactId)
            {
                this.Refresh();
                return;
            }
        }
    }

    internal void RefreshRights() => this.OnPropertyChanged(nameof(this.CanMerge));

    internal void RefreshLocalizedText() => this.OnPropertyChanged(nameof(this.Text));

    private async Task AskAsync()
    {
        if (!_shown || _contact == Guid.Empty || string.IsNullOrWhiteSpace(_phone))
        {
            return;
        }

        int turn = ++_turn;
        // No answer comes back as an empty list: no line and no error.
        IReadOnlyList<PhoneDuplicateItem> answer = await _session.ListPhoneDuplicatesAsync(_contact).ConfigureAwait(true);
        if (turn == _turn)
        {
            this.Show(answer);
        }
    }

    private void Show(IReadOnlyList<PhoneDuplicateItem> duplicates)
    {
        _duplicates = duplicates;
        this.OnPropertyChanged(nameof(this.HasLine));
        this.OnPropertyChanged(nameof(this.Text));
        this.OnPropertyChanged(nameof(this.CanOpen));
        this.OnPropertyChanged(nameof(this.IsCount));
        this.OnPropertyChanged(nameof(this.CanMerge));
    }

    [RelayCommand]
    private Task OpenAsync() => this.CanOpen ? _openCustomer(_duplicates[0]) : Task.CompletedTask;

    [RelayCommand]
    private void Merge()
    {
        if (this.CanMerge)
        {
            _merge.Open(_duplicates);
        }
    }
}

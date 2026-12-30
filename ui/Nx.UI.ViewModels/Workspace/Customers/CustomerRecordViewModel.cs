// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Localization;

namespace Nx.UI.ViewModels.Workspace.Customers;

/// <summary>
/// The record of one customer, inside the customers section. The panels it shows are those of the conversation, which is
/// opened behind the record: it is not on screen, so nothing in it is marked read.
/// </summary>
public sealed partial class CustomerRecordViewModel : ObservableObject
{
    private readonly WorkspaceNavigationViewModel _navigation;
    private readonly LocalizationService _loc;
    private readonly Func<Guid, Task> _openBehind;
    private readonly Func<Guid, Task> _message;
    private readonly Action _follow;
    private readonly Func<Guid> _activeRoom;

    internal CustomerRecordViewModel(
        WorkspaceNavigationViewModel navigation,
        LocalizationService localization,
        Func<Guid, Task> openBehind,
        Func<Guid, Task> message,
        Action follow,
        Func<Guid> activeRoom)
    {
        _activeRoom = activeRoom;
        _navigation = navigation;
        _loc = localization;
        _openBehind = openBehind;
        _message = message;
        _follow = follow;
    }

    /// <summary>The customer; empty when no record is open.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOpen))]
    public partial Guid ContactId { get; private set; }

    /// <summary>True while a record is open.</summary>
    public bool IsOpen => this.ContactId != Guid.Empty;

    internal Guid ConversationId { get; private set; }

    /// <summary>True when there is a conversation to write in.</summary>
    [ObservableProperty]
    public partial bool HasConversation { get; private set; }

    /// <summary>True once the panels are those of this customer's conversation.</summary>
    [ObservableProperty]
    public partial bool IsReady { get; private set; }

    /// <summary>Name of the customer.</summary>
    [ObservableProperty]
    public partial string Name { get; private set; } = string.Empty;

    /// <summary>Text of the button that opens the conversation.</summary>
    public string MessageText => _loc.Get("CustomerMessage");

    /// <summary>Name of the button that goes back.</summary>
    public string BackText => _loc.Get("CustomerRecordBack");

    /// <summary>Name of the button that closes the record.</summary>
    public string CloseText => _loc.Get("CustomerRecordClose");

    /// <summary>Said when there is no conversation to write in.</summary>
    public string NoConversationText => _loc.Get("CustomerNoConversation");

    /// <summary>The customer the care card is to show; <see langword="null"/> while no record is on screen.</summary>
    internal (Guid ContactId, Guid ConversationId)? Shown
        => this.IsOpen && _navigation.IsCrmSection ? (this.ContactId, this.ConversationId) : null;

    internal void Open(Guid contactId, Guid conversationId, string name)
    {
        this.ConversationId = conversationId;
        this.HasConversation = conversationId != Guid.Empty;
        this.Name = name;
        this.ContactId = contactId;
        _navigation.IsCustomerRecordOpen = true;
        this.ShowReady();
        this.Show();
    }

    /// <summary>Closes the record.</summary>
    [RelayCommand]
    internal void Close()
    {
        if (!this.IsOpen)
        {
            return;
        }

        this.ContactId = Guid.Empty;
        this.ConversationId = Guid.Empty;
        this.HasConversation = false;
        this.Name = string.Empty;
        this.ShowReady();
        _navigation.IsCustomerRecordOpen = false;
        _follow();
    }

    // A customer without a conversation gets its name from the server.
    internal void Rename(Guid contactId, string name)
    {
        if (this.ContactId == contactId && name.Length > 0)
        {
            this.Name = name;
        }
    }

    // The inbox may have opened another conversation meanwhile, so the record's is opened again.
    internal void OnSectionChanged() => this.Show();

    internal void OnConversationGone(Guid conversationId)
    {
        if (this.IsOpen && conversationId == this.ConversationId)
        {
            this.Close();
        }
    }

    // Until then the room on screen is another one, and nothing of it stands in the record.
    internal void ShowReady() => this.IsReady = this.HasConversation && _activeRoom() == this.ConversationId;

    internal void ShowTexts()
    {
        this.OnPropertyChanged(nameof(this.MessageText));
        this.OnPropertyChanged(nameof(this.BackText));
        this.OnPropertyChanged(nameof(this.CloseText));
        this.OnPropertyChanged(nameof(this.NoConversationText));
    }

    private void Show()
    {
        if (this.Shown is { } shown && shown.ConversationId != Guid.Empty)
        {
            _ = _openBehind(shown.ConversationId);
        }

        _follow();
    }

    [RelayCommand]
    private Task MessageAsync() => this.HasConversation ? _message(this.ConversationId) : Task.CompletedTask;
}

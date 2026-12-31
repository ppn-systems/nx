// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Text;

namespace Nx.UI.ViewModels.Workspace.Customers;

// What a row already knows about the customer whose record it opens.
internal sealed record CustomerRecordPreview(
    string Initials,
    int ColorIndex,
    byte[]? AvatarBytes,
    string ChannelBadgeText,
    string StepName,
    uint StepColorArgb,
    bool HasDeal,
    bool HasTask);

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

    /// <summary>Initials for the picture, from the row the record was opened from.</summary>
    [ObservableProperty]
    public partial string Initials { get; private set; } = string.Empty;

    /// <summary>Colour of the initials.</summary>
    [ObservableProperty]
    public partial int ColorIndex { get; private set; }

    /// <summary>Picture of the customer, when the row had one.</summary>
    [ObservableProperty]
    public partial byte[]? AvatarBytes { get; private set; }

    /// <summary>Channel mark.</summary>
    [ObservableProperty]
    public partial string ChannelBadgeText { get; private set; } = string.Empty;

    /// <summary>Step of the row; the care card says it once it is read.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStep))]
    public partial string StepName { get; private set; } = string.Empty;

    /// <summary>Colour of that step.</summary>
    [ObservableProperty]
    public partial uint StepColorArgb { get; private set; }

    /// <summary>True when there is a step to show.</summary>
    public bool HasStep => this.StepName.Length > 0;

    /// <summary>True unless the row said there is no open deal: the shape the care card waits in.</summary>
    [ObservableProperty]
    public partial bool ExpectsDeal { get; private set; } = true;

    /// <summary>True when the row had a task.</summary>
    [ObservableProperty]
    public partial bool ExpectsTask { get; private set; }

    internal void Open(Guid contactId, Guid conversationId, string name, CustomerRecordPreview? preview = null)
    {
        this.Initials = preview?.Initials ?? VietnameseTextFolder.ExtractInitials(name);
        this.ColorIndex = preview?.ColorIndex ?? AvatarPalette.FromId(conversationId == Guid.Empty ? contactId : conversationId);
        this.AvatarBytes = preview?.AvatarBytes;
        this.ChannelBadgeText = preview?.ChannelBadgeText ?? string.Empty;
        this.StepName = preview?.StepName ?? string.Empty;
        this.StepColorArgb = preview?.StepColorArgb ?? 0;
        this.ExpectsDeal = preview?.HasDeal ?? true;
        this.ExpectsTask = preview?.HasTask ?? false;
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
        this.Initials = string.Empty;
        this.AvatarBytes = null;
        this.ChannelBadgeText = string.Empty;
        this.StepName = string.Empty;
        this.ExpectsDeal = true;
        this.ExpectsTask = false;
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
            this.Initials = VietnameseTextFolder.ExtractInitials(name);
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

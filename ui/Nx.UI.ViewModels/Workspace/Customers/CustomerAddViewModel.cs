// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;

namespace Nx.UI.ViewModels.Workspace.Customers;

/// <summary>The form that adds a customer by hand: a name, a phone, and behind one more step the three details.</summary>
public sealed partial class CustomerAddViewModel : ObservableObject
{
    private readonly ICustomerBook _book;
    private readonly LocalizationService _loc;
    private readonly Func<Guid, string, string, Task> _open;

    // Another opening of the form starts another generation: an answer of an older one changes nothing on it.
    private int _generation;
    private string _messageKey = string.Empty;
    private Guid _holder;
    private string _holderPhone = string.Empty;

    // "open" opens the record of a contact, with its name and the number that led to it; an empty contact only reads the book again.
    internal CustomerAddViewModel(ICustomerBook book, LocalizationService localization, TimeProvider time, Func<Guid, string, string, Task> open)
    {
        _book = book;
        _loc = localization;
        _open = open;
        this.Details = new CustomerDetailsForm(localization, time);
    }

    /// <summary>The three details.</summary>
    public CustomerDetailsForm Details { get; }

    /// <summary>True while the form is on screen.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    /// <summary>True when the details are shown.</summary>
    [ObservableProperty]
    public partial bool IsMoreShown { get; private set; }

    /// <summary>Typed name.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial string Name { get; set; } = string.Empty;

    /// <summary>Typed phone.</summary>
    [ObservableProperty]
    public partial string Phone { get; set; } = string.Empty;

    /// <summary>Said at the phone when it cannot be kept; empty otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPhoneError))]
    public partial string PhoneError { get; private set; } = string.Empty;

    /// <summary>True when <see cref="PhoneError"/> is shown.</summary>
    public bool HasPhoneError => this.PhoneError.Length > 0;

    partial void OnPhoneChanged(string value) => this.PhoneError = string.Empty;

    /// <summary>True while the add is under way.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial bool IsSaving { get; private set; }

    /// <summary>What did not work.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    public partial string Message { get; private set; } = string.Empty;

    /// <summary>True when <see cref="Message"/> is shown.</summary>
    public bool HasMessage => this.Message.Length > 0;

    /// <summary>True when the number is in use by a customer the member may open.</summary>
    [ObservableProperty]
    public partial bool CanOpenHolder { get; private set; }

    /// <summary>Title of the form.</summary>
    public string Title => _loc.BookAdd;

    /// <summary>Label of the name.</summary>
    public string NameLabel => _loc.BookAddName;

    /// <summary>Label of the phone.</summary>
    public string PhoneLabel => _loc.BookColumnPhone;

    /// <summary>Text of the button that shows the details.</summary>
    public string MoreText => _loc.BookAddMore;

    /// <summary>Text of the button that adds.</summary>
    public string SaveText => _loc.BookAddSave;

    /// <summary>Text of the button that closes.</summary>
    public string CancelText => _loc.CareCancel;

    /// <summary>Text of the button that opens the holder of the number.</summary>
    public string HolderText => _loc.BookAddOpenHolder;

    private bool CanSave => !this.IsSaving && !string.IsNullOrWhiteSpace(this.Name);

    internal void Open()
    {
        this.Close();
        this.IsOpen = true;
    }

    /// <summary>Closes the form; what was typed goes.</summary>
    [RelayCommand]
    internal void Close()
    {
        _generation++;
        this.IsOpen = false;
        this.IsMoreShown = false;
        this.IsSaving = false;
        this.Name = string.Empty;
        this.Phone = string.Empty;
        this.Details.Show(null);
        this.ClearMessage();
    }

    [RelayCommand]
    private void ShowMore() => this.IsMoreShown = true;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        if (!this.CanSave)
        {
            return;
        }

        this.ClearMessage();
        bool details = this.Details.Check();
        this.PhoneError = CustomerInputRules.IsPhone(this.Phone) ? string.Empty : _loc.BookPhoneWrong;
        if (!details || this.HasPhoneError)
        {
            return;
        }

        int generation = _generation;
        string name = this.Name.Trim();
        string phone = this.Phone.Trim();
        NewCustomer customer = new(
            name, phone, this.Details.BirthDay, this.Details.BirthMonth, this.Details.BirthYear, this.Details.Email.Trim(), this.Details.Gender);
        this.IsSaving = true;
        CustomerAddOutcome added = await SessionCallGuard
            .RunAsync(() => _book.AddAsync(customer), new CustomerAddOutcome(OpStatus.Unavailable, Guid.Empty))
            .ConfigureAwait(true);
        if (generation != _generation)
        {
            // The form was left: the book still has to show who was added.
            if (added.Status == OpStatus.Ok)
            {
                await _open(Guid.Empty, string.Empty, string.Empty).ConfigureAwait(true);
            }

            return;
        }

        this.IsSaving = false;
        if (added.Status == OpStatus.Ok)
        {
            this.Close();
            await _open(added.ContactId, name, string.Empty).ConfigureAwait(true);
        }
        else if (added.Status == OpStatus.Conflict)
        {
            _holder = added.ContactId;
            _holderPhone = phone;
            this.CanOpenHolder = added.ContactId != Guid.Empty;
            this.Say(nameof(LocalizationService.BookAddInUse));
        }
        else
        {
            this.Say(added.Status switch
            {
                OpStatus.Invalid => nameof(LocalizationService.BookAddInvalid),
                OpStatus.Forbidden => nameof(LocalizationService.CareForbidden),
                OpStatus.Ok or OpStatus.Conflict or OpStatus.Stale or OpStatus.Unauthorized or OpStatus.NotFound or OpStatus.RateLimited
                    or OpStatus.Unavailable or OpStatus.Fault or _ => nameof(LocalizationService.BookAddFailed),
            });
        }
    }

    [RelayCommand]
    private async Task OpenHolderAsync()
    {
        if (!this.CanOpenHolder)
        {
            return;
        }

        (Guid holder, string phone) = (_holder, _holderPhone);
        this.Close();
        await _open(holder, string.Empty, phone).ConfigureAwait(true);
    }

    internal void ShowTexts()
    {
        this.Details.ShowTexts();
        if (this.HasPhoneError)
        {
            this.PhoneError = _loc.BookPhoneWrong;
        }

        if (_messageKey.Length > 0)
        {
            this.Message = _loc.Get(_messageKey);
        }

        this.OnPropertyChanged(string.Empty);
    }

    private void Say(string key)
    {
        _messageKey = key;
        this.Message = _loc.Get(key);
    }

    private void ClearMessage()
    {
        _messageKey = string.Empty;
        this.Message = string.Empty;
        this.CanOpenHolder = false;
        _holder = Guid.Empty;
        _holderPhone = string.Empty;
    }
}

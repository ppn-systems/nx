// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.ComponentModel;
using System.Globalization;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Workspace.Abstractions;

namespace Nx.UI.ViewModels.Workspace.Customers;

/// <summary>
/// Birthday, e-mail and gender in the record of a customer, and, for a customer without a conversation, the phone. It
/// follows the record; an answer about another customer than the one on screen is dropped.
/// </summary>
public sealed partial class CustomerDetailsViewModel : ObservableObject, IDisposable
{
    private readonly ICustomerBook _book;
    private readonly IUIDispatcher _dispatcher;
    private readonly LocalizationService _loc;
    private readonly WorkspaceNavigationViewModel _navigation;
    private readonly CustomerRecordViewModel _record;
    private readonly Func<OmnichannelPermissionSet> _permissions;
    private IDisposable? _contacts;
    private CustomerDetails? _details;
    private Guid _contactId;
    private int _generation;
    private bool _locked;
    private string _messageKey = string.Empty;

    internal CustomerDetailsViewModel(
        IWorkspaceSession session,
        IUIDispatcher dispatcher,
        LocalizationService localization,
        TimeProvider time,
        WorkspaceNavigationViewModel navigation,
        CustomerRecordViewModel record,
        Func<OmnichannelPermissionSet> permissions)
    {
        _book = session.CustomerBook;
        _dispatcher = dispatcher;
        _loc = localization;
        _navigation = navigation;
        _record = record;
        _permissions = permissions;
        this.Form = new CustomerDetailsForm(localization, time);
        _record.PropertyChanged += this.OnRecordChanged;
        _navigation.PropertyChanged += this.OnNavigationChanged;
        _loc.LocaleChanged += this.OnLocaleChanged;
    }

    /// <summary>The form while editing.</summary>
    public CustomerDetailsForm Form { get; }

    /// <summary>True when the record has this part.</summary>
    [ObservableProperty]
    public partial bool IsVisible { get; private set; }

    /// <summary>True while the three are edited.</summary>
    [ObservableProperty]
    public partial bool IsEditing { get; private set; }

    /// <summary>True when the member may edit what was read.</summary>
    [ObservableProperty]
    public partial bool CanEdit { get; private set; }

    /// <summary>True while a write is under way.</summary>
    [ObservableProperty]
    public partial bool IsSaving { get; private set; }

    /// <summary>The birthday, or that there is none.</summary>
    [ObservableProperty]
    public partial string BirthdayText { get; private set; } = string.Empty;

    /// <summary>The e-mail, or that there is none.</summary>
    [ObservableProperty]
    public partial string EmailText { get; private set; } = string.Empty;

    /// <summary>The gender, or that there is none.</summary>
    [ObservableProperty]
    public partial string GenderText { get; private set; } = string.Empty;

    /// <summary>The phone of a customer without a conversation; empty otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPhone))]
    public partial string Phone { get; private set; } = string.Empty;

    /// <summary>True when <see cref="Phone"/> is shown.</summary>
    public bool HasPhone => this.Phone.Length > 0;

    /// <summary>One line about the last thing that did not work.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    public partial string Message { get; private set; } = string.Empty;

    /// <summary>True when <see cref="Message"/> is shown.</summary>
    public bool HasMessage => this.Message.Length > 0;

    /// <summary>Labels.</summary>
    public string BirthdayLabel => _loc.DetailsBirthday;

    /// <summary>Label of the e-mail.</summary>
    public string EmailLabel => _loc.DetailsEmail;

    /// <summary>Label of the gender.</summary>
    public string GenderLabel => _loc.DetailsGender;

    /// <summary>Label of the phone.</summary>
    public string PhoneLabel => _loc.BookColumnPhone;

    /// <summary>Text of the edit button.</summary>
    public string EditText => _loc.DetailsEdit;

    /// <summary>Text of the save button.</summary>
    public string SaveText => _loc.CareSave;

    /// <summary>Text of the cancel button.</summary>
    public string CancelText => _loc.CareCancel;

    internal void SetLocked(bool locked)
    {
        _locked = locked;
        this.Follow();
    }

    internal void OnPermissionsChanged()
    {
        if (!_permissions().CanHandle)
        {
            this.IsEditing = false;
        }

        this.Follow();
        this.ShowValues();
    }

    /// <summary>The connection came back: what is shown may be old.</summary>
    internal void Reload()
    {
        if (_contactId != Guid.Empty && !this.IsEditing)
        {
            _ = this.LoadAsync();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _record.PropertyChanged -= this.OnRecordChanged;
        _navigation.PropertyChanged -= this.OnNavigationChanged;
        _loc.LocaleChanged -= this.OnLocaleChanged;
        this.Reset();
    }

    [RelayCommand]
    private void Edit()
    {
        if (this.CanEdit)
        {
            this.ClearMessage();
            this.Form.Show(_details);
            this.IsEditing = true;
        }
    }

    [RelayCommand]
    private void Cancel()
    {
        this.ClearMessage();
        this.IsEditing = false;
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (_details is not { } held || this.IsSaving || !this.IsEditing)
        {
            return;
        }

        this.ClearMessage();
        if (!this.Form.Check())
        {
            return;
        }

        CustomerDetails wanted = new(
            held.Version, this.Form.BirthDay, this.Form.BirthMonth, this.Form.BirthYear, this.Form.Email.Trim(), this.Form.Gender);
        int generation = _generation;
        Guid contact = _contactId;
        this.IsSaving = true;
        CustomerDetailsAnswer answer = await SessionCallGuard
            .RunAsync(() => _book.SaveDetailsAsync(contact, wanted), new CustomerDetailsAnswer(OpStatus.Unavailable, null))
            .ConfigureAwait(true);
        if (generation != _generation)
        {
            return;
        }

        this.IsSaving = false;
        if (answer.Details is { } now)
        {
            _details = now;
        }

        if (answer.Status is OpStatus.Ok or OpStatus.Stale)
        {
            this.IsEditing = false;
        }

        if (answer.Status != OpStatus.Ok)
        {
            this.Say(answer.Status switch
            {
                OpStatus.Stale or OpStatus.Conflict => nameof(LocalizationService.DetailsStale),
                OpStatus.Invalid => nameof(LocalizationService.BookAddInvalid),
                OpStatus.Forbidden => nameof(LocalizationService.CareForbidden),
                OpStatus.Ok or OpStatus.Unauthorized or OpStatus.NotFound or OpStatus.RateLimited or OpStatus.Unavailable
                    or OpStatus.Fault or _ => nameof(LocalizationService.DetailsFailed),
            });
        }

        this.ShowValues();
    }

    // The record of a customer on screen, or nothing.
    private void Follow()
    {
        Guid shown = !_locked && _permissions().CanRead && _record.IsOpen && _navigation.IsCrmSection
            ? _record.ContactId
            : Guid.Empty;
        if (shown == _contactId)
        {
            return;
        }

        this.Reset();
        _contactId = shown;
        this.IsVisible = shown != Guid.Empty;
        if (this.IsVisible)
        {
            _contacts = _book.SubscribeContactChanged((id, name, phone) => _dispatcher.Post(() => this.OnContactPush(id, name, phone)));
            this.ShowValues();
            _ = this.LoadAsync();
        }
    }

    private void Reset()
    {
        _generation++;
        _contacts?.Dispose();
        _contacts = null;
        _contactId = Guid.Empty;
        _details = null;
        this.IsVisible = false;
        this.IsEditing = false;
        this.IsSaving = false;
        this.CanEdit = false;
        this.Phone = string.Empty;
        this.Form.Show(null);
        this.ClearMessage();
    }

    private async Task LoadAsync()
    {
        int generation = _generation;
        Guid contact = _contactId;
        CustomerDetailsAnswer answer = await SessionCallGuard
            .RunAsync(() => _book.LoadDetailsAsync(contact), new CustomerDetailsAnswer(OpStatus.Unavailable, null))
            .ConfigureAwait(true);
        if (generation != _generation)
        {
            return;
        }

        if (answer.Status == OpStatus.Ok && answer.Details is { } details)
        {
            _details = details;
            this.ClearMessage();
        }
        else
        {
            this.Say(nameof(LocalizationService.DetailsLoadFailed));
        }

        this.ShowValues();

        // With a conversation the card above has the name and the phone.
        if (_record.HasConversation)
        {
            return;
        }

        CustomerContact read = await SessionCallGuard
            .RunAsync(() => _book.LoadContactAsync(contact), new CustomerContact(OpStatus.Unavailable, string.Empty, string.Empty))
            .ConfigureAwait(true);
        if (generation == _generation && read.Status == OpStatus.Ok)
        {
            this.Phone = read.Phone;
            _record.Rename(contact, read.Name);
        }
    }

    private void OnContactPush(Guid contactId, string name, string phone)
    {
        if (contactId != _contactId)
        {
            return;
        }

        _record.Rename(contactId, name);
        if (!_record.HasConversation)
        {
            this.Phone = phone;
        }
    }

    private void ShowValues()
    {
        this.CanEdit = _details is not null && _permissions().CanHandle;
        string none = _loc.DetailsNone;
        CustomerDetails? d = _details;
        this.BirthdayText = d is not { BirthDay: > 0, BirthMonth: > 0 } ? none
            : d.BirthYear > 0 ? string.Create(CultureInfo.InvariantCulture, $"{d.BirthDay:D2}/{d.BirthMonth:D2}/{d.BirthYear:D4}")
            : string.Create(CultureInfo.InvariantCulture, $"{d.BirthDay:D2}/{d.BirthMonth:D2}");
        this.EmailText = d is { Email.Length: > 0 } ? d.Email : none;
        this.GenderText = d is null ? none : CustomerDetailsForm.GenderText(d.Gender, _loc);
    }

    private void OnRecordChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CustomerRecordViewModel.ContactId))
        {
            this.Follow();
        }
    }

    private void OnNavigationChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(WorkspaceNavigationViewModel.ActiveSection))
        {
            this.Follow();
        }
    }

    private void OnLocaleChanged()
    {
        this.Form.ShowTexts();
        this.ShowValues();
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
    }
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Customers;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens.Crm.CustomerBook;

/// <summary>Adding a customer by hand. What is typed is in memory only and is dropped when the form closes.</summary>
public sealed class CustomerAddScreen
{
    private readonly Func<ICustomerBookSocketClient?> _client;
    private readonly Func<string, bool> _can;
    private readonly ScreenCommand _command = new();
    private int _generation;

    /// <summary>Initializes a closed form.</summary>
    public CustomerAddScreen(Func<ICustomerBookSocketClient?> client, Func<string, bool> can)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(can);
        _client = client;
        _can = can;
    }

    /// <summary>Gets a value indicating whether the member may add a customer.</summary>
    public bool CanAdd => _can(AdminPermissions.ConversationHandle);

    /// <summary>Gets a value indicating whether the form is open.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>Gets or sets the name as typed.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the phone number as typed.</summary>
    public string Phone { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the details are shown.</summary>
    public bool ShowsMore { get; set; }

    /// <summary>Gets the birthday, e-mail and gender as typed.</summary>
    public CustomerDetailsForm Details { get; private set; } = new();

    /// <summary>Gets the localization key of why the customer was not added, or null.</summary>
    public string? ErrorKey
    {
        get;
        private set
        {
            field = value;
            this.FieldInError = FormField.None;
        }
    }

    /// <summary>Gets the field <see cref="ErrorKey"/> is about.</summary>
    public FormField FieldInError { get; private set; }

    /// <summary>Gets the customer that holds the number typed, when the member may see them; otherwise empty.</summary>
    public Guid HolderId { get; private set; }

    /// <summary>Gets a value indicating whether the request is in flight.</summary>
    public bool IsBusy => _command.IsBusy;

    /// <summary>Opens an empty form.</summary>
    public void Open()
    {
        if (this.CanAdd)
        {
            this.Close();
            this.IsOpen = true;
        }
    }

    /// <summary>Closes the form and drops what was typed.</summary>
    public void Close()
    {
        _generation++;
        this.IsOpen = false;
        this.Name = string.Empty;
        this.Phone = string.Empty;
        this.ShowsMore = false;
        this.Details = new CustomerDetailsForm();
        this.ErrorKey = null;
        this.HolderId = Guid.Empty;
    }

    /// <summary>Adds the customer. Returns the new id, or empty when none was added.</summary>
    public async Task<Guid> SaveAsync(CancellationToken ct = default)
    {
        ICustomerBookSocketClient? client = _client();
        if (!this.IsOpen || !this.CanAdd || client is null || this.IsBusy)
        {
            return Guid.Empty;
        }

        this.HolderId = Guid.Empty;
        string name = this.Name.Trim();
        if (name.Length == 0)
        {
            this.ErrorKey = "Crm_Error_Name";
            this.FieldInError = FormField.Name;
            return Guid.Empty;
        }

        if (!this.Details.TryReadBirthday(out byte day, out byte month, out short year))
        {
            this.ShowsMore = true;
            this.ErrorKey = "Crm_Error_Birthday";
            this.FieldInError = FormField.Birthday;
            return Guid.Empty;
        }

        NewCustomerDraft draft = new(name, this.Phone.Trim(), day, month, year, this.Details.Email.Trim(), this.Details.Gender);
        int generation = _generation;
        CustomerCreateOutcome? answer = null;
        bool added = await _command.RunAsync(
            async () =>
            {
                answer = await client.CreateAsync(draft, ct).ConfigureAwait(false);
                return answer.Status;
            },
            k => this.ErrorKey = k,
            ct,
            RefusalKey).ConfigureAwait(false);
        if (generation != _generation)
        {
            return Guid.Empty;
        }

        if (!added)
        {
            this.FieldInError = _command.LastStatus == OpStatus.Conflict ? FormField.Phone : FormField.None;
            this.HolderId = answer?.Status == OpStatus.Conflict ? answer.ContactId : Guid.Empty;
            return Guid.Empty;
        }

        this.Close();
        return answer!.ContactId;
    }

    private static string RefusalKey(OpStatus status)
        => status == OpStatus.Conflict ? "Crm_Error_PhoneInUse"
            : status == OpStatus.Invalid ? "Crm_Error_NewCustomer"
            : ScreenErrors.ForStatus(status);
}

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

/// <summary>
/// Birthday, e-mail and gender on the record of a customer, in memory only. A write names the version the form was
/// opened on, so a change by somebody else is refused and the new values are shown.
/// </summary>
public sealed class CustomerDetailsScreen
{
    private readonly Func<ICustomerBookSocketClient?> _client;
    private readonly Func<string, bool> _can;
    private readonly LoadSequence _sequence = new();
    private readonly ScreenCommand _command = new();
    private long _version;
    private int _generation;

    /// <summary>Initializes the screen.</summary>
    public CustomerDetailsScreen(Func<ICustomerBookSocketClient?> client, Func<string, bool> can)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(can);
        _client = client;
        _can = can;
    }

    /// <summary>Gets the customer shown.</summary>
    public Guid ContactId { get; private set; }

    /// <summary>Gets the details, or null while there are none to show.</summary>
    public CustomerDetailsSnapshot? Details { get; private set; }

    /// <summary>Gets the form, or null while nothing is edited.</summary>
    public CustomerDetailsForm? Form { get; private set; }

    /// <summary>Gets the localization key of why the details could not be read, or null.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Gets the localization key of why the last save was refused, or null.</summary>
    public string? ActionErrorKey
    {
        get;
        private set
        {
            field = value;
            this.FieldInError = FormField.None;
        }
    }

    /// <summary>Gets the field <see cref="ActionErrorKey"/> is about.</summary>
    public FormField FieldInError { get; private set; }

    /// <summary>Gets a value indicating whether a save is in flight.</summary>
    public bool IsBusy => _command.IsBusy;

    /// <summary>Gets a value indicating whether the member may change them.</summary>
    public bool CanEdit => _can(AdminPermissions.ConversationHandle);

    /// <summary>Reads the details of <paramref name="contactId"/>; an open form is left as typed.</summary>
    public async Task LoadAsync(Guid contactId, CancellationToken ct = default)
    {
        ICustomerBookSocketClient? client = _client();
        if (client is null || !_can(AdminPermissions.ConversationRead))
        {
            return;
        }

        if (contactId != this.ContactId)
        {
            this.Clear();
            this.ContactId = contactId;
        }

        await _sequence.RunAsync(
            static _ => { },
            k => this.ErrorKey = k,
            async ticket =>
            {
                CustomerDetailsOutcome read = await client.GetDetailsAsync(contactId, ct).ConfigureAwait(false);
                if (!_sequence.IsCurrent(ticket))
                {
                    return;
                }

                if (read.Status == OpStatus.Ok)
                {
                    this.Details = read.Details;
                }
                else if (read.Status is OpStatus.NotFound or OpStatus.Invalid or OpStatus.Forbidden)
                {
                    // A group, or a customer no longer seen: there is nothing to show.
                    this.Details = null;
                    this.Form = null;
                }
                else
                {
                    this.ErrorKey = ScreenErrors.ForStatus(read.Status);
                }
            },
            ct).ConfigureAwait(false);
    }

    /// <summary>Opens the form.</summary>
    public void Edit()
    {
        if (this.CanEdit && this.Details is { } details)
        {
            this.Form = CustomerDetailsForm.Of(details);
            _version = details.Version;
            this.ActionErrorKey = null;
        }
    }

    /// <summary>Closes the form.</summary>
    public void Cancel()
    {
        this.Form = null;
        this.ActionErrorKey = null;
    }

    /// <summary>Saves the form.</summary>
    public async Task<bool> SaveAsync(CancellationToken ct = default)
    {
        ICustomerBookSocketClient? client = _client();
        if (!this.CanEdit || client is null || this.Form is not { } form || this.IsBusy)
        {
            return false;
        }

        if (!form.TryReadBirthday(out byte day, out byte month, out short year))
        {
            this.ActionErrorKey = "Crm_Error_Birthday";
            this.FieldInError = FormField.Birthday;
            return false;
        }

        Guid contact = this.ContactId;
        int generation = _generation;
        CustomerDetailsSnapshot sent = new(_version, day, month, year, form.Email.Trim(), form.Gender);
        CustomerDetailsOutcome? answer = null;
        bool saved = await _command.RunAsync(
            async () =>
            {
                answer = await client.SetDetailsAsync(contact, sent, ct).ConfigureAwait(false);
                return answer.Status;
            },
            k => this.ActionErrorKey = k,
            ct,
            RefusalKey).ConfigureAwait(false);
        if (generation != _generation)
        {
            return false;
        }

        if (saved)
        {
            this.Details = answer!.Details;
            this.Form = null;
        }
        else if (answer?.Status == OpStatus.Stale)
        {
            this.Details = answer.Details;
            this.Form = CustomerDetailsForm.Of(answer.Details);
            _version = answer.Details.Version;
        }

        return saved;
    }

    /// <summary>Drops everything from memory.</summary>
    public void Clear()
    {
        _generation++;
        _ = _sequence.Begin();
        this.ContactId = Guid.Empty;
        this.Details = null;
        this.Form = null;
        this.ErrorKey = null;
        this.ActionErrorKey = null;
    }

    private static string RefusalKey(OpStatus status)
        => status == OpStatus.Stale ? "Crm_Error_Stale"
            : status == OpStatus.Conflict ? "Crm_Error_Merged"
            : status == OpStatus.Invalid ? "Crm_Error_Details"
            : ScreenErrors.ForStatus(status);
}

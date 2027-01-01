// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Customers;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens.Crm.CustomerBook;

/// <summary>Where the saving of customers as a file is.</summary>
public enum CustomerExportPhase
{
    /// <summary>Nothing is asked.</summary>
    Closed,

    /// <summary>Waiting for the member to agree that the file holds personal data.</summary>
    Confirm,

    /// <summary>The customers are being read.</summary>
    Running,
}

/// <summary>How the ids of an exported customer are written in the file.</summary>
/// <param name="Stage">The name of a step, or null.</param>
/// <param name="Tag">The name of a tag, or null.</param>
/// <param name="Member">The name of a member.</param>
/// <param name="Channel">The name of a channel.</param>
public sealed record CustomerExportNames(
    Func<Guid, string?> Stage,
    Func<Guid, string?> Tag,
    Func<Guid, string> Member,
    Func<ChannelKind, string> Channel);

/// <summary>
/// Saves the customers of a search as a file. What is read is handed to the saving and kept nowhere; leaving the page
/// or losing a right stops the reading.
/// </summary>
public sealed class CustomerExport
{
    private readonly Func<ICustomerBookSocketClient?> _client;
    private readonly Func<string, bool> _can;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private CustomerBookFilter _filter = new();
    private CancellationTokenSource? _abort;
    private int _generation;

    /// <summary>Initializes with nothing asked.</summary>
    public CustomerExport(
        Func<ICustomerBookSocketClient?> client,
        Func<string, bool> can,
        Func<TimeSpan, CancellationToken, Task> delay)
    {
        ArgumentNullException.ThrowIfNull(delay);
        _delay = delay;
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(can);
        _client = client;
        _can = can;
    }

    /// <summary>Gets a value indicating whether the member may save customers as a file.</summary>
    public bool CanExport => _can(AdminPermissions.ExportMember) && _can(AdminPermissions.ConversationAssign);

    /// <summary>Gets where the saving is.</summary>
    public CustomerExportPhase Phase { get; private set; }

    /// <summary>Gets the localization key of why no file was saved, or null.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Gets how many customers the file being read will hold, or 0 while not known.</summary>
    public int Total { get; private set; }

    /// <summary>Raised when a reading moved on.</summary>
    public event Action? Changed;

    /// <summary>Asks to agree to a file of the customers of <paramref name="filter"/>.</summary>
    public void Ask(CustomerBookFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (this.Phase == CustomerExportPhase.Closed && this.CanExport)
        {
            _filter = filter;
            this.ErrorKey = null;
            this.Phase = CustomerExportPhase.Confirm;
        }
    }

    /// <summary>Stops and drops the search, because the member says no, leaves the page or loses a right.</summary>
    public void Abort()
    {
        _generation++;
        _abort?.Cancel();
        _abort = null;
        _filter = new CustomerBookFilter();
        this.Total = 0;
        this.ErrorKey = null;
        this.Phase = CustomerExportPhase.Closed;
    }

    /// <summary>Reads every customer of the search and hands them, in the order shown, to <paramref name="save"/>.</summary>
    /// <returns>Whether a file was saved.</returns>
    public async Task<bool> ConfirmAsync(
        Func<IReadOnlyList<CustomerExportEntry>, CancellationToken, Task> save,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(save);
        if (this.Phase != CustomerExportPhase.Confirm)
        {
            return false;
        }

        int generation = ++_generation;
        using CancellationTokenSource abort = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _abort = abort;
        this.ErrorKey = null;
        this.Total = 0;
        this.Phase = CustomerExportPhase.Running;

        // Empty asks for the first page. The server names the export, and every later page is asked for by that name.
        Guid exportId = Guid.Empty;
        List<CustomerExportEntry> entries = [];

        // A customer who writes while the pages are read can turn up on two of them.
        HashSet<Guid> held = [];
        string? error = null;
        try
        {
            bool more = true;
            int waits = 0;
            while (more && error is null)
            {
                ICustomerBookSocketClient? client = _client();
                if (!this.CanExport)
                {
                    this.Abort();
                    return false;
                }

                if (client is null)
                {
                    error = ScreenErrors.Network;
                    break;
                }

                CustomerExportPage? page = null;
                try
                {
                    page = await client.ExportAsync(exportId, _filter, abort.Token).ConfigureAwait(false);
                }
                catch (Exception ex) when (RateLimitPause.IsRateLimited(ex) && waits < RateLimitPause.MaxWaits)
                {
                }

                if (generation != _generation)
                {
                    return false;
                }

                if (page is null || (page.Status == OpStatus.RateLimited && waits < RateLimitPause.MaxWaits))
                {
                    // The same page is asked again: the server's place has not moved.
                    waits++;
                    await _delay(RateLimitPause.Delay, abort.Token).ConfigureAwait(false);
                    if (generation != _generation)
                    {
                        return false;
                    }

                    continue;
                }

                waits = 0;

                if (page.Status != OpStatus.Ok)
                {
                    error = ScreenErrors.ForStatus(page.Status);
                }
                else if (page.TooMany)
                {
                    error = "Book_Export_TooMany";
                }
                else if (page.HasMore && page.Customers.Count == 0)
                {
                    error = "Error_Generic";
                }
                else
                {
                    if (exportId == Guid.Empty)
                    {
                        this.Total = page.Total;
                        this.Changed?.Invoke();
                    }

                    exportId = page.ExportId;
                    entries.AddRange(page.Customers.Where(c => held.Add(c.ContactId)));
                    more = page.HasMore;
                }
            }

            if (error is null)
            {
                await save(entries, abort.Token).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, abort.Token))
        {
            error = ScreenErrors.ForException(ex);
        }
        catch (OperationCanceledException) when (abort.IsCancellationRequested)
        {
            error = "Error_Generic";
        }

        if (generation != _generation)
        {
            return false;
        }

        _abort = null;
        if (error is not null)
        {
            this.ErrorKey = error;
            this.Phase = CustomerExportPhase.Confirm;
            return false;
        }

        this.Abort();
        return true;
    }

    /// <summary>The file as rows: the header, then one customer a row. No amount is part of it.</summary>
    public static IReadOnlyList<IReadOnlyList<string>> Rows(
        IReadOnlyList<string> header,
        IReadOnlyList<CustomerExportEntry> entries,
        CustomerExportNames names,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(time);
        string Day(long unixMs) => unixMs == 0 ? string.Empty : CrmText.Date(unixMs, time);
        return
        [
            header,
            .. entries.Select(e => (IReadOnlyList<string>)
            [
                e.DisplayName,
                CustomerFileReader.PhoneCell(e.PhoneNumber),
                string.Join(", ", e.ChannelKinds.Select(names.Channel).Distinct()),
                names.Stage(e.StageId) ?? string.Empty,
                string.Join(", ", e.TagIds.Select(names.Tag).Where(static n => n is not null)),
                string.Join(", ", e.AssigneeMemberIds.Select(names.Member)),
                e.TimesBought.ToString(System.Globalization.CultureInfo.InvariantCulture),
                Day(e.LastPurchaseAtUnixMs),
                Day(e.LastMessageAtUnixMs),
                Day(e.AddedAtUnixMs),
            ]),
        ];
    }
}

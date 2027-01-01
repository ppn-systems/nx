// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Contracts.Omnichannel.Customers.C2S;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Customers;
using Nx.Web.ViewModels.Screens.People.Bulk;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens.Crm.CustomerBook;

/// <summary>
/// Adds customers from a CSV file. The file stays in memory and is dropped when the dialog closes, the page is left or
/// the right to add is lost.
/// </summary>
public sealed class CustomerImport
{
    private readonly Func<ICustomerBookSocketClient?> _client;
    private readonly Func<string, bool> _can;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private CancellationTokenSource? _abort;

    // Counts the files and the closings; work that finishes after a newer one is ignored.
    private int _choice;

    /// <summary>Initializes a closed dialog.</summary>
    public CustomerImport(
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

    /// <summary>Raised when a run moved on.</summary>
    public event Action? Changed;

    /// <summary>Gets a value indicating whether the member may add customers from a file.</summary>
    public bool CanImport => _can(AdminPermissions.ConversationAssign);

    /// <summary>Gets where the dialog is.</summary>
    public ImportPhase Phase { get; private set; }

    /// <summary>Gets the lines of the chosen file.</summary>
    public IReadOnlyList<CustomerFileLine> Lines { get; private set; } = [];

    /// <summary>Gets how many lines can be sent.</summary>
    public int ValidCount => this.Lines.Count(static l => l.Customer is not null);

    /// <summary>Gets how many customers were added.</summary>
    public int AddedCount => this.Lines.Count(static l => l.State == CustomerFileLineState.Added);

    /// <summary>Gets how many lines were not added.</summary>
    public int SkippedCount => this.Lines.Count - this.AddedCount;

    /// <summary>Gets a value indicating whether some lines had no answer and can be sent again.</summary>
    public bool CanRetry => this.Phase == ImportPhase.Result && this.Lines.Any(static l => l.State == CustomerFileLineState.Waiting);

    /// <summary>Gets the localization key of what is wrong with the file or stopped the run, or null.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Opens the dialog.</summary>
    public void Open()
    {
        if (this.Phase == ImportPhase.Closed && this.CanImport)
        {
            this.Phase = ImportPhase.Choose;
        }
    }

    /// <summary>Records why a chosen file could not be read at all.</summary>
    public void Reject(string errorKey)
    {
        if (this.Phase is ImportPhase.Choose or ImportPhase.Preview)
        {
            _choice++;
            this.Lines = [];
            this.ErrorKey = errorKey;
            this.Phase = ImportPhase.Choose;
        }
    }

    /// <summary>Reads and previews a chosen file. Sends nothing.</summary>
    public async Task LoadFileAsync(Func<CancellationToken, Task<byte[]>> read, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(read);
        if (this.Phase is not (ImportPhase.Choose or ImportPhase.Preview))
        {
            return;
        }

        int choice = ++_choice;
        this.Lines = [];
        this.ErrorKey = null;
        this.Phase = ImportPhase.Choose;
        Task<byte[]> reading = read(ct);
        await ((Task)reading).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (choice != _choice)
        {
            return;
        }

        byte[] bytes = await reading.ConfigureAwait(false);
        if (bytes.Length > CustomerFileReader.MaxBytes)
        {
            this.Reject("Book_Import_TooBig");
            return;
        }

        if (!AccountFileReader.TryDecode(bytes, out string text))
        {
            this.Reject("Import_File_Encoding");
            return;
        }

        string? error = CustomerFileReader.Read(text, out IReadOnlyList<CustomerFileLine> lines);
        if (error is not null)
        {
            this.Reject(error);
            return;
        }

        this.Lines = lines;
        this.Phase = ImportPhase.Preview;
    }

    /// <summary>Sends the lines of the preview.</summary>
    public Task ConfirmAsync(CancellationToken ct = default)
        => this.Phase == ImportPhase.Preview && this.ValidCount > 0 ? this.SendAsync(ct) : Task.CompletedTask;

    /// <summary>Sends again, with the same ids, the lines that had no answer.</summary>
    public Task RetryAsync(CancellationToken ct = default) => this.CanRetry ? this.SendAsync(ct) : Task.CompletedTask;

    /// <summary>The lines that were not added, as rows of the file with the reason last.</summary>
    public IReadOnlyList<IReadOnlyList<string>> SkippedRows(IReadOnlyList<string> header, Func<CustomerFileLine, string> reason)
    {
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(reason);
        return
        [
            header,
            .. this.Lines.Where(static l => l.State != CustomerFileLineState.Added).Select(l => (IReadOnlyList<string>)
            [
                l.Cells[0], CustomerFileReader.PhoneCell(l.Cells[1]), l.Cells[2], l.Cells[3], l.Cells[4], reason(l),
            ]),
        ];
    }

    /// <summary>Closes the dialog; a run goes on until it ends.</summary>
    public void Close()
    {
        if (this.Phase != ImportPhase.Running)
        {
            this.Abort();
        }
    }

    /// <summary>Stops a run and drops the file, because the page is left or a right is lost.</summary>
    public void Abort()
    {
        _choice++;
        _abort?.Cancel();
        _abort = null;
        this.Lines = [];
        this.ErrorKey = null;
        this.Phase = ImportPhase.Closed;
    }

    private async Task SendAsync(CancellationToken ct)
    {
        int choice = ++_choice;
        using CancellationTokenSource abort = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _abort = abort;
        this.ErrorKey = null;
        this.Phase = ImportPhase.Running;
        this.Changed?.Invoke();
        CustomerFileLine[][] packets =
            [.. this.Lines.Where(static l => l.State == CustomerFileLineState.Waiting).Chunk(ImportCustomers.MaxLines)];
        foreach (CustomerFileLine[] packet in packets)
        {
            CustomerImportResponse? response = null;
            for (int waits = 0; response is null; waits++)
            {
                if (!this.CanImport)
                {
                    this.Abort();
                    return;
                }

                ICustomerBookSocketClient? client = _client();
                if (client is null)
                {
                    this.ErrorKey = ScreenErrors.Network;
                    break;
                }

                try
                {
                    response = await client
                        .ImportAsync([.. packet.Select(static l => new CustomerImportDraft(l.Id, l.Customer!))], abort.Token)
                        .ConfigureAwait(false);
                    if (response.Status == OpStatus.RateLimited && waits < RateLimitPause.MaxWaits)
                    {
                        response = null;
                    }
                }
                catch (Exception ex) when (RateLimitPause.IsRateLimited(ex) && waits < RateLimitPause.MaxWaits)
                {
                }
                catch (Exception ex) when (ScreenErrors.IsTransport(ex, abort.Token))
                {
                    if (choice != _choice)
                    {
                        return;
                    }

                    this.ErrorKey = ScreenErrors.ForException(ex);
                    break;
                }
                catch (OperationCanceledException) when (abort.IsCancellationRequested)
                {
                    break;
                }

                if (choice != _choice)
                {
                    return;
                }

                if (response is null)
                {
                    // The same packet, with the same ids, is sent again.
                    await _delay(RateLimitPause.Delay, abort.Token)
                        .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                    if (choice != _choice)
                    {
                        return;
                    }

                    if (abort.IsCancellationRequested)
                    {
                        break;
                    }
                }
            }

            if (response is null)
            {
                break;
            }

            if (choice != _choice)
            {
                return;
            }

            if (response.Status != OpStatus.Ok || response.Lines.Count != packet.Length)
            {
                this.ErrorKey = ScreenErrors.ForStatus(response.Status);
                break;
            }

            for (int i = 0; i < packet.Length; i++)
            {
                packet[i].State = response.Lines[i] switch
                {
                    CustomerImportOutcome.Added => CustomerFileLineState.Added,
                    CustomerImportOutcome.NumberInUse => CustomerFileLineState.NumberInUse,
                    CustomerImportOutcome.Invalid => CustomerFileLineState.Invalid,
                    _ => CustomerFileLineState.Invalid,
                };
            }

            this.Changed?.Invoke();
        }

        if (choice != _choice)
        {
            return;
        }

        _abort = null;
        this.Phase = ImportPhase.Result;
    }
}

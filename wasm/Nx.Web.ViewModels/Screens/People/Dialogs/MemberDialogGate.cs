// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;

namespace Nx.Web.ViewModels.Screens.People.Dialogs;

/// <summary>
/// The single busy flag shared by every member dialog: while one dialog request is in flight no other dialog can
/// send a request.
/// </summary>
public sealed class MemberDialogGate
{
    private readonly ScreenCommand _command = new();

    /// <summary>Gets a value indicating whether a dialog request is in flight.</summary>
    public bool IsBusy => _command.IsBusy;

    // What the server answered to the last request, or null; a dialog places its refusal by it.
    internal OpStatus? LastStatus => _command.LastStatus;

    /// <summary>Gets a value indicating whether a client exists and no dialog request is in flight.</summary>
    /// <param name="client">Accessor of the live feature client (changes after a reconnect).</param>
    public bool IsAvailable<TClient>(Func<TClient?> client)
        where TClient : class
    {
        ArgumentNullException.ThrowIfNull(client);
        return client() is not null && !this.IsBusy;
    }

    /// <summary>Sends one request under the gate: awaits <paramref name="call"/>, maps the status and always releases the gate.</summary>
    /// <param name="client">Accessor of the live feature client.</param>
    /// <param name="call">The client call returning its status.</param>
    /// <param name="conflictKey">Localization key used instead of the generic one when the status is <see cref="OpStatus.Conflict"/>.</param>
    /// <param name="ct">The caller's token; only its cancellation propagates.</param>
    /// <returns>The outcome; <c>Sent == false</c> when there was no client or a request was in flight.</returns>
    public async Task<MemberDialogOutcome> SendAsync<TClient>(
        Func<TClient?> client,
        Func<TClient, Task<OpStatus>> call,
        string? conflictKey = null,
        CancellationToken ct = default)
        where TClient : class
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(call);
        TClient? live = client();
        if (live is null || this.IsBusy)
        {
            return new MemberDialogOutcome(false, null);
        }

        string? errorKey = null;
        _ = await _command.RunAsync(
            () => call(live),
            key => errorKey = key,
            ct,
            status => status == OpStatus.Conflict && conflictKey is not null ? conflictKey : ScreenErrors.ForStatus(status)).ConfigureAwait(false);
        return new MemberDialogOutcome(true, errorKey);
    }
}

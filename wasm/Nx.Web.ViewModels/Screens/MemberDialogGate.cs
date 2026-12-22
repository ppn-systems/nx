// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nx.Contracts.Common;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// The single busy flag shared by every member dialog: while one dialog request is in flight no other dialog can
/// send a request.
/// </summary>
public sealed class MemberDialogGate
{
    /// <summary>Gets a value indicating whether a dialog request is in flight.</summary>
    public bool IsBusy { get; private set; }

    /// <summary>Gets a value indicating whether a client exists and no dialog request is in flight.</summary>
    /// <param name="client">Accessor of the live feature client (changes after a reconnect).</param>
    public bool IsAvailable<TClient>(Func<TClient?> client)
        where TClient : class
    {
        ArgumentNullException.ThrowIfNull(client);
        return client() is not null && !this.IsBusy;
    }

    /// <summary>Returns the client and marks the gate busy; <see langword="null"/> (nothing changed) when there is no client or a request is in flight.</summary>
    /// <param name="client">Accessor of the live feature client.</param>
    public TClient? TryBegin<TClient>(Func<TClient?> client)
        where TClient : class
    {
        ArgumentNullException.ThrowIfNull(client);
        TClient? live = client();
        if (live is null || this.IsBusy)
        {
            return null;
        }

        this.IsBusy = true;
        return live;
    }

    /// <summary>Marks the request finished.</summary>
    public void End() => this.IsBusy = false;

    /// <summary>Sends one request under the gate: begins, awaits <paramref name="call"/>, maps the status and always releases the gate (cancellation propagates).</summary>
    /// <param name="client">Accessor of the live feature client.</param>
    /// <param name="call">The client call returning its status.</param>
    /// <param name="conflictKey">Localization key used instead of the generic one when the status is <see cref="OpStatus.Conflict"/>.</param>
    /// <returns>The outcome; <c>Sent == false</c> when there was no client or a request was in flight.</returns>
    public async Task<MemberDialogOutcome> SendAsync<TClient>(Func<TClient?> client, Func<TClient, Task<OpStatus>> call, string? conflictKey = null)
        where TClient : class
    {
        ArgumentNullException.ThrowIfNull(call);
        TClient? live = this.TryBegin(client);
        if (live is null)
        {
            return new MemberDialogOutcome(false, null);
        }

        try
        {
            OpStatus status = await call(live).ConfigureAwait(false);
            if (status == OpStatus.Ok)
            {
                return new MemberDialogOutcome(true, null);
            }

            return new MemberDialogOutcome(true, status == OpStatus.Conflict && conflictKey is not null ? conflictKey : ScreenErrors.ForStatus(status));
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex))
        {
            return new MemberDialogOutcome(true, ScreenErrors.Network);
        }
        finally
        {
            this.End();
        }
    }
}

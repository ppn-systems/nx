// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Abstractions;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// The single busy flag shared by every member dialog: while one dialog request is in flight no other dialog can
/// send a request.
/// </summary>
public sealed class MemberDialogGate
{
    private readonly Func<IIdentitySocketClient?> _client;

    /// <summary>Initializes the gate.</summary>
    /// <param name="client">Accessor of the live identity client (changes after a reconnect).</param>
    public MemberDialogGate(Func<IIdentitySocketClient?> client)
    {
        ArgumentNullException.ThrowIfNull(client);
        _client = client;
    }

    /// <summary>Gets a value indicating whether a dialog request is in flight.</summary>
    public bool IsBusy { get; private set; }

    /// <summary>Gets a value indicating whether a client exists and no dialog request is in flight.</summary>
    public bool IsAvailable => _client() is not null && !this.IsBusy;

    /// <summary>Returns the client and marks the gate busy; <see langword="null"/> (nothing changed) when there is no client or a request is in flight.</summary>
    public IIdentitySocketClient? TryBegin()
    {
        IIdentitySocketClient? client = _client();
        if (client is null || this.IsBusy)
        {
            return null;
        }

        this.IsBusy = true;
        return client;
    }

    /// <summary>Marks the request finished.</summary>
    public void End() => this.IsBusy = false;

    /// <summary>Sends one request under the gate: begins, awaits <paramref name="call"/>, maps the status and always releases the gate.</summary>
    /// <param name="call">The client call returning its status.</param>
    /// <param name="conflictKey">Localization key used instead of the generic one when the status is <see cref="OpStatus.Conflict"/>.</param>
    /// <param name="ct">Cancellation token (cancellation propagates; the gate is still released).</param>
    /// <returns>The outcome; <c>Sent == false</c> when there was no client or a request was in flight.</returns>
    public async Task<MemberDialogOutcome> SendAsync(Func<IIdentitySocketClient, Task<OpStatus>> call, string? conflictKey = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(call);
        IIdentitySocketClient? client = this.TryBegin();
        if (client is null)
        {
            return new MemberDialogOutcome(false, null);
        }

        try
        {
            ct.ThrowIfCancellationRequested();
            OpStatus status = await call(client).ConfigureAwait(false);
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

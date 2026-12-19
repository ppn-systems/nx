// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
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
}

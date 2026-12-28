// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Web.ViewModels.Screens;

/// <summary>The subscription to the push of one client at a time.</summary>
internal sealed class ClientSubscription<TClient>(Func<TClient, IDisposable> subscribe) : IDisposable
    where TClient : class
{
    private IDisposable? _subscription;

    /// <summary>Gets the client attached to, or null.</summary>
    public TClient? Client { get; private set; }

    /// <summary>Subscribes to <paramref name="client"/> and lets go of another one; the same client is left as it is.</summary>
    public void Attach(TClient client)
    {
        if (ReferenceEquals(client, this.Client))
        {
            return;
        }

        this.Dispose();
        this.Client = client;
        _subscription = subscribe(client);
    }

    /// <summary>Lets go of the client, so that attaching to it again subscribes again.</summary>
    public void Detach()
    {
        this.Dispose();
        this.Client = null;
    }

    /// <summary>Ends the subscription; a later load of a page that was left does not start it again.</summary>
    public void Dispose()
    {
        _subscription?.Dispose();
        _subscription = null;
    }
}

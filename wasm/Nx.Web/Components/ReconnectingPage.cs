// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.Components;

/// <summary>A page that re-renders when the session changes and reloads once after each reconnect.</summary>
public abstract class ReconnectingPage : ComponentBase, IDisposable
{
    private bool _wasOffline;

    /// <summary>Gets or sets the signed-in session.</summary>
    [Inject]
    protected AdminSession Session { get; set; } = default!;

    /// <summary>Gets a value indicating whether a reload is safe now; false while it would lose unsaved input.</summary>
    protected virtual bool CanReload => true;

    /// <inheritdoc />
    public void Dispose()
    {
        this.Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <inheritdoc />
    protected override void OnInitialized() => this.Session.Changed += this.OnSessionChanged;

    /// <summary>Loads the page data again.</summary>
    protected abstract Task ReloadAsync();

    /// <summary>Unsubscribes from the session; a page that holds more releases it first.</summary>
    /// <param name="disposing">True when called from <see cref="Dispose()"/>.</param>
    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
        {
            this.Session.Changed -= this.OnSessionChanged;
        }
    }

    private void OnSessionChanged()
    {
        bool reconnected = _wasOffline && !this.Session.IsOffline && this.Session.State == AdminState.SignedIn;
        _wasOffline = this.Session.IsOffline;
        _ = this.InvokeAsync(async () =>
        {
            if (reconnected && this.CanReload)
            {
                await this.ReloadAsync().ConfigureAwait(true);
            }

            this.StateHasChanged();
        });
    }
}

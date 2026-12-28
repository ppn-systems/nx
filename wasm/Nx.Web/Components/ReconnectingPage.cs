// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using Nx.Web.Services;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.Components;

/// <summary>
/// A page that re-renders when the session changes, reloads once after each reconnect and holds back a silent update
/// while it has unfinished work.
/// </summary>
public abstract class ReconnectingPage : ComponentBase, IDisposable
{
    private bool _wasOffline;

    /// <summary>Gets or sets the signed-in session.</summary>
    [Inject]
    protected AdminSession Session { get; set; } = default!;

    [Inject]
    private UpdateBridge Updates { get; set; } = default!;

    /// <summary>Gets the name under which the page reports unfinished work, or null when it never has any.</summary>
    protected virtual string? BusyKey => null;

    /// <summary>Gets a value indicating whether an update now would lose typed input or a request in flight.</summary>
    protected virtual bool HasUnfinishedWork => false;

    /// <summary>Gets a value indicating whether a reload is safe now; false while it would lose unsaved input.</summary>
    protected virtual bool CanReload => true;

    /// <inheritdoc />
    [SuppressMessage("Design", "CA1063", Justification = "Taking the busy report back must not depend on an override calling base.Dispose(bool).")]
    public void Dispose()
    {
        try
        {
            this.Dispose(true);
        }
        finally
        {
            // Here and not in Dispose(bool): a page cannot forget what it did not have to write, and a release that
            // fails must not leave the update held back.
            if (this.BusyKey is { } key)
            {
                _ = this.Updates.SetBusyAsync(key, false);
            }
        }

        GC.SuppressFinalize(this);
    }

    /// <inheritdoc />
    protected override void OnInitialized() => this.Session.Changed += this.OnSessionChanged;

    /// <inheritdoc />
    protected override Task OnAfterRenderAsync(bool firstRender)
        => this.BusyKey is { } key ? this.Updates.SetBusyAsync(key, this.HasUnfinishedWork) : Task.CompletedTask;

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

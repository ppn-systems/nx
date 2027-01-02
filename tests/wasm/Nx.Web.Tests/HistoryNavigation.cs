// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;

namespace Nx.Web.Tests;

/// <summary>A portal address with the history of a browser: a navigation adds an entry or replaces one, and Back goes back.</summary>
internal sealed class HistoryNavigation : NavigationManager
{
    private const string Origin = "https://admin.example.com/";

    private readonly Stack<string> _before = new();

    public HistoryNavigation(string page) => this.Initialize(Origin, Origin + page);

    /// <summary>The address as a page reads it.</summary>
    public string Relative => this.ToBaseRelativePath(this.Uri);

    /// <summary>Every address the tab has shown since it opened, in order.</summary>
    public List<string> Visited { get; } = [];

    public void Back()
    {
        this.Uri = this._before.Pop();
        this.NotifyLocationChanged(false);
    }

    private bool _locked;

    protected override void NavigateToCore(string uri, NavigationOptions options)
    {
        if (this._locked)
        {
            _ = this.AskAsync(uri, options);
            return;
        }

        this.Go(uri, options);
    }

    protected override void SetNavigationLockState(bool value) => this._locked = value;

    // A page with a lock is asked before the address changes, as in the browser.
    private async Task AskAsync(string uri, NavigationOptions options)
    {
        if (await this.NotifyLocationChangingAsync(uri, options.HistoryEntryState, isNavigationIntercepted: false).ConfigureAwait(false))
        {
            this.Go(uri, options);
        }
    }

    private void Go(string uri, NavigationOptions options)
    {
        if (!options.ReplaceHistoryEntry)
        {
            this._before.Push(this.Uri);
        }

        this.Uri = this.ToAbsoluteUri(uri).ToString();
        this.Visited.Add(this.Relative);
        this.NotifyLocationChanged(false);
    }
}

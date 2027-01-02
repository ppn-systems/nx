// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;

namespace Nx.Web.Tests.Access;

/// <summary>A browser's history for a page with a navigation lock: the page is asked before the address changes.</summary>
internal sealed class LockedHistoryNavigation : NavigationManager
{
    private const string Origin = "https://admin.example.com/";

    private readonly Stack<string> _before = new();

    private bool _locked;

    public LockedHistoryNavigation(string page) => this.Initialize(Origin, Origin + page);

    /// <summary>The address as a page reads it.</summary>
    public string Relative => this.ToBaseRelativePath(this.Uri);

    /// <summary>Every address the tab has shown since it opened, in order.</summary>
    public List<string> Visited { get; } = [];

    public void Back()
    {
        this.Uri = this._before.Pop();
        this.NotifyLocationChanged(false);
    }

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

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// One block of the overview: it loads and fails on its own. <see cref="Data"/> stays null until a load succeeded,
/// so a block never shows zero for something it could not load; a later failure keeps the last data beside the error.
/// A block the server refuses, or whose right the member lost, holds nothing.
/// </summary>
/// <typeparam name="T">What the block shows.</typeparam>
public sealed class OverviewBlock<T>
    where T : class
{
    private readonly LoadSequence _loads = new();
    private bool _answerRefused;
    private readonly Func<bool> _canView;
    private readonly Func<CancellationToken, Task<(OpStatus Status, T? Data)>?> _request;

    private readonly Action _changed;

    // The request is null while there is no live connection to send it on.
    internal OverviewBlock(Func<bool> canView, Func<CancellationToken, Task<(OpStatus Status, T? Data)>?> request, Action changed)
    {
        _changed = changed;
        _canView = canView;
        _request = request;
    }

    /// <summary>Gets a value indicating whether the signed-in member has the right to the block's data.</summary>
    public bool CanView => _canView();

    /// <summary>Gets a value indicating whether the server answered the last load with "forbidden".</summary>
    public bool IsRefused { get; private set; }

    /// <summary>Gets a value indicating whether the block is on the page: the member has the right and the server agrees.</summary>
    public bool IsShown => this.CanView && !this.IsRefused;

    /// <summary>Gets the loaded data, or null when nothing was loaded yet.</summary>
    public T? Data { get; private set; }

    /// <summary>Gets a value indicating whether a request is in flight.</summary>
    public bool IsLoading { get; private set; }

    /// <summary>Gets the localization key of the last load's error, or null.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Loads the block; does nothing for a member without the right. The newest load wins.</summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        if (!this.CanView)
        {
            return;
        }

        await _loads.RunAsync(
            v => this.IsLoading = v,
            k => this.ErrorKey = k,
            async ticket =>
            {
                _answerRefused = false;
                Task<(OpStatus Status, T? Data)>? request = _request(ct);
                if (request is null)
                {
                    this.ErrorKey = ScreenErrors.Network;
                    return;
                }

                OpStatus status;
                T? data;
                try
                {
                    (status, data) = await request.ConfigureAwait(false);
                }
                catch (Exception ex) when (ScreenErrors.IsForbidden(ex) && _loads.IsCurrent(ticket))
                {
                    _answerRefused = true;
                    throw;
                }

                if (!_loads.IsCurrent(ticket))
                {
                    return;
                }

                _answerRefused = status == OpStatus.Forbidden;
                if (status != OpStatus.Ok)
                {
                    this.ErrorKey = ScreenErrors.ForStatus(status);
                    return;
                }

                this.Data = data;
            },
            ct).ConfigureAwait(false);

        // While a newer load runs, its answer decides.
        if (!this.IsLoading)
        {
            this.IsRefused = _answerRefused;
            if (this.IsRefused)
            {
                this.Data = null;
            }
        }

        _changed();
    }

    // Follows a change of rights: forgets what the member may no longer see and loads what has just appeared.
    internal Task SyncRightAsync(CancellationToken ct)
    {
        if (!this.CanView)
        {
            _ = _loads.Begin();
            this.Data = null;
            this.ErrorKey = null;
            this.IsLoading = false;
            this.IsRefused = false;
            return Task.CompletedTask;
        }

        return this.Data is null && this.ErrorKey is null && !this.IsLoading && !this.IsRefused
            ? this.LoadAsync(ct)
            : Task.CompletedTask;
    }
}

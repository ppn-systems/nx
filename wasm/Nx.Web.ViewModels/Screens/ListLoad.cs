// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;

namespace Nx.Web.ViewModels.Screens;

/// <summary>The flags of one list and the loads that set them; the newest load wins.</summary>
internal sealed class ListLoad
{
    private readonly LoadSequence _sequence = new();

    /// <summary>Gets a value indicating whether the list is loading.</summary>
    public bool IsLoading { get; private set; }

    /// <summary>Gets a value indicating whether the list arrived at least once.</summary>
    public bool IsLoaded { get; private set; }

    /// <summary>Gets the localization key of the last list error, or null.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Asks for the list and applies the answer, unless a newer load or <see cref="Reset"/> came meanwhile.</summary>
    /// <param name="request">Sends the request.</param>
    /// <param name="status">Reads the status of an answer.</param>
    /// <param name="apply">Takes over an answer that is <see cref="OpStatus.Ok"/>.</param>
    /// <param name="ct">The caller's token.</param>
    /// <param name="overtaken">Returns whether something newer than the answer arrived while it was awaited.</param>
    /// <param name="loading">Sets the flag of this load when it is not <see cref="IsLoading"/>.</param>
    public Task RunAsync<TReply>(
        Func<Task<TReply>> request,
        Func<TReply, OpStatus> status,
        Action<TReply> apply,
        CancellationToken ct,
        Func<bool>? overtaken = null,
        Action<bool>? loading = null)
        => _sequence.RunAsync(
            loading ?? (v => this.IsLoading = v),
            k => this.ErrorKey = k,
            async ticket =>
            {
                TReply reply = await request().ConfigureAwait(false);
                if (!_sequence.IsCurrent(ticket) || overtaken?.Invoke() == true)
                {
                    return;
                }

                OpStatus answered = status(reply);
                if (answered == OpStatus.Ok)
                {
                    apply(reply);
                    this.IsLoaded = true;
                }
                else
                {
                    this.ErrorKey = ScreenErrors.ForStatus(answered);
                }
            },
            ct);

    /// <summary>Records that the whole list arrived without being asked for.</summary>
    public void MarkLoaded()
    {
        this.IsLoaded = true;
        this.ErrorKey = null;
    }

    /// <summary>Forgets the flags; a load still running changes nothing.</summary>
    public void Reset()
    {
        _ = _sequence.Begin();
        this.IsLoading = false;
        this.IsLoaded = false;
        this.ErrorKey = null;
    }
}

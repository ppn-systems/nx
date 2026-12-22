// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// Latest-wins gate for list loads: each load takes a ticket and applies its response only while its ticket is
/// still the newest. Single-threaded use (WebAssembly); no locks.
/// </summary>
internal sealed class LoadSequence
{
    private long _latest;

    /// <summary>Gets the newest ticket handed out.</summary>
    public long Latest => _latest;

    /// <summary>Starts a load and returns its ticket.</summary>
    public long Begin() => ++_latest;

    /// <summary>Returns whether <paramref name="ticket"/> is the newest ticket.</summary>
    public bool IsCurrent(long ticket) => ticket == _latest;

    /// <summary>
    /// Runs one list load under the latest-wins gate: takes a ticket, sets the loading flag and clears the error, awaits
    /// <paramref name="body"/> (which returns early once <see cref="IsCurrent"/> is false for its ticket), maps a transport
    /// failure to <see cref="ScreenErrors.Network"/> and clears the loading flag, both only while the ticket is still the newest.
    /// </summary>
    public async Task RunAsync(Action<bool> setLoading, Action<string?> setError, Func<long, Task> body)
    {
        ArgumentNullException.ThrowIfNull(setLoading);
        ArgumentNullException.ThrowIfNull(setError);
        ArgumentNullException.ThrowIfNull(body);

        long ticket = this.Begin();
        setLoading(true);
        setError(null);
        try
        {
            await body(ticket).ConfigureAwait(false);
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex))
        {
            if (this.IsCurrent(ticket))
            {
                setError(ScreenErrors.Network);
            }
        }
        finally
        {
            if (this.IsCurrent(ticket))
            {
                setLoading(false);
            }
        }
    }
}

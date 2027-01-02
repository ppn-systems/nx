// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// The busy flag of one command: a second command cannot start while one is in flight, a failed request and a
/// failed status become an error key, and the flag is always released. Single-threaded use (WebAssembly); no locks.
/// </summary>
internal sealed class ScreenCommand
{
    /// <summary>Gets a value indicating whether a command is in flight.</summary>
    public bool IsBusy { get; private set; }

    /// <summary>Gets what the server answered to the last command, or null while none has been answered and after a failed request.</summary>
    public OpStatus? LastStatus { get; private set; }

    /// <summary>
    /// Sends one command. Returns <see langword="true"/> only when the server answered <see cref="OpStatus.Ok"/>.
    /// Cancellation of <paramref name="ct"/> propagates (see <see cref="ScreenErrors.IsTransport"/>).
    /// </summary>
    /// <param name="send">The client call returning its status.</param>
    /// <param name="setError">Receives <see langword="null"/> at the start, then the error key of a failure.</param>
    /// <param name="ct">The caller's token.</param>
    /// <param name="errorKey">Key of a failed status; defaults to <see cref="ScreenErrors.ForStatus"/>.</param>
    /// <param name="started">Called once the command is busy, before the request is sent.</param>
    public async Task<bool> RunAsync(
        Func<Task<OpStatus>> send,
        Action<string?> setError,
        CancellationToken ct,
        Func<OpStatus, string>? errorKey = null,
        Action? started = null)
    {
        if (this.IsBusy)
        {
            return false;
        }

        this.IsBusy = true;
        try
        {
            this.LastStatus = null;
            setError(null);
            started?.Invoke();
            OpStatus status = await send().ConfigureAwait(false);
            this.LastStatus = status;
            if (status == OpStatus.Ok)
            {
                return true;
            }

            setError((errorKey ?? ScreenErrors.ForStatus)(status));
            return false;
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            setError(ScreenErrors.ForException(ex));
            return false;
        }
        finally
        {
            this.IsBusy = false;
        }
    }
}

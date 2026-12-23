// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.Shell.Services.Storage;

/// <summary>
/// The time limit of one step of a transfer: a limit that <see cref="Restart"/> starts again whenever bytes move, and
/// an optional limit on the whole step that nothing restarts.
/// </summary>
internal sealed class TransferDeadline : IDisposable
{
    private readonly CancellationToken _caller;
    private readonly CancellationTokenSource _idle;
    private readonly CancellationTokenSource? _total;
    private readonly CancellationTokenSource _linked;

    private TransferDeadline(TimeProvider time, TimeSpan idle, TimeSpan? total, CancellationToken caller)
    {
        _caller = caller;
        _idle = new CancellationTokenSource(idle, time);
        _total = total is TimeSpan limit ? new CancellationTokenSource(limit, time) : null;
        _linked = CancellationTokenSource.CreateLinkedTokenSource(caller, _idle.Token, _total?.Token ?? CancellationToken.None);
    }

    /// <summary>Cancelled by the caller or by either limit.</summary>
    public CancellationToken Token => _linked.Token;

    private bool HasRunOut => !_caller.IsCancellationRequested && _linked.IsCancellationRequested;

    /// <summary>Starts the restartable limit again from now.</summary>
    public void Restart(TimeSpan idle) => _idle.CancelAfter(idle);

    /// <summary>Ends the restartable limit until the next <see cref="Restart"/>; the limit on the whole step stays.</summary>
    public void StopIdleLimit() => _idle.CancelAfter(Timeout.InfiniteTimeSpan);

    /// <summary>
    /// Runs <paramref name="step"/> under a new deadline. A step cut by a limit ends as a <see cref="TaskCanceledException"/>
    /// around a <see cref="TimeoutException"/>, the shape of an <see cref="HttpClient.Timeout"/>. A cancellation by the
    /// caller passes through unchanged.
    /// </summary>
    public static async Task<T> RunAsync<T>(
        TimeProvider time,
        TimeSpan idle,
        TimeSpan? total,
        Func<TransferDeadline, Task<T>> step,
        CancellationToken caller)
    {
        using TransferDeadline deadline = new(time, idle, total, caller);
        try
        {
            return await step(deadline).ConfigureAwait(false);
        }
        catch (Exception ex) when (deadline.HasRunOut && ex is OperationCanceledException or HttpRequestException or IOException)
        {
            throw new TaskCanceledException("The transfer made no progress in time.", new TimeoutException(ex.Message, ex));
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _linked.Dispose();
        _idle.Dispose();
        _total?.Dispose();
    }
}

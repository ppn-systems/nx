// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Nx.UI.ViewModels.Workspace;

/// <summary>
/// Runs a call that stores something on the server. A call that does not answer or throws counts as refused, so the
/// view model shows the saved value and says so, once, next to the control.
/// </summary>
internal static class SessionCallGuard
{
    [SuppressMessage("Design", "CA1031", Justification = "Every recoverable failure has the same answer on screen; it is still recorded.")]
    internal static async Task<T> RunAsync<T>(Func<Task<T>> call, T onFailure)
    {
        try
        {
            return await call().ConfigureAwait(true);
        }
        catch (Exception ex) when (IsFailure(ex))
        {
            Record(ex);
            return onFailure;
        }
    }

    /// <summary>
    /// Hands a handled exception to the client's fault boundary without a second notice: it reads discarded failed tasks,
    /// records defects and stays quiet about a lost connection.
    /// </summary>
    internal static void Record(Exception exception)
    {
        if (exception is not RefusedException)
        {
            _ = Task.FromException(exception);
        }
    }

    // A cancellation and a process that can no longer be trusted go on to the fault boundary; a timed-out request that
    // surfaces as a cancellation is a failure.
    internal static bool IsFailure(Exception exception)
        => exception switch
        {
            OperationCanceledException => exception.InnerException is TimeoutException or SocketException,
            OutOfMemoryException or StackOverflowException or AccessViolationException or SEHException => false,
            _ => true,
        };
}

/// <summary>The server refused something that has no status to return; an expected answer, not a defect.</summary>
internal sealed class RefusedException : Exception
{
    public RefusedException()
    {
    }

    public RefusedException(string message)
        : base(message)
    {
    }

    public RefusedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Net.Http;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Nalix.Abstractions.Exceptions;
using Nalix.SDK.Options;
using Nx.Contracts.Common;
using Nx.Socket.Connection;
using Nx.UI.Storage.LocalStore;

namespace Nx.Shell.Faults;

/// <summary>What an exception that nobody caught means for the member.</summary>
public enum FaultKind
{
    /// <summary>A cancellation, a call that sign-out overtook, or a rejection with its own notice; nothing is shown.</summary>
    Silent,

    /// <summary>The server did not answer or the connection is gone.</summary>
    Connection,

    /// <summary>The server refused the request: the member is not allowed to do this.</summary>
    NotAllowed,

    /// <summary>A defect of the client.</summary>
    Defect,

    /// <summary>The process cannot be trusted any more; it must end.</summary>
    Fatal,
}

/// <summary>Sorts unhandled exceptions into <see cref="FaultKind"/>.</summary>
public static class FaultClassifier
{
    private const int MaxDepth = 8;

    /// <summary>Returns the kind of <paramref name="exception"/>.</summary>
    public static FaultKind Classify(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return IsFatal(exception, 0) ? FaultKind.Fatal : ClassifyCore(exception, 0);
    }

    private static FaultKind ClassifyCore(Exception exception, int depth)
    {
        if (exception is AggregateException aggregate && depth < MaxDepth)
        {
            // The worst inner failure decides: a defect must not hide behind a timeout.
            FaultKind worst = FaultKind.Silent;
            foreach (Exception inner in aggregate.InnerExceptions)
            {
                FaultKind kind = ClassifyCore(inner, depth + 1);
                worst = kind > worst ? kind : worst;
            }

            return worst;
        }

        if (exception is RequestRejectedException)
        {
            // Rate limiting has its own banner; an overloaded server counts as not answering.
            OpStatus status = RequestRejectionMapper.ToStatus(exception);
            if (status == OpStatus.RateLimited)
            {
                return FaultKind.Silent;
            }

            if (status is OpStatus.Forbidden or OpStatus.Unauthorized)
            {
                return FaultKind.NotAllowed;
            }

            return status == OpStatus.Unavailable ? FaultKind.Connection : FaultKind.Defect;
        }

        return exception switch
        {
            TimeoutException or NetworkException or SocketException or WebSocketException => FaultKind.Connection,
            HttpRequestException { StatusCode: null } => FaultKind.Connection,
            IOException or HttpRequestException or TaskCanceledException
                when exception.InnerException is SocketException or TimeoutException => FaultKind.Connection,
            OperationCanceledException => FaultKind.Silent,
            ObjectDisposedException disposed when IsSessionObject(disposed.ObjectName) => FaultKind.Silent,
            _ => FaultKind.Defect,
        };
    }

    // Sign-out disposes the session and its local store while a command may still be running.
    private static bool IsSessionObject(string objectName)
        => objectName == typeof(SocketSession).FullName
            || objectName == typeof(SqliteLocalWorkspaceStore).FullName
            || objectName == nameof(SqliteLocalWorkspaceStore);

    private static bool IsFatal(Exception exception, int depth)
    {
        if (exception is OutOfMemoryException or StackOverflowException or AccessViolationException or SEHException)
        {
            return true;
        }

        if (depth >= MaxDepth)
        {
            return false;
        }

        if (exception is AggregateException aggregate)
        {
            foreach (Exception inner in aggregate.InnerExceptions)
            {
                if (IsFatal(inner, depth + 1))
                {
                    return true;
                }
            }

            return false;
        }

        return exception.InnerException is { } cause && IsFatal(cause, depth + 1);
    }
}

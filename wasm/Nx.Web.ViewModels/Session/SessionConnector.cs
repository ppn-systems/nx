// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common.Wire;
using Nx.Socket.Connection;
using Nx.Socket.Connection.Abstractions;
using Nx.Web.ViewModels.Abstractions;

namespace Nx.Web.ViewModels.Session;

/// <summary>Opens a socket session and negotiates the wire protocol version.</summary>
internal sealed class SessionConnector(ISocketSessionFactory factory, Action updateRequired)
{
    /// <summary>Connects and negotiates; on failure the session is disposed and the problem is returned.</summary>
    internal async Task<(ISocketSession? Session, SignInProblem Problem)> ConnectAsync(CancellationToken ct)
    {
        ISocketSession session = factory.Create();
        try
        {
            WireHelloOutcome hello = await session.ConnectAndNegotiateAsync(ct).ConfigureAwait(false);
            if (hello.IsOk)
            {
                return (session, SignInProblem.None);
            }

            await session.DisposeAsync().ConfigureAwait(false);
            if (hello.Status == WireHelloStatus.VersionMismatch)
            {
                updateRequired();
                return (null, SignInProblem.UpdateRequired);
            }

            return (null, SignInProblem.Unreachable);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            await session.DisposeAsync().ConfigureAwait(false);
            throw;
        }
        catch (Exception ex) when (SessionTransport.IsUnanswered(ex, ct))
        {
            await session.DisposeAsync().ConfigureAwait(false);
            return (null, SignInProblem.Unreachable);
        }
    }
}

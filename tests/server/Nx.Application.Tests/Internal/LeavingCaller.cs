// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using System.Threading;

namespace Nx.Application.Tests.Internal;

/// <summary>
/// A caller who stops waiting the moment the store has taken the write. Every port bound to it refuses a cancelled token,
/// as a database or a socket would, so a step that still carries the caller's token does not happen.
/// </summary>
internal sealed class LeavingCaller : IDisposable
{
    private readonly CancellationTokenSource _source = new();
    private readonly List<string> _reached = [];

    /// <summary>The token of the request.</summary>
    public CancellationToken Token => _source.Token;

    /// <summary>Whether the write that makes the caller leave was made.</summary>
    public bool Left => _source.IsCancellationRequested;

    /// <summary>The names of the calls that went through on any bound port.</summary>
    public IReadOnlyList<string> Reached => _reached;

    /// <summary>Binds a port; with <paramref name="leavesAfter"/>, that call is the write after which the caller leaves.</summary>
    public T Bind<T>(T inner, string? leavesAfter = null)
        where T : class
    {
        T port = DispatchProxy.Create<T, BoundPort>();
        BoundPort bound = (BoundPort)(object)port;
        bound.Caller = this;
        bound.Inner = inner;
        bound.LeavesAfter = leavesAfter;
        return port;
    }

    public void Dispose() => _source.Dispose();

    /// <summary>The proxy behind <see cref="Bind{T}"/>.</summary>
    [SuppressMessage("Performance", "CA1812:Avoid uninstantiated internal classes", Justification = "DispatchProxy creates it.")]
    public class BoundPort : DispatchProxy
    {
        internal LeavingCaller Caller { get; set; } = null!;

        internal object Inner { get; set; } = null!;

        internal string? LeavesAfter { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            ArgumentNullException.ThrowIfNull(targetMethod);
            if (args is not null && args.OfType<CancellationToken>().Any(static token => token.IsCancellationRequested))
            {
                throw new OperationCanceledException();
            }

            object? result = targetMethod.Invoke(this.Inner, args);
            this.Caller._reached.Add(targetMethod.Name);
            if (targetMethod.Name == this.LeavesAfter)
            {
                this.Caller._source.Cancel();
            }

            return result;
        }
    }
}

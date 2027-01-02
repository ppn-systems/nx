// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Domain.Identifiers;
using Nx.Satellites.Runtime.Internal;

namespace Nx.Satellites.Runtime;

/// <summary>
/// Tracked per-account background pump. A signal never waits for a pass, so the notification listener and the sweep return at
/// once; exactly one pump runs per account, which keeps per-account order. Signals are routing hints only: a burst coalesces
/// into at most one follow-up pass.
/// </summary>
public sealed class AccountPassPump
{
    private readonly Func<OrganizationId, Guid, CancellationToken, Task> _pass;
    private readonly Action<Guid, Exception> _onFault;
    private readonly ConcurrentDictionary<Guid, Pump> _pumps = new();

    /// <summary>Creates a pump.</summary>
    /// <param name="pass">One pass for an account.</param>
    /// <param name="onFault">Called with the account id and the exception when a pass throws (other than on shutdown).</param>
    public AccountPassPump(Func<OrganizationId, Guid, CancellationToken, Task> pass, Action<Guid, Exception> onFault)
    {
        ArgumentNullException.ThrowIfNull(pass);
        ArgumentNullException.ThrowIfNull(onFault);
        _pass = pass;
        _onFault = onFault;
    }

    /// <summary>A pump of the outbound passes of a connector: a failed pass is logged and later signals still run.</summary>
    /// <param name="pass">One delivery pass for an account.</param>
    /// <param name="logger">The connector's logger.</param>
    public static AccountPassPump Outbound(Func<OrganizationId, Guid, CancellationToken, Task> pass, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        return new AccountPassPump(pass, (accountId, ex) => logger.OutboundPumpFailed(accountId, ex.GetType().Name));
    }

    /// <summary>Asks the account's pump to run a pass. Never awaits and never throws.</summary>
    public void Signal(OrganizationId organizationId, Guid accountId, CancellationToken shutdown)
    {
        while (true)
        {
            Pump pump = _pumps.GetOrAdd(accountId, static (_, s) => new Pump(s), organizationId);
            lock (pump.Gate)
            {
                if (pump.Retired)
                {
                    // The pump finished between the lookup and the lock; take a fresh one.
                    continue;
                }

                pump.Dirty = true;
                if (pump.Running)
                {
                    return;
                }

                pump.Running = true;
                pump.Task = Task.Run(() => this.PumpAsync(accountId, pump, shutdown), CancellationToken.None);
                return;
            }
        }
    }

    /// <summary>Completes when no pump is running.</summary>
    public async Task WhenIdleAsync()
    {
        while (true)
        {
            Task[] running = [.. _pumps.Values.Select(static p => p.Task).Where(static t => t is not null)!];
            if (running.Length == 0)
            {
                return;
            }

            await Task.WhenAll(running).ConfigureAwait(false);
        }
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Fault barrier: a failing pass must not stop later signals or go unobserved.")]
    private async Task PumpAsync(Guid accountId, Pump pump, CancellationToken shutdown)
    {
        while (true)
        {
            lock (pump.Gate)
            {
                if (!pump.Dirty || shutdown.IsCancellationRequested)
                {
                    pump.Running = false;
                    pump.Retired = true;
                    _ = _pumps.TryRemove(new KeyValuePair<Guid, Pump>(accountId, pump));
                    return;
                }

                pump.Dirty = false;
            }

            try
            {
                await _pass(pump.OrganizationId, accountId, shutdown).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (shutdown.IsCancellationRequested)
            {
                // Shutdown: the pass already released what it had not started.
            }
            catch (Exception ex)
            {
                _onFault(accountId, ex);
            }
        }
    }

    private sealed class Pump
    {
        public Pump(OrganizationId organizationId) => this.OrganizationId = organizationId;

        public OrganizationId OrganizationId { get; }

        public object Gate { get; } = new();

        public bool Dirty { get; set; }

        public bool Running { get; set; }

        public bool Retired { get; set; }

        public Task? Task { get; set; }
    }
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Connector.Messenger.Internal;
using Nx.Domain.Identifiers;

namespace Nx.Connector.Messenger.Outbound;

/// <summary>
/// Tracked per-account background queue for outbound delivery. A signal never waits for a send, so the
/// notification listener and the sweep return at once; exactly one pump runs per account, which keeps
/// per-account order. Signals are routing hints only: a burst coalesces into at most one follow-up pass.
/// </summary>
internal sealed class MessengerOutboundDispatcher
{
    private readonly MessengerOutboundSender _sender;
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<Guid, Pump> _pumps = new();

    public MessengerOutboundDispatcher(MessengerOutboundSender sender, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(sender);
        ArgumentNullException.ThrowIfNull(logger);
        _sender = sender;
        _logger = logger;
    }

    /// <summary>Asks the account's pump to run a pass. Never awaits and never throws.</summary>
    public void Signal(OrganizationId organizationId, Guid channelAccountId, CancellationToken shutdown)
    {
        while (true)
        {
            Pump pump = _pumps.GetOrAdd(channelAccountId, static (_, organization) => new Pump(organization), organizationId);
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
                pump.Task = Task.Run(() => this.PumpAsync(channelAccountId, pump, shutdown), CancellationToken.None);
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
    private async Task PumpAsync(Guid channelAccountId, Pump pump, CancellationToken shutdown)
    {
        while (true)
        {
            lock (pump.Gate)
            {
                if (!pump.Dirty || shutdown.IsCancellationRequested)
                {
                    pump.Running = false;
                    pump.Retired = true;
                    _ = _pumps.TryRemove(new KeyValuePair<Guid, Pump>(channelAccountId, pump));
                    return;
                }

                pump.Dirty = false;
            }

            try
            {
                await _sender.ProcessAccountAsync(pump.OrganizationId, channelAccountId, shutdown).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (shutdown.IsCancellationRequested)
            {
                // Shutdown: the sender already released never-started jobs.
            }
            catch (Exception ex)
            {
                _logger.OutboundPumpFailed(channelAccountId, ex.GetType().Name);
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

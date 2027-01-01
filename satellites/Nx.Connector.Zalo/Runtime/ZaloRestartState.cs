// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using Nx.Domain.Omnichannel.Accounts;

namespace Nx.Connector.Zalo.Runtime;

/// <summary>
/// What one account keeps between two runtime objects: how long to wait before the next automatic login (many
/// logins in a short time risk a ban), how long the next connection may receive nothing, and a terminal status that is
/// not stored yet. It lives as long as the process.
/// </summary>
/// <remarks>
/// The library cuts a connection that receives nothing within the silence timeout and logs in again, which records no
/// fault. A healthy account that Zalo stopped answering would be cut again and again, so every loss of a connection that
/// lasted no longer than <see cref="HealthySilenceRun"/> doubles the timeout, and only a longer one sets it back. A
/// message that arrives now and then on a quiet account makes a connection last longer, not healthy: it must not set the
/// timeout back. <see cref="MaxSilenceTimeout"/> still finds a path that is really dead.
/// </remarks>
internal sealed class ZaloRestartState
{
    public static readonly TimeSpan FirstDelay = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan MaxDelay = TimeSpan.FromMinutes(30);

    /// <summary>A listener that ran this long was healthy: the next fault starts at <see cref="FirstDelay"/> again.</summary>
    public static readonly TimeSpan StableRun = TimeSpan.FromMinutes(10);

    /// <summary>The silence timeout of a first connection, the library's own default.</summary>
    public static readonly TimeSpan FirstSilenceTimeout = TimeSpan.FromMinutes(3);

    public static readonly TimeSpan MaxSilenceTimeout = TimeSpan.FromMinutes(30);

    /// <summary>A connection that lasted longer than this sets the silence timeout back to <see cref="FirstSilenceTimeout"/>.</summary>
    public static readonly TimeSpan HealthySilenceRun = TimeSpan.FromHours(2);

    private TimeSpan _delay;

    // The listener thread, the runtime task and the registry all reach the two fields below.
    private readonly Lock _silenceGate = new();
    private TimeSpan _silenceTimeout = FirstSilenceTimeout;
    private EgressProxyBinding? _silenceProxy;

    /// <summary>How long the next connection may receive nothing.</summary>
    public TimeSpan SilenceTimeout
    {
        get
        {
            lock (_silenceGate)
            {
                return _silenceTimeout;
            }
        }
    }

    /// <summary>An established connection was lost after <paramref name="lasted"/>; returns the timeout of the next one.</summary>
    public TimeSpan RecordLoss(TimeSpan lasted)
    {
        lock (_silenceGate)
        {
            TimeSpan next = lasted <= HealthySilenceRun ? _silenceTimeout * 2 : FirstSilenceTimeout;
            return _silenceTimeout = next > MaxSilenceTimeout ? MaxSilenceTimeout : next;
        }
    }

    /// <summary>A run is about to connect: a changed proxy is another path, whose silence says nothing about the last.</summary>
    public void ConnectingThrough(EgressProxyBinding binding)
    {
        lock (_silenceGate)
        {
            if (_silenceProxy is { } last && last != binding)
            {
                _silenceTimeout = FirstSilenceTimeout;
            }

            _silenceProxy = binding;
        }
    }

    /// <summary>No automatic start happens before this instant.</summary>
    public DateTimeOffset NotBefore { get; private set; }

    /// <summary>Set when only a new QR login can help; cleared once the account state is stored.</summary>
    public string? TerminalReason { get; set; }

    /// <summary>The proxy assignment the last run connected with.</summary>
    public EgressProxyBinding? Proxy { get; set; }

    /// <summary>A changed proxy is a new way to connect, not a repeat of the fault: its first try does not wait.</summary>
    public void ClearDelayOnProxyChange(EgressProxyBinding current)
    {
        if (this.Proxy is { } last && last != current)
        {
            _delay = default;
            this.NotBefore = default;
            this.Proxy = current;
        }
    }

    /// <summary>The next runtime fetches history to close the gap of the fault.</summary>
    public bool Backfill { get; set; }

    public void RecordFault(DateTimeOffset now, TimeSpan listened)
    {
        TimeSpan next = _delay == TimeSpan.Zero || listened >= StableRun ? FirstDelay : _delay * 2;
        _delay = next > MaxDelay ? MaxDelay : next;
        this.NotBefore = now + _delay;
    }

    /// <summary>A person asked for a start: no wait, and an older terminal status no longer counts.</summary>
    public void AllowNow()
    {
        this.NotBefore = default;
        this.TerminalReason = null;
        lock (_silenceGate)
        {
            _silenceTimeout = FirstSilenceTimeout;
        }
    }
}

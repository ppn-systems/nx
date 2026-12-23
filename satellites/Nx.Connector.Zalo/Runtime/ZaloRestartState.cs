// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Domain.Omnichannel;

namespace Nx.Connector.Zalo.Runtime;

/// <summary>
/// What one account keeps between two runtime objects: how long to wait before the next automatic login (many
/// logins in a short time risk a ban), and a terminal status that is not stored yet. It lives as long as the process.
/// </summary>
internal sealed class ZaloRestartState
{
    public static readonly TimeSpan FirstDelay = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan MaxDelay = TimeSpan.FromMinutes(30);

    /// <summary>A listener that ran this long was healthy: the next fault starts at <see cref="FirstDelay"/> again.</summary>
    public static readonly TimeSpan StableRun = TimeSpan.FromMinutes(10);

    private TimeSpan _delay;

    /// <summary>No automatic start happens before this instant.</summary>
    public DateTimeOffset NotBefore { get; private set; }

    /// <summary>Set when only a new QR login can help; cleared once the account state is stored.</summary>
    public string? TerminalReason { get; set; }

    /// <summary>The proxy assignment the last run connected with.</summary>
    public EgressProxyBinding? Proxy { get; set; }

    /// <summary>A changed proxy is a new way to connect, not a repeat of the fault: its first try does not wait.</summary>
    public void ProxyChangedTo(EgressProxyBinding current)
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
    }
}

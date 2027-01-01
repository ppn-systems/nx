// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Omnichannel.Commands;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Connector.Zalo.Proxies;

namespace Nx.Connector.Zalo.Commands;

/// <summary>Runs the check of an egress proxy. The outcome is stored on the proxy, not in the command result.</summary>
internal sealed class ZaloProxyCheckCommandHandler
{
    private readonly ZaloProxyFactory? _proxies;
    private readonly ZaloCommandResultWriter _results;

    public ZaloProxyCheckCommandHandler(ZaloProxyFactory? proxies, ZaloCommandResultWriter results)
    {
        ArgumentNullException.ThrowIfNull(results);
        _proxies = proxies;
        _results = results;
    }

    public async Task RunAsync(ConnectorCommandRecord command, CancellationToken ct)
    {
        // A request that cannot be read names no proxy, so there is nothing to check and nothing is contacted.
        bool checkedProxy = _proxies is not null
            && ZaloCommandPayload.TryRead(command.PayloadJson, ConnectorCommandJsonContext.Default.EgressProxyCommandRequest)?.ProxyId is { } proxyId
            && await _proxies.CheckAsync(command.OrganizationId, proxyId, ct).ConfigureAwait(false);
        await _results.FinishAsync(
            command,
            checkedProxy ? ConnectorCommandState.Succeeded : ConnectorCommandState.Failed,
            checkedProxy ? ConnectorCommandResultPayload.Of(ConnectorCommandStatuses.Checked) : ConnectorCommandResultPayload.Failed(ConnectorCommandReasons.ProxyNotFound)).ConfigureAwait(false);
    }
}

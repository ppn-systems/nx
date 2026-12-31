// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Nx.Connector.Zalo.Runtime;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Infrastructure.Omnichannel;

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

    /// <summary>The proxy a command names; <see langword="null"/> when it names none.</summary>
    /// <exception cref="ZaloProxyUnavailableException">The stored request cannot be read, so it is not known to name none.</exception>
    public static Guid? ReadProxyId(string? resultJson)
    {
        if (string.IsNullOrEmpty(resultJson))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize(resultJson, OmnichannelPayloadJsonContext.Default.EgressProxyCommandRequest)?.ProxyId;
        }
        catch (JsonException)
        {
            throw new ZaloProxyUnavailableException();
        }
    }

    public async Task RunAsync(ConnectorCommandRecord command, CancellationToken ct)
    {
        bool checkedProxy = _proxies is not null
            && ReadProxyId(command.ResultJson) is { } proxyId
            && await _proxies.CheckAsync(command.OrganizationId, proxyId, ct).ConfigureAwait(false);
        await _results.FinishAsync(
            command,
            checkedProxy ? ConnectorCommandState.Succeeded : ConnectorCommandState.Failed,
            new ConnectorCommandResultPayload(checkedProxy ? "checked" : "failed", null, 0, null, null, checkedProxy ? null : "proxy_not_found")).ConfigureAwait(false);
    }
}

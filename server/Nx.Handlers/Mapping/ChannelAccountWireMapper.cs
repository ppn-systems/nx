// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Proxies;
using Nx.Domain.Omnichannel.Accounts;

namespace Nx.Handlers.Mapping;

/// <summary>
/// Maps channel accounts and egress proxies to the wire. Session material, external account uids and proxy
/// credentials are never copied onto a wire type; the host and port of a proxy are.
/// </summary>
internal static class ChannelAccountWireMapper
{
    public static ChannelAccountWire ToWire(ChannelAccountRecord account)
    {
        ArgumentNullException.ThrowIfNull(account);
        return new ChannelAccountWire
        {
            ChannelAccountId = account.Id,
            Kind = account.Kind,
            DisplayName = account.DisplayName,
            State = account.State,
            StateReason = account.StateReason,
            LastConnectedAtUnixMs = account.LastConnectedAt?.ToUnixTimeMilliseconds() ?? 0,
            ManagerMemberId = account.ManagerMemberId?.Value ?? Guid.Empty,
            EgressProxyId = account.EgressProxyId ?? Guid.Empty,
            DownSinceUnixMs = (account.UnservedSince ?? account.DownSince)?.ToUnixTimeMilliseconds() ?? 0,
            IsUnserved = account.UnservedSince is not null,
        };
    }

    public static ChannelAccountWire[] ToWire(IReadOnlyList<ChannelAccountRecord> accounts)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ChannelAccountWire[] result = new ChannelAccountWire[accounts.Count];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = ToWire(accounts[i]);
        }

        return result;
    }

    public static EgressProxyWire[] ToWire(IReadOnlyList<EgressProxyUsage> proxies)
    {
        ArgumentNullException.ThrowIfNull(proxies);
        EgressProxyWire[] result = new EgressProxyWire[proxies.Count];
        for (int i = 0; i < result.Length; i++)
        {
            EgressProxyRecord proxy = proxies[i].Proxy;
            result[i] = new EgressProxyWire
            {
                ProxyId = proxy.Id,
                Name = proxy.Name,
                Kind = proxy.Kind,
                Host = proxy.Host,
                Port = proxy.Port,
                HasCredentials = proxy.EncryptedCredentials is not null,
                LastCheckedAtUnixMs = proxy.CheckedAt?.ToUnixTimeMilliseconds() ?? 0,
                LastCheckOutcome = proxy.CheckOutcome,
                AccountCount = proxies[i].AccountCount,
            };
        }

        return result;
    }
}

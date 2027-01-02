// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Net;
using Zalo.Net;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Runtime;

/// <summary>Creates Zalo.Net clients; replaced by a fake in tests.</summary>
internal interface IZaloClientFactory
{
    IZaloClient Create(IWebProxy? proxy);

    /// <summary>
    /// Sets how long a connection of <paramref name="client"/> may receive nothing before the library counts it as lost.
    /// It applies to the listeners the library starts afterwards.
    /// </summary>
    void LimitSilence(IZaloClient client, TimeSpan timeout);
}

internal sealed class ZaloClientFactory : IZaloClientFactory
{
    public IZaloClient Create(IWebProxy? proxy) => new ZaloWebClient(proxy)
    {
        PrivacyOptions = new ZaloPrivacyOptions(BlockTyping: false, BlockDelivered: false, BlockSeen: true),
    };

    public void LimitSilence(IZaloClient client, TimeSpan timeout) => ((ZaloWebClient)client).SilenceTimeout = timeout;
}

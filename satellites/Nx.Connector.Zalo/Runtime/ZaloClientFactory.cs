// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Zalo.Net;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Runtime;

/// <summary>Creates Zalo.Net clients; replaced by a fake in tests.</summary>
internal interface IZaloClientFactory
{
    IZaloClient Create(IWebProxy? proxy);
}

/// <summary>Static Zalo.Net operations (session login, text send) behind a fakeable seam.</summary>
internal interface IZaloSessionApi
{
    Task<ZaloSession> LoginWithSessionAsync(ZaloSessionMaterial material, IWebProxy? proxy, CancellationToken ct);

    Task<ZaloSendResult> SendTextAsync(ZaloSession session, string threadId, string text, CancellationToken ct);
}

internal sealed class ZaloClientFactory : IZaloClientFactory
{
    public IZaloClient Create(IWebProxy? proxy) => new ZaloWebClient(proxy);
}

internal sealed class ZaloSessionApi : IZaloSessionApi
{
    public Task<ZaloSession> LoginWithSessionAsync(ZaloSessionMaterial material, IWebProxy? proxy, CancellationToken ct)
        => ZaloWebClient.LoginWithSessionAsync(material, ct, proxy);

    public Task<ZaloSendResult> SendTextAsync(ZaloSession session, string threadId, string text, CancellationToken ct)
        => ZaloWebClient.SendTextAsync(session, threadId, ZaloThreadType.User, text, ct);
}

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

    Task<ZaloSendResult> SendImageAsync(ZaloSession session, string threadId, byte[] bytes, string fileName, string? caption, CancellationToken ct);

    Task<ZaloUserProfile> GetUserProfileAsync(ZaloSession session, string userId, CancellationToken ct);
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

    public Task<ZaloSendResult> SendImageAsync(ZaloSession session, string threadId, byte[] bytes, string fileName, string? caption, CancellationToken ct)
        => ZaloWebClient.SendAttachmentAsync(session, threadId, ZaloThreadType.User, bytes, fileName, caption, ct);

    public Task<ZaloUserProfile> GetUserProfileAsync(ZaloSession session, string userId, CancellationToken ct)
        => ZaloWebClient.GetUserInfoAsync(session, userId, ct);
}

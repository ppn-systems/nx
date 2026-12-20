// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nx.Contracts.Common;
using Nx.Socket.Abstractions;
using Nx.Socket.Session;
using Nx.Web.ViewModels.Abstractions;
using Nx.Web.ViewModels.Configuration;

namespace Nx.Web.Services;

/// <summary>
/// Creates pinned-key sessions. The portal never probes (no TOFU): the key comes from configuration.
/// </summary>
internal sealed class SocketSessionFactory(ServerOptions server, BuildInfo build) : ISocketSessionFactory
{
    public ISocketSession Create()
        => new SocketSession(new SocketSessionOptions
        {
            WebSocketUri = server.GetWebSocketUri(),
            ServerPublicKeyHex = server.PublicKeyHex.Trim(),
            AllowTofuProbe = false,
            Platform = ClientPlatform.Web,
            Build = build.Id,
        });
}

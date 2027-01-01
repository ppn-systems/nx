// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Common;
using Nx.Socket.Connection;
using Nx.Socket.Connection.Abstractions;
using Nx.Web.ViewModels.Abstractions;
using Nx.Web.ViewModels.Configuration;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.Services;

/// <summary>
/// Creates pinned-key sessions. The key is <see cref="ServerTrust.EffectiveKeyHex"/> (configured, or confirmed by the
/// user); a real connection never runs a TOFU probe.
/// </summary>
internal sealed class SocketSessionFactory(ServerSelection selection, ServerTrust trust, BuildInfo build) : ISocketSessionFactory
{
    public ISocketSession Create()
    {
        if (trust.EffectiveKeyHex.Length == 0)
        {
            throw new InvalidOperationException("The server key is not trusted yet.");
        }

        return new SocketSession(new SocketSessionOptions
        {
            WebSocketUri = selection.WebSocketUri,
            ServerPublicKeyHex = trust.EffectiveKeyHex,
            AllowTofuProbe = false,
            Platform = ClientPlatform.Web,
            Build = build.Id,
        });
    }
}

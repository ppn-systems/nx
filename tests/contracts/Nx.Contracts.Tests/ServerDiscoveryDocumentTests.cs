// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Text.Json;
using Nx.Contracts.Common;
using Nx.Contracts.Common.Discovery;
using Xunit;

namespace Nx.Contracts.Tests;

public sealed class ServerDiscoveryDocumentTests
{
    [Fact]
    public void ServerDiscoveryDocument_RoundTrip_UsesCamelCaseAndPreservesFields()
    {
        Guid serverId = Guid.NewGuid();
        string keyHex = new('a', 64);

        ServerDiscoveryDocument doc = new()
        {
            ServerId = serverId,
            ServerName = "Nx Demo",
            LogoUrl = "https://cdn.example.com/logo.png",
            WireProtocolVersion = WireProtocol.Version,
            WebSocketUrl = "wss://chat.example.com/ws/",
            ServerPublicKeyHex = keyHex,
            AuthProviders = ["google", "entra"],
            ActivationToken = "act-proof-v1",
        };

        string json = JsonSerializer.Serialize(doc, ServerDiscoveryJsonContext.Default.ServerDiscoveryDocument);
        Assert.Contains("\"serverName\":\"Nx Demo\"", json, StringComparison.Ordinal);
        Assert.Contains("\"activationToken\":\"act-proof-v1\"", json, StringComparison.Ordinal);
        Assert.Contains("\"webSocketUrl\":\"wss://chat.example.com/ws/\"", json, StringComparison.Ordinal);
        Assert.Contains("\"wireProtocolVersion\":1", json, StringComparison.Ordinal);

        ServerDiscoveryDocument? copy = JsonSerializer.Deserialize(json, ServerDiscoveryJsonContext.Default.ServerDiscoveryDocument);
        Assert.NotNull(copy);
        Assert.Equal(serverId, copy.ServerId);
        Assert.Equal("Nx Demo", copy.ServerName);
        Assert.Equal("https://cdn.example.com/logo.png", copy.LogoUrl);
        Assert.Equal(WireProtocol.Version, copy.WireProtocolVersion);
        Assert.Equal("wss://chat.example.com/ws/", copy.WebSocketUrl);
        Assert.Equal(keyHex, copy.ServerPublicKeyHex);
        Assert.Equal(["google", "entra"], copy.AuthProviders);
        Assert.Equal("act-proof-v1", copy.ActivationToken);
    }
}

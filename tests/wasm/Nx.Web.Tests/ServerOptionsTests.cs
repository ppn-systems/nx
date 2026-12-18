// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nx.Web.ViewModels.Configuration;
using Xunit;

namespace Nx.Web.Tests;

public sealed class ServerOptionsTests
{
    private static readonly string s_key = new('a', 64);

    [Fact]
    public void Validate_EmptyPublicKey_IsInvalid()
    {
        ServerOptions options = new() { WebSocketUrl = "wss://nx.example.com/ws/", PublicKeyHex = string.Empty };

        Assert.Equal(ServerConfigStatus.InvalidPublicKey, options.Validate("admin.example.com"));
    }

    [Fact]
    public void Validate_MalformedPublicKey_IsInvalid()
    {
        ServerOptions options = new() { WebSocketUrl = "wss://nx.example.com/ws/", PublicKeyHex = new string('z', 64) };

        Assert.Equal(ServerConfigStatus.InvalidPublicKey, options.Validate("admin.example.com"));
    }

    [Fact]
    public void Validate_WsOnNonLocalhostPage_IsInvalid()
    {
        ServerOptions options = new() { WebSocketUrl = "ws://nx.example.com/ws/", PublicKeyHex = s_key };

        Assert.Equal(ServerConfigStatus.InsecureTransport, options.Validate("admin.example.com"));
    }

    [Fact]
    public void Validate_WsOnLocalhostPage_IsValid()
    {
        ServerOptions options = new() { WebSocketUrl = "ws://localhost:57300/ws/", PublicKeyHex = s_key };

        Assert.Equal(ServerConfigStatus.Valid, options.Validate("localhost"));
        Assert.Equal(ServerConfigStatus.Valid, options.Validate("127.0.0.1"));
    }

    [Fact]
    public void Validate_WssWithPinnedKey_IsValid()
    {
        ServerOptions options = new() { WebSocketUrl = "wss://nx.example.com/ws/", PublicKeyHex = s_key };

        Assert.Equal(ServerConfigStatus.Valid, options.Validate("admin.example.com"));
    }

    [Fact]
    public void Validate_UnavailableConfig_IsReportedBeforeAnythingElse()
    {
        ServerOptions options = new() { Unavailable = true };

        Assert.Equal(ServerConfigStatus.Unavailable, options.Validate("admin.example.com"));
    }

    [Fact]
    public void Validate_MissingUrl_IsInvalid()
    {
        ServerOptions options = new() { PublicKeyHex = s_key };

        Assert.Equal(ServerConfigStatus.InvalidUrl, options.Validate("localhost"));
    }
}

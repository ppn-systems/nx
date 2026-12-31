// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Web.ViewModels.Configuration;
using Xunit;

namespace Nx.Web.Tests.Session;

public sealed class ServerOptionsTests
{
    private static readonly string s_key = new('a', 64);

    [Fact]
    public void Validate_EmptyPublicKey_IsValid()
    {
        ServerOptions options = new() { WebSocketUrl = "wss://nx.example.com/ws/", PublicKeyHex = string.Empty };

        Assert.Equal(ServerConfigStatus.Valid, options.Validate("admin.example.com"));
        Assert.Equal(ServerConfigStatus.Valid, new ServerOptions { WebSocketUrl = "wss://nx.example.com/ws/", PublicKeyHex = "   " }.Validate("admin.example.com"));
    }

    [Theory]
    [InlineData("zzzz")]
    [InlineData("abc")]
    public void Validate_MalformedKey_StillInvalid(string key)
    {
        ServerOptions options = new() { WebSocketUrl = "wss://nx.example.com/ws/", PublicKeyHex = key };

        Assert.Equal(ServerConfigStatus.InvalidPublicKey, options.Validate("admin.example.com"));
    }

    [Fact]
    public void HasConfiguredKey_TrueOnlyForWellFormedKey()
    {
        Assert.True(new ServerOptions { PublicKeyHex = s_key }.HasConfiguredKey);
        Assert.True(new ServerOptions { PublicKeyHex = " " + s_key + " " }.HasConfiguredKey);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("zz")]
    public void HasConfiguredKey_FalseForEmptyOrMalformed(string key)
        => Assert.False(new ServerOptions { PublicKeyHex = key }.HasConfiguredKey);

    [Fact]
    public void Validate_MalformedPublicKey_IsInvalid()
    {
        ServerOptions options = new() { WebSocketUrl = "wss://nx.example.com/ws/", PublicKeyHex = new string('z', 64) };

        Assert.Equal(ServerConfigStatus.InvalidPublicKey, options.Validate("admin.example.com"));
    }

    [Fact]
    public void Validate_WsLoopbackOnNonLocalhostPage_IsInsecure()
    {
        ServerOptions options = new() { WebSocketUrl = "ws://localhost:57300/ws/", PublicKeyHex = s_key };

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
        ServerOptions options = new() { IsUnavailable = true };

        Assert.Equal(ServerConfigStatus.Unavailable, options.Validate("admin.example.com"));
    }

    [Fact]
    public void Validate_MissingUrl_IsNoDefaultServer()
    {
        ServerOptions options = new() { PublicKeyHex = s_key };

        Assert.Equal(ServerConfigStatus.NoDefaultServer, options.Validate("localhost"));
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("   ", "")]
    [InlineData("", "   ")]
    public void Validate_EmptyOrWhitespaceUrl_IsNoDefaultServer(string url, string key)
    {
        ServerOptions options = new() { WebSocketUrl = url, PublicKeyHex = key };

        Assert.Equal(ServerConfigStatus.NoDefaultServer, options.Validate("admin.example.com"));
    }

    [Fact]
    public void Validate_EmptyUrlWithMalformedKey_IsInvalidPublicKey()
    {
        ServerOptions options = new() { WebSocketUrl = string.Empty, PublicKeyHex = "zz" };

        Assert.Equal(ServerConfigStatus.InvalidPublicKey, options.Validate("admin.example.com"));
    }

    [Theory]
    [InlineData("ws://nx.example.com/ws/")]
    [InlineData("ftp://nx.example.com/ws/")]
    public void Validate_MalformedNonEmptyUrl_StillInvalidUrl(string url)
    {
        ServerOptions options = new() { WebSocketUrl = url };

        Assert.Equal(ServerConfigStatus.InvalidUrl, options.Validate("admin.example.com"));
    }

    [Fact]
    public void Validate_UrlRejectedByNormalizer_IsInvalidUrl()
    {
        ServerOptions options = new() { WebSocketUrl = "ws://chat.example.com/ws/", PublicKeyHex = s_key };

        Assert.Equal(ServerConfigStatus.InvalidUrl, options.Validate("localhost"));
    }

    [Fact]
    public void ConfiguredHostKey_IsNormalisedHostAndPort()
    {
        ServerOptions options = new() { WebSocketUrl = "wss://NX.Example.com/ws/" };

        Assert.Equal("nx.example.com:443", options.ConfiguredHostKey);
    }

    [Fact]
    public void ConfiguredHostKey_IsEmptyWhenUrlDoesNotNormalise()
    {
        ServerOptions options = new() { WebSocketUrl = "ftp://nx.example.com" };

        Assert.Equal(string.Empty, options.ConfiguredHostKey);
    }
}

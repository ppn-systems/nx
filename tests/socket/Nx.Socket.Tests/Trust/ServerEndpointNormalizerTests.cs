// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Socket.Trust;
using Xunit;

namespace Nx.Socket.Tests.Trust;

public sealed class ServerEndpointNormalizerTests
{
    [Theory]
    [InlineData("chat.example.com", "wss://chat.example.com/ws/", "chat.example.com:443")]
    [InlineData("chat.congty.vn/", "wss://chat.congty.vn/ws/", "chat.congty.vn:443")]
    [InlineData("https://chat.example.com", "wss://chat.example.com/ws/", "chat.example.com:443")]
    [InlineData("wss://CHAT.EXAMPLE.COM:8443/custom", "wss://chat.example.com:8443/custom/", "chat.example.com:8443")]
    [InlineData("localhost", "ws://localhost:57300/ws/", "localhost:57300")]
    [InlineData("localhost:57300", "ws://localhost:57300/ws/", "localhost:57300")]
    [InlineData("dev.localhost", "ws://dev.localhost:57300/ws/", "dev.localhost:57300")]
    [InlineData("127.0.0.1", "ws://127.0.0.1:57300/ws/", "127.0.0.1:57300")]
    [InlineData("::1", "ws://[::1]:57300/ws/", "[::1]:57300")]
    [InlineData("[::1]", "ws://[::1]:57300/ws/", "[::1]:57300")]
    [InlineData("0.0.0.0:57300", "ws://127.0.0.1:57300/ws/", "127.0.0.1:57300")]
    [InlineData("http://localhost:57300", "ws://localhost:57300/ws/", "localhost:57300")]
    [InlineData("localhost:80", "ws://localhost/ws/", "localhost:80")]
    [InlineData("localhost:5000", "ws://localhost:5000/ws/", "localhost:5000")]
    [InlineData("http://127.0.0.1:7100/ws/", "ws://127.0.0.1:7100/ws/", "127.0.0.1:7100")]
    [InlineData("ws://[::1]:7100", "ws://[::1]:7100/ws/", "[::1]:7100")]
    public void TryNormalize_ValidInputs_ProducesExpectedUriAndHostKey(
        string raw,
        string expectedUri,
        string expectedHostKey)
    {
        bool ok = ServerEndpointNormalizer.TryNormalize(raw, out NormalizedServerEndpoint endpoint);

        Assert.True(ok);
        Assert.Equal(expectedUri, endpoint.WebSocketUri.ToString());
        Assert.Equal(expectedHostKey, endpoint.HostKey);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("ws://chat.example.com:8080/ws/")]
    [InlineData("http://chat.example.com")]
    [InlineData("ftp://chat.example.com")]
    public void TryNormalize_InvalidOrInsecureRemoteInputs_ReturnsFalse(string? raw)
    {
        bool ok = ServerEndpointNormalizer.TryNormalize(raw, out _);

        Assert.False(ok);
    }
}

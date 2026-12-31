// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading.Tasks;
using Nx.Socket.Trust;
using Nx.Web.ViewModels.Configuration;
using Xunit;

namespace Nx.Web.Tests.Session;

public sealed class ServerSelectionTests
{
    private static readonly ServerOptions s_configured = new() { WebSocketUrl = "wss://nx.example.com/ws/" };

    [Theory]
    [InlineData("chat.example.com", "wss://chat.example.com/ws/", "chat.example.com:443")]
    [InlineData("chat.congty.vn/", "wss://chat.congty.vn/ws/", "chat.congty.vn:443")]
    [InlineData("https://chat.example.com", "wss://chat.example.com/ws/", "chat.example.com:443")]
    [InlineData("wss://CHAT.EXAMPLE.COM:8443/custom", "wss://chat.example.com:8443/custom/", "chat.example.com:8443")]
    [InlineData("localhost", "ws://localhost:57300/ws/", "localhost:57300")]
    [InlineData("127.0.0.1:7100", "ws://127.0.0.1:7100/ws/", "127.0.0.1:7100")]
    [InlineData("[::1]", "ws://[::1]:57300/ws/", "[::1]:57300")]
    public async Task Normalisation_MatchesSharedNormalizer(string input, string expectedUri, string expectedKey)
    {
        ServerSelection selection = ServerSelectionFixture.Create(s_configured);

        ServerChoiceResult result = await selection.TryChooseAsync(input);

        Assert.Equal(ServerChoiceResult.Accepted, result);
        Assert.True(ServerEndpointNormalizer.TryNormalize(input, out NormalizedServerEndpoint direct));
        Assert.Equal(direct.WebSocketUri, selection.WebSocketUri);
        Assert.Equal(direct.HostKey, selection.HostKey);
        Assert.Equal(expectedUri, selection.WebSocketUri.ToString());
        Assert.Equal(expectedKey, selection.HostKey);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("ws://chat.example.com:8080/ws/")]
    [InlineData("http://chat.example.com")]
    [InlineData("ftp://chat.example.com")]
    [InlineData("chat.example.com:abc")]
    public async Task Rejects_InvalidInput(string? input)
    {
        InMemoryServerChoiceStore store = new() { Value = "wss://keep.example.com/ws/" };
        ServerSelection selection = ServerSelectionFixture.Create(s_configured, store);

        ServerChoiceResult result = await selection.TryChooseAsync(input);

        Assert.Equal(ServerChoiceResult.Invalid, result);
        Assert.Equal("wss://keep.example.com/ws/", store.Value);
        Assert.Equal(0, store.SaveCount);
    }

    [Fact]
    public async Task Rejects_TooLongInput()
    {
        InMemoryServerChoiceStore store = new();
        ServerSelection selection = ServerSelectionFixture.Create(s_configured, store);

        ServerChoiceResult result = await selection.TryChooseAsync(new string('a', 257));

        Assert.Equal(ServerChoiceResult.Invalid, result);
        Assert.Equal(0, store.SaveCount);
        Assert.Equal("nx.example.com:443", selection.HostKey);
    }

    [Fact]
    public async Task LoopbackWs_OnNonLoopbackPage_IsInsecureTransport()
    {
        InMemoryServerChoiceStore store = new();
        ServerSelection selection = ServerSelectionFixture.Create(s_configured, store, "admin.example.com");

        ServerChoiceResult result = await selection.TryChooseAsync("localhost");

        Assert.Equal(ServerChoiceResult.InsecureTransport, result);
        Assert.Null(store.Value);
        Assert.Equal("nx.example.com:443", selection.HostKey);
    }

    [Theory]
    [InlineData("localhost")]
    [InlineData("127.0.0.1")]
    public async Task LoopbackWs_OnLoopbackPage_IsAccepted(string pageHost)
    {
        ServerSelection selection = ServerSelectionFixture.Create(s_configured, pageHost);

        Assert.Equal(ServerChoiceResult.Accepted, await selection.TryChooseAsync("localhost"));
    }

    [Fact]
    public async Task Accepted_Persists_NormalisedUrlOnly()
    {
        InMemoryServerChoiceStore store = new();
        ServerSelection selection = ServerSelectionFixture.Create(s_configured, store);

        Assert.Equal(ServerChoiceResult.Accepted, await selection.TryChooseAsync("chat.example.com"));

        Assert.Equal("wss://chat.example.com/ws/", store.Value);
        Assert.Equal(1, store.SaveCount);
        Assert.False(selection.IsConfiguredServer);
    }

    [Fact]
    public async Task StoreRefuses_StillSelectsForThisLoad()
    {
        InMemoryServerChoiceStore store = new() { Refuse = true };
        ServerSelection selection = ServerSelectionFixture.Create(s_configured, store);

        Assert.Equal(ServerChoiceResult.Accepted, await selection.TryChooseAsync("chat.example.com"));

        Assert.Equal("chat.example.com:443", selection.HostKey);
        Assert.Null(store.Value);
    }

    [Fact]
    public void Initialize_UsesStoredServer()
    {
        ServerSelection selection = ServerSelectionFixture.Create(s_configured, stored: "wss://chat.example.com/ws/");

        Assert.Equal("chat.example.com:443", selection.HostKey);
        Assert.Equal("wss://chat.example.com/ws/", selection.InputText);
    }

    [Fact]
    public void Initialize_DropsInvalidStoredServerAndFallsBackToConfigured()
    {
        InMemoryServerChoiceStore store = new() { Value = "ws://chat.example.com:8080/ws/" };
        ServerSelection selection = ServerSelectionFixture.Create(s_configured, store);

        Assert.Equal("nx.example.com:443", selection.HostKey);
        Assert.Null(store.Value);
        Assert.True(selection.IsConfiguredServer);
    }

    [Fact]
    public async Task ResetToConfigured_ClearsStore()
    {
        InMemoryServerChoiceStore store = new();
        ServerSelection selection = ServerSelectionFixture.Create(s_configured, store);
        _ = await selection.TryChooseAsync("chat.example.com");

        await selection.ResetToConfiguredAsync();

        Assert.Null(store.Value);
        Assert.Equal("nx.example.com:443", selection.HostKey);
        Assert.True(selection.IsConfiguredServer);
    }

    [Theory]
    [InlineData("nx.example.com", true)]
    [InlineData("NX.EXAMPLE.COM/ws", true)]
    [InlineData("wss://nx.example.com/ws/", true)]
    [InlineData("nx.example.com:8443", false)]
    [InlineData("other.example.com", false)]
    public async Task IsConfiguredServer_TrueOnlyForConfiguredHostKey(string input, bool expected)
    {
        ServerSelection selection = ServerSelectionFixture.Create(s_configured);

        _ = await selection.TryChooseAsync(input);

        Assert.Equal(expected, selection.IsConfiguredServer);
    }

    [Fact]
    public void NoConfiguredServer_HasNoServerAndEmptyInput()
    {
        ServerSelection selection = ServerSelectionFixture.Create(new ServerOptions());

        Assert.False(selection.HasServer);
        Assert.False(selection.HasConfiguredServer);
        Assert.Equal(string.Empty, selection.InputText);
    }

    [Fact]
    public void NoConfiguredServer_StoredChoice_BecomesSelection()
    {
        ServerSelection selection = ServerSelectionFixture.Create(new ServerOptions(), stored: "wss://chat.example.com/ws/");

        Assert.True(selection.HasServer);
        Assert.Equal("chat.example.com:443", selection.HostKey);
        Assert.False(selection.IsConfiguredServer);
    }
}

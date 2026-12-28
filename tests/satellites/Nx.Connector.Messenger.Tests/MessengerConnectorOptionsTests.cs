// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Connector.Messenger.Configuration;
using Xunit;
using Nx.Satellites.Runtime;

namespace Nx.Connector.Messenger.Tests;

public sealed class MessengerConnectorOptionsTests
{
    private static MessengerConnectorOptions Load(Dictionary<string, string> values)
        => MessengerConnectorOptions.Load(name => values.TryGetValue(name, out string? v) ? v : null);

    private static Dictionary<string, string> Valid() => new() { ["NX_POSTGRES_CONNECTION_STRING"] = "Host=unused" };

    [Fact]
    public void Load_RequiresConnectionString()
    {
        ConnectorConfigurationException ex = Assert.Throws<ConnectorConfigurationException>(() => Load([]));

        Assert.Contains("NX_POSTGRES_CONNECTION_STRING", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_AppliesDefaults()
    {
        MessengerConnectorOptions options = Load(Valid());

        Assert.Equal("v21.0", options.GraphVersion);
        Assert.Equal("https://graph.facebook.com/", options.GraphBaseUrl);
        Assert.Equal(TimeSpan.FromSeconds(30), options.CallTimeout);
        Assert.Equal(TimeSpan.FromSeconds(30), options.SweepInterval);
    }

    [Theory]
    [InlineData("v21")]
    [InlineData("21.0")]
    [InlineData("v21.0/../x")]
    public void Load_RejectsMalformedGraphVersion(string version)
    {
        Dictionary<string, string> values = Valid();
        values["NX_MESSENGER_GRAPH_VERSION"] = version;

        _ = Assert.Throws<ConnectorConfigurationException>(() => Load(values));
    }

    [Fact]
    public void Load_RejectsHttpBaseUrlOutsideDevelopment()
    {
        Dictionary<string, string> values = Valid();
        values["NX_MESSENGER_GRAPH_BASE_URL"] = "http://localhost:9000/";

        _ = Assert.Throws<ConnectorConfigurationException>(() => Load(values));

        values["NX_ENVIRONMENT"] = "Development";
        Assert.Equal("http://localhost:9000/", Load(values).GraphBaseUrl);
    }

    [Fact]
    public void Load_RejectsCallTimeoutAbove40()
    {
        Dictionary<string, string> values = Valid();
        values["NX_MESSENGER_CALL_TIMEOUT_SECONDS"] = "41";

        _ = Assert.Throws<ConnectorConfigurationException>(() => Load(values));
    }

    [Fact]
    public void SweepInterval_Unset_Is30Seconds()
        => Assert.Equal(TimeSpan.FromSeconds(30), Load(Valid()).SweepInterval);

    [Theory]
    [InlineData("1", 1)]
    [InlineData("120", 120)]
    public void SweepInterval_AtALimit_IsAccepted(string value, int seconds)
    {
        Dictionary<string, string> values = Valid();
        values["NX_MESSENGER_SWEEP_SECONDS"] = value;

        Assert.Equal(TimeSpan.FromSeconds(seconds), Load(values).SweepInterval);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("121")]
    [InlineData("-1")]
    [InlineData("abc")]
    public void SweepInterval_OutsideTheRange_ThrowsNamingTheVariableAndBothLimits(string value)
    {
        Dictionary<string, string> values = Valid();
        values["NX_MESSENGER_SWEEP_SECONDS"] = value;

        ConnectorConfigurationException ex = Assert.Throws<ConnectorConfigurationException>(() => Load(values));

        Assert.Equal("Environment variable NX_MESSENGER_SWEEP_SECONDS must be an integer between 1 and 120.", ex.Message);
    }

    [Fact]
    public void Load_IgnoresLegacyPageTokensListVariable()
    {
        Dictionary<string, string> values = Valid();

        values["NX_MESSENGER_PAGE_TOKENS"] = "123=SECRET-TOKEN-VALUE";
        MessengerConnectorOptions options = Load(values);
        Assert.DoesNotContain("SECRET-TOKEN-VALUE", options.ToString(), StringComparison.Ordinal);

        values["NX_MESSENGER_PAGE_TOKENS"] = "not-a-list";
        _ = Load(values);
    }

    [Fact]
    public void PageTokenKey_Absent_IsNull()
        => Assert.Null(Load(Valid()).PageTokenKey);

    [Fact]
    public void PageTokenKey_Valid_Loads()
    {
        Dictionary<string, string> values = Valid();
        values["NX_PAGE_TOKEN_KEY"] = Convert.ToBase64String(new byte[32]);

        Assert.Equal(values["NX_PAGE_TOKEN_KEY"], Load(values).PageTokenKey);
    }

    [Theory]
    [InlineData("not-base64-SECRETVALUE!")]
    [InlineData("AAAA")]
    public void PageTokenKey_Malformed_ThrowsNamingTheVariableButNotTheValue(string bad)
    {
        Dictionary<string, string> values = Valid();
        values["NX_PAGE_TOKEN_KEY"] = bad;

        ConnectorConfigurationException ex = Assert.Throws<ConnectorConfigurationException>(() => Load(values));

        Assert.Contains("NX_PAGE_TOKEN_KEY", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(bad, ex.Message, StringComparison.Ordinal);
    }
}

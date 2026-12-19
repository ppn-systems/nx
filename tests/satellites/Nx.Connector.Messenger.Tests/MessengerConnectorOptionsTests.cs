// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using Nx.Connector.Messenger.Configuration;
using Xunit;

namespace Nx.Connector.Messenger.Tests;

public sealed class MessengerConnectorOptionsTests
{
    private static MessengerConnectorOptions Load(Dictionary<string, string> values)
        => MessengerConnectorOptions.Load(name => values.TryGetValue(name, out string? v) ? v : null);

    private static Dictionary<string, string> Valid() => new() { ["NX_POSTGRES_CONNECTION_STRING"] = "Host=unused" };

    [Fact]
    public void Load_RequiresConnectionString()
    {
        MessengerConfigurationException ex = Assert.Throws<MessengerConfigurationException>(() => Load([]));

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

        _ = Assert.Throws<MessengerConfigurationException>(() => Load(values));
    }

    [Fact]
    public void Load_RejectsHttpBaseUrlOutsideDevelopment()
    {
        Dictionary<string, string> values = Valid();
        values["NX_MESSENGER_GRAPH_BASE_URL"] = "http://localhost:9000/";

        _ = Assert.Throws<MessengerConfigurationException>(() => Load(values));

        values["NX_ENVIRONMENT"] = "Development";
        Assert.Equal("http://localhost:9000/", Load(values).GraphBaseUrl);
    }

    [Fact]
    public void Load_RejectsCallTimeoutAbove40()
    {
        Dictionary<string, string> values = Valid();
        values["NX_MESSENGER_CALL_TIMEOUT_SECONDS"] = "41";

        _ = Assert.Throws<MessengerConfigurationException>(() => Load(values));
    }

    [Fact]
    public void PageAccessToken_ReadsPerPageVariableOnly()
    {
        Dictionary<string, string> values = Valid();
        values["NX_MESSENGER_PAGE_TOKEN_123"] = "tok";
        values["NX_MESSENGER_PAGE_TOKEN_12a"] = "bad";
        MessengerConnectorOptions options = Load(values);

        Assert.Equal("tok", options.PageAccessToken("123"));
        Assert.Null(options.PageAccessToken("12a"));
        Assert.Null(options.PageAccessToken(string.Empty));
        Assert.Null(options.PageAccessToken(new string('1', 33)));
        Assert.Null(options.PageAccessToken("999"));
    }

    [Fact]
    public void ToString_NeverContainsToken()
    {
        Dictionary<string, string> values = Valid();
        values["NX_MESSENGER_PAGE_TOKEN_123"] = "SECRET-TOKEN-VALUE";
        MessengerConnectorOptions options = Load(values);

        _ = options.PageAccessToken("123");

        Assert.DoesNotContain("SECRET-TOKEN-VALUE", options.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Load_IgnoresLegacyPageTokensListVariable()
    {
        Dictionary<string, string> values = Valid();

        values["NX_MESSENGER_PAGE_TOKENS"] = "123=SECRET-TOKEN-VALUE";
        MessengerConnectorOptions options = Load(values);
        Assert.Null(options.PageAccessToken("123"));
        Assert.DoesNotContain("SECRET-TOKEN-VALUE", options.ToString(), StringComparison.Ordinal);

        values["NX_MESSENGER_PAGE_TOKENS"] = "not-a-list";
        Assert.Null(Load(values).PageAccessToken("123"));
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

        MessengerConfigurationException ex = Assert.Throws<MessengerConfigurationException>(() => Load(values));

        Assert.Contains("NX_PAGE_TOKEN_KEY", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(bad, ex.Message, StringComparison.Ordinal);
    }
}

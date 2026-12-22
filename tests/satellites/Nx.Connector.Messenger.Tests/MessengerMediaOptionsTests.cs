// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Connector.Messenger.Configuration;
using Nx.Connector.Messenger.Media;
using Xunit;

namespace Nx.Connector.Messenger.Tests;

public sealed class MessengerMediaOptionsTests
{
    private static MessengerMediaOptions? Load(params (string Key, string Value)[] extra)
    {
        Dictionary<string, string> values = new()
        {
            ["NX_S3_BUCKET"] = "nx-media",
            ["NX_S3_ACCESS_KEY"] = "AKIA-SECRET-ACCESS",
            ["NX_S3_SECRET_KEY"] = "SECRET-KEY-VALUE",
        };
        foreach ((string key, string value) in extra)
        {
            values[key] = value;
        }

        return MessengerMediaOptions.Load(name => values.TryGetValue(name, out string? v) ? v : null);
    }

    [Fact]
    public void Load_WithoutBucket_ReturnsNull()
        => Assert.Null(MessengerMediaOptions.Load(static _ => null));

    [Fact]
    public void Load_Defaults()
    {
        MessengerMediaOptions options = Load()!;

        Assert.Equal(25L * 1024 * 1024, options.MaxBytes);
        Assert.Equal(TimeSpan.FromSeconds(30), options.DownloadTimeout);
        Assert.Equal(2, options.Concurrency);
        Assert.Equal(["fbcdn.net", "fbsbx.com"], options.HostSuffixes);
        Assert.True(options.S3.ForcePathStyle);
        Assert.Equal("us-east-1", options.S3.Region);
    }

    [Theory]
    [InlineData("NX_MESSENGER_MEDIA_MAX_BYTES", "0")]
    [InlineData("NX_MESSENGER_MEDIA_MAX_BYTES", "26214401")]
    [InlineData("NX_MESSENGER_MEDIA_MAX_BYTES", "abc")]
    [InlineData("NX_MESSENGER_MEDIA_TIMEOUT_SECONDS", "0")]
    [InlineData("NX_MESSENGER_MEDIA_TIMEOUT_SECONDS", "61")]
    [InlineData("NX_MESSENGER_MEDIA_CONCURRENCY", "0")]
    [InlineData("NX_MESSENGER_MEDIA_CONCURRENCY", "5")]
    [InlineData("NX_MESSENGER_MEDIA_HOST_SUFFIXES", " , ; ")]
    public void Load_OutOfRangeValues_ThrowNamingOnlyTheVariable(string name, string value)
    {
        MessengerConfigurationException ex = Assert.Throws<MessengerConfigurationException>(() => Load((name, value)));

        Assert.Contains(name, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_ReadsOverrides()
    {
        MessengerMediaOptions options = Load(
            ("NX_MESSENGER_MEDIA_MAX_BYTES", "1000"),
            ("NX_MESSENGER_MEDIA_TIMEOUT_SECONDS", "5"),
            ("NX_MESSENGER_MEDIA_CONCURRENCY", "4"),
            ("NX_MESSENGER_MEDIA_HOST_SUFFIXES", "example.net, other.net"))!;

        Assert.Equal(1000, options.MaxBytes);
        Assert.Equal(TimeSpan.FromSeconds(5), options.DownloadTimeout);
        Assert.Equal(4, options.Concurrency);
        Assert.Equal(["example.net", "other.net"], options.HostSuffixes);
    }

    [Fact]
    public void ToString_NeverContainsSecrets()
    {
        string text = Load()!.ToString();

        Assert.DoesNotContain("SECRET", text, StringComparison.Ordinal);
        Assert.DoesNotContain("AKIA", text, StringComparison.Ordinal);
    }
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Xunit;

namespace Nx.Satellites.Media.Tests;

public sealed class S3BlobStoreSettingsTests
{
    [Fact]
    public void S3BlobStoreSettings_ToString_HidesSecrets()
    {
        S3BlobStoreSettings settings = new("bucket", "AKIA-TEST", "SECRET-TEST");

        string text = settings.ToString();

        Assert.Equal("S3BlobStoreSettings", text);
        Assert.DoesNotContain("AKIA-TEST", text, System.StringComparison.Ordinal);
        Assert.DoesNotContain("SECRET-TEST", text, System.StringComparison.Ordinal);
    }

    [Fact]
    public void Load_BucketUnset_ReturnsNull()
        => Assert.Null(S3BlobStoreSettings.Load(static _ => null, static message => new InvalidOperationException(message)));

    [Fact]
    public void Load_AccessKeyMissing_FailsWithVariableName()
    {
        Dictionary<string, string> env = new() { ["NX_S3_BUCKET"] = "b", ["NX_S3_SECRET_KEY"] = "s" };

        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(
            () => S3BlobStoreSettings.Load(name => env.GetValueOrDefault(name), static message => new InvalidOperationException(message)));

        Assert.Equal("Required environment variable NX_S3_ACCESS_KEY is not set.", ex.Message);
    }

    [Fact]
    public void Load_Minimal_UsesDefaults()
    {
        Dictionary<string, string> env = new() { ["NX_S3_BUCKET"] = "b", ["NX_S3_ACCESS_KEY"] = "a", ["NX_S3_SECRET_KEY"] = "s" };

        S3BlobStoreSettings? settings = S3BlobStoreSettings.Load(name => env.GetValueOrDefault(name), static message => new InvalidOperationException(message));

        Assert.NotNull(settings);
        Assert.Equal("b", settings.Bucket);
        Assert.Equal("us-east-1", settings.Region);
        Assert.True(settings.ForcePathStyle);
        Assert.Null(settings.Endpoint);
        Assert.Null(settings.ServerSideEncryption);
    }

    [Fact]
    public void Load_AllSet_ReadsEveryVariable()
    {
        Dictionary<string, string> env = new()
        {
            ["NX_S3_BUCKET"] = "b",
            ["NX_S3_ACCESS_KEY"] = "a",
            ["NX_S3_SECRET_KEY"] = "s",
            ["NX_S3_ENDPOINT"] = "https://s3.example.test",
            ["NX_S3_REGION"] = "auto",
            ["NX_S3_FORCE_PATH_STYLE"] = "false",
            ["NX_S3_SSE"] = "AES256",
        };

        S3BlobStoreSettings? settings = S3BlobStoreSettings.Load(name => env.GetValueOrDefault(name), static message => new InvalidOperationException(message));

        Assert.NotNull(settings);
        Assert.Equal("https://s3.example.test", settings.Endpoint);
        Assert.Equal("auto", settings.Region);
        Assert.False(settings.ForcePathStyle);
        Assert.Equal("AES256", settings.ServerSideEncryption);
    }
}

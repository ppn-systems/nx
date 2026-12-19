// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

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
}

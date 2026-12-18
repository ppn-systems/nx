// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Web;
using Nx.Sidecar.Storage;
using Xunit;

namespace Nx.Sidecar.Tests;

public sealed class AwsS3ObjectUrlPresignerTests
{
    private const string Secret = "super-secret-key-value-1234567890";
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 10, 0, 0, TimeSpan.Zero);

    private static AwsS3ObjectUrlPresigner Create(bool pathStyle)
        => new("https://s3.example.test", "nx-bucket", "us-east-1", "AKIATEST", Secret, pathStyle);

    [Fact]
    public void PathStyle_PutsBucketInPath()
    {
        using AwsS3ObjectUrlPresigner presigner = Create(true);
        Uri url = new(presigner.CreatePresignedUrl("PUT", "org/obj.bin", s_now, TimeSpan.FromMinutes(5)));

        Assert.Equal("s3.example.test", url.Host);
        Assert.Equal("/nx-bucket/org/obj.bin", url.AbsolutePath);
    }

    [Fact]
    public void VirtualHostStyle_PutsBucketInHost()
    {
        using AwsS3ObjectUrlPresigner presigner = Create(false);
        Uri url = new(presigner.CreatePresignedUrl("GET", "org/obj.bin", s_now, TimeSpan.FromMinutes(5)));

        Assert.Equal("nx-bucket.s3.example.test", url.Host);
        Assert.Equal("/org/obj.bin", url.AbsolutePath);
    }

    [Fact]
    public void Expiry_ReflectsLifetime_AndSecretNeverAppears()
    {
        using AwsS3ObjectUrlPresigner presigner = Create(true);
        string raw = presigner.CreatePresignedUrl("GET", "k", DateTimeOffset.UtcNow, TimeSpan.FromMinutes(5));
        System.Collections.Specialized.NameValueCollection query = HttpUtility.ParseQueryString(new Uri(raw).Query);

        long expires = long.Parse(query["X-Amz-Expires"] ?? query["Expires"] ?? "0", System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(expires, 250, 305);
        Assert.DoesNotContain(Secret, raw, StringComparison.Ordinal);
    }

    [Fact]
    public void UnknownMethod_Throws()
    {
        using AwsS3ObjectUrlPresigner presigner = Create(true);
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => presigner.CreatePresignedUrl("DELETE", "k", s_now, TimeSpan.FromMinutes(1)));
    }
}

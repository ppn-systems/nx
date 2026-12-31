// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.IO;
using Nx.Host.Configuration;
using Xunit;

namespace Nx.Host.Tests.Configuration;

public sealed class HostOptionsIdentityKeyTests
{
    [Fact]
    public void Production_WithoutCertificatePath_ReturnsError()
    {
        HostOptions options = new() { EnvironmentName = "Production", CertificatePath = null };

        string? error = options.ValidateIdentityKeyPath();

        Assert.NotNull(error);
        Assert.Contains("NX_CERT_PATH", error, System.StringComparison.Ordinal);
    }

    [Fact]
    public void Staging_WithRelativePath_ReturnsError()
        => Assert.NotNull(new HostOptions { EnvironmentName = "Staging", CertificatePath = "host.cert" }.ValidateIdentityKeyPath());

    [Fact]
    public void Production_WithAbsolutePath_ReturnsNull()
        => Assert.Null(new HostOptions
        {
            EnvironmentName = "Production",
            CertificatePath = Path.Combine(Path.GetTempPath(), "host.cert"),
        }.ValidateIdentityKeyPath());

    [Fact]
    public void Development_WithoutCertificatePath_ReturnsNull()
        => Assert.Null(new HostOptions { EnvironmentName = "Development" }.ValidateIdentityKeyPath());

    [Fact]
    public void Development_IsCaseInsensitive()
        => Assert.Null(new HostOptions { EnvironmentName = "development" }.ValidateIdentityKeyPath());

    [Fact]
    public void ZaloFeatures_UnconfiguredOptions_AreOn()
    {
        HostOptions options = new();

        Assert.True(options.FriendRequests.Enabled);
        Assert.True(options.ChannelPolls.ReadEnabled);
        Assert.True(options.ChannelPolls.ActionsEnabled);
    }
}

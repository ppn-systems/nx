// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Shell.Platform.Protection;
using Nx.Socket.Sessions.Protection;
using Xunit;

namespace Nx.UI.Tests.Protection;

public sealed class SecretProtectorFactoryTests
{
    private static SecretProtectorSelection Select(SecretPlatform platform, bool libsecret = false)
        => SecretProtectorFactory.Create(platform, () => libsecret, static _ => false, hostProtector: null);

    [Fact]
    public void Windows_SelectsDpapi()
    {
        SecretProtectorSelection selection = Select(SecretPlatform.Windows, libsecret: true);

        Assert.Equal("dpapi", selection.StoreName);
        Assert.Equal(SecretScheme.WindowsDpapi, selection.Scheme);
        Assert.Null(selection.FallbackReason);
    }

    [Fact]
    public void Mac_SelectsKeychain()
    {
        SecretProtectorSelection selection = Select(SecretPlatform.MacOS);

        Assert.Equal("keychain", selection.StoreName);
        Assert.Equal(SecretScheme.AesGcmWrapKey, selection.Scheme);
        Assert.Null(selection.FallbackReason);
    }

    [Fact]
    public void Ios_SelectsKeychain()
    {
        SecretProtectorSelection selection = Select(SecretPlatform.Ios);

        Assert.Equal("keychain", selection.StoreName);
        Assert.Equal(SecretScheme.AesGcmWrapKey, selection.Scheme);
    }

    [Fact]
    public void Linux_WithLibsecret_SelectsLibsecret()
    {
        SecretProtectorSelection selection = Select(SecretPlatform.Linux, libsecret: true);

        Assert.Equal("libsecret", selection.StoreName);
        Assert.Equal(SecretScheme.AesGcmWrapKey, selection.Scheme);
        Assert.Null(selection.FallbackReason);
    }

    [Fact]
    public void Linux_WithoutLibsecret_SelectsFileFallback_WithReason()
    {
        SecretProtectorSelection selection = Select(SecretPlatform.Linux, libsecret: false);

        Assert.Equal("file", selection.StoreName);
        Assert.Equal(SecretScheme.AesGcmWrapKey, selection.Scheme);
        Assert.Equal("libsecret-unavailable", selection.FallbackReason);
    }

    [Fact]
    public void HostOverride_WinsOverPlatformDefault()
    {
        FakeProtector host = new(SecretScheme.AndroidKeystore);

        SecretProtectorSelection selection = SecretProtectorFactory.Create(SecretPlatform.Windows, static () => true, static _ => false, host);

        Assert.Same(host, selection.Protector);
        Assert.Equal(SecretScheme.AndroidKeystore, selection.Scheme);
        Assert.Equal("host", selection.StoreName);
    }

    [Fact]
    public void OtherPlatform_SelectsFileFallback()
    {
        SecretProtectorSelection selection = Select(SecretPlatform.Other);

        Assert.Equal("file", selection.StoreName);
        Assert.Equal("no-os-store", selection.FallbackReason);
    }
}

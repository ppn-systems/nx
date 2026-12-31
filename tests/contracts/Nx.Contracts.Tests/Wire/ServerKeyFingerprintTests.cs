// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Common.Server;
using Xunit;

namespace Nx.Contracts.Tests.Wire;

/// <summary>Pins the shared server-key fingerprint format used by the app and the admin portal.</summary>
public sealed class ServerKeyFingerprintTests
{
    private const string SampleKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90";

    [Fact]
    public void Format_FullKey_ReturnsSixGroups()
    {
        Assert.Equal("A1B2-C3D4-E5F6-0718-293A-4B5C", ServerKeyFingerprint.Format(SampleKeyHex));
        Assert.Equal("A1B2-C3D4-E5F6-0718-293A-4B5C", ServerKeyFingerprint.Format("  " + SampleKeyHex + " "));
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("   ", "")]
    [InlineData("abc123", "ABC123")]
    [InlineData("0123456789abcdef0123456", "0123456789ABCDEF0123456")]
    public void Format_BlankOrShort_ReturnsEmptyOrUpper(string? input, string expected)
        => Assert.Equal(expected, ServerKeyFingerprint.Format(input));
}

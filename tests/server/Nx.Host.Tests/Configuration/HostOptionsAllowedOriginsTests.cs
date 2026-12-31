// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Host.Configuration;
using Xunit;

namespace Nx.Host.Tests.Configuration;

public sealed class HostOptionsAllowedOriginsTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(" , ,")]
    public void Parse_Unset_IsEmpty(string? raw)

        => Assert.Empty(HostOptions.ParseAllowedOrigins(raw));

    [Fact]
    public void Parse_TrimsLowercasesAndDeduplicates()
    {
        IReadOnlyList<string> result = HostOptions.ParseAllowedOrigins(
            "  HTTPS://Admin.Example.com/ , https://admin.example.com,, https://other.example.com:8443 ");

        Assert.Equal(["https://admin.example.com", "https://other.example.com:8443"], result);
    }

    [Theory]
    [InlineData("*")]
    [InlineData("https://*.example.com")]
    public void Parse_Wildcard_Throws(string raw)
    {
        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => HostOptions.ParseAllowedOrigins(raw));
        Assert.Contains("NX_WS_ALLOWED_ORIGINS", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("https://a.example/path")]
    [InlineData("https://a.example?x=1")]
    [InlineData("https://a.example#frag")]
    [InlineData("ftp://a.example")]
    [InlineData("not-an-origin")]
    public void Parse_OriginWithPath_Throws(string raw)
    {
        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => HostOptions.ParseAllowedOrigins(raw));
        Assert.Contains("NX_WS_ALLOWED_ORIGINS", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_HttpNonLocalhost_Throws()
    {
        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => HostOptions.ParseAllowedOrigins("http://admin.example.com"));
        Assert.Contains("NX_WS_ALLOWED_ORIGINS", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_HttpLocalhost_IsAccepted()
    {
        IReadOnlyList<string> result = HostOptions.ParseAllowedOrigins("http://localhost:5000,http://127.0.0.1:5000,http://[::1]:5000");

        Assert.Equal(["http://localhost:5000", "http://127.0.0.1:5000", "http://[::1]:5000"], result);
    }
}

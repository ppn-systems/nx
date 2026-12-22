// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Xunit;

namespace Nx.Satellites.Runtime.Tests;

public sealed class EnvironmentReaderTests
{
    private static readonly string[] s_defaults = ["a.example", "b.example"];

    private static EnvironmentReader Reader(params (string Name, string Value)[] values)
    {
        Dictionary<string, string> map = [];
        foreach ((string name, string value) in values)
        {
            map[name] = value;
        }

        return new EnvironmentReader(name => map.GetValueOrDefault(name), static message => new InvalidOperationException(message));
    }

    [Fact]
    public void Require_Set_ReturnsValue() => Assert.Equal("v", Reader(("X", "v")).Require("X"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Require_UnsetOrEmpty_FailsWithMessage(string? value)
    {
        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => Reader(("X", value!)).Require("X"));

        Assert.Equal("Required environment variable X is not set.", ex.Message);
    }

    [Fact]
    public void ReadInt_Unset_ReturnsFallback() => Assert.Equal(7, Reader().ReadInt("X", 7, 1));

    [Fact]
    public void ReadInt_Valid_ReturnsValue() => Assert.Equal(12, Reader(("X", "12")).ReadInt("X", 7, 1));

    [Theory]
    [InlineData("0")]
    [InlineData("-3")]
    [InlineData("abc")]
    [InlineData("1.5")]
    public void ReadInt_Invalid_FailsWithMessage(string text)
    {
        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => Reader(("X", text)).ReadInt("X", 7, 1));

        Assert.Equal("Environment variable X must be an integer >= 1.", ex.Message);
    }

    [Fact]
    public void ReadRange_Unset_ReturnsFallback() => Assert.Equal(30, Reader().ReadRange("X", 30, 1, 60));

    [Fact]
    public void ReadRange_InRange_ReturnsValue() => Assert.Equal(60, Reader(("X", "60")).ReadRange("X", 30, 1, 60));

    [Theory]
    [InlineData("0")]
    [InlineData("61")]
    [InlineData("x")]
    public void ReadRange_OutOfRange_FailsWithMessage(string text)
    {
        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => Reader(("X", text)).ReadRange("X", 30, 1, 60));

        Assert.Equal("Environment variable X must be an integer between 1 and 60.", ex.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public void ReadHostSuffixes_UnsetOrBlank_ReturnsDefaults(string? value)
        => Assert.Same(s_defaults, Reader(("X", value!)).ReadHostSuffixes("X", s_defaults));

    [Fact]
    public void ReadHostSuffixes_SplitsOnCommaSemicolonAndSpace()
        => Assert.Equal(["one.test", "two.test", "three.test"], Reader(("X", " one.test, two.test;three.test ")).ReadHostSuffixes("X", s_defaults));

    [Fact]
    public void ReadHostSuffixes_OnlySeparators_FailsWithMessage()
    {
        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => Reader(("X", ",;")).ReadHostSuffixes("X", s_defaults));

        Assert.Equal("X must list at least one host suffix.", ex.Message);
    }
}

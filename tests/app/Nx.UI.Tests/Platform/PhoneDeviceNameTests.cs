// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Shell.Platform;
using Xunit;

namespace Nx.UI.Tests.Platform;

/// <summary>How a phone's device name is put together from what the system reports.</summary>
public sealed class PhoneDeviceNameTests
{
    [Theory]
    [InlineData("Google", "Pixel 8", "Google Pixel 8")]
    [InlineData("samsung", "SM-G991B", "Samsung SM-G991B")]
    [InlineData("OnePlus", "OnePlus 12", "OnePlus 12")]
    [InlineData("xiaomi", "Xiaomi 14", "Xiaomi 14")]
    [InlineData("HTC", "htc One", "Htc One")]
    [InlineData(" Google ", " Pixel 8 ", "Google Pixel 8")]
    [InlineData(null, "pixel", "Pixel")]
    [InlineData("google", "  ", "Google")]
    [InlineData(null, null, null)]
    [InlineData(" ", "", null)]
    public void ForAndroid_JoinsMakerAndModel(string? maker, string? model, string? expected)
        => Assert.Equal(expected, PhoneDeviceName.ForAndroid(maker, model));

    [Theory]
    [InlineData("iPhone", "iOS", "18.1", "iPhone (iOS 18.1)")]
    [InlineData("iPad", "iPadOS", "17.0", "iPad (iPadOS 17.0)")]
    [InlineData("iPhone", null, " ", "iPhone")]
    [InlineData("iPhone", null, "18.1", "iPhone (18.1)")]
    [InlineData(null, "iOS", "18.1", null)]
    [InlineData("  ", "iOS", "18.1", null)]
    public void ForIos_JoinsModelAndSystem(string? model, string? system, string? version, string? expected)
        => Assert.Equal(expected, PhoneDeviceName.ForIos(model, system, version));

    [Fact]
    public void ANameAboveEightyCharacters_IsCutToWhatTheServerKeeps()
    {
        Assert.Equal("M " + new string('x', 78), PhoneDeviceName.ForAndroid("M", new string('x', 200)));
        Assert.Equal("M " + new string('x', 78), PhoneDeviceName.ForAndroid("M", new string('x', 78)));
    }

    [Fact]
    public void TheCut_DoesNotSplitACharacterMadeOfTwo()
        => Assert.Equal("M " + new string('x', 77), PhoneDeviceName.ForAndroid("M", new string('x', 77) + "😀"));
}

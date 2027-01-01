// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Avalonia;
using Nx.UI.Components.Behaviors;
using Xunit;

namespace Nx.UI.Tests.Shell.Phone;

[Collection("Headless")]
public sealed class KeyboardLiftTests
{
    [Theory]
    // The system shortened the window: the platform finds nothing covered, or the keyboard's edge below the content.
    [InlineData(500, 500, 500, 0, 360, 0, 0)]
    [InlineData(500, 800, 500, 300, 360, 0, 0)]
    // Edge to edge, without and with a bottom bar whose height the safe area already took.
    [InlineData(800, 800, 500, 300, 360, 0, 300)]
    [InlineData(752, 800, 500, 300, 360, 0, 252)]
    // A keyboard that floats does not reach the bottom of the window.
    [InlineData(800, 800, 300, 200, 200, 20, 0)]
    // Another height of the same keyboard, and a landscape window.
    [InlineData(800, 800, 440, 360, 360, 0, 360)]
    [InlineData(360, 360, 160, 200, 760, 0, 200)]
    // Closed, and the end frame iOS names when it goes: below the window.
    [InlineData(800, 800, 0, 0, 0, 0, 0)]
    [InlineData(800, 800, 800, 300, 360, 0, 0)]
    // Never more than the content there is.
    [InlineData(100, 400, 0, 400, 360, 0, 100)]
    // A pixel of rounding is still docked.
    [InlineData(800, 800, 500, 299.6, 360, 0, 300)]
    public void Lift_IsTheOverlap(
        double contentBottom, double windowBottom, double top, double height, double width, double left, double lift)
        => Assert.Equal(lift, KeyboardLift.Of(contentBottom, windowBottom, new Rect(left, top, width, height)));
}

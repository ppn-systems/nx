// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Nx.Desktop;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Desktop;

[Collection("Headless")]
public sealed class DrawingOptionsTests
{
    public enum Drawing
    {
        Default,
        Redirection,
        Software,
    }

    private const int Windows10 = 19045;
    private const int Windows11 = 22000;

    [Theory]
    [InlineData(Windows10, Drawing.Software)]
    [InlineData(21999, Drawing.Software)]
    [InlineData(Windows11, Drawing.Default)]
    [InlineData(26100, Drawing.Default)]
    public void Create_WithoutArgument_ChoosesByTheBuild(int build, Drawing expected)
        => AssertModes(expected, DrawingOptions.Create(["--no-such-option"], build));

    [Theory]
    [InlineData(Windows10)]
    [InlineData(Windows11)]
    public void Create_WithAKnownValue_ReplacesTheDefault(int build)
    {
        AssertModes(Drawing.Redirection, DrawingOptions.Create(["--drawing=redirection"], build));
        AssertModes(Drawing.Software, DrawingOptions.Create(["--drawing=software"], build));
        AssertModes(Drawing.Default, DrawingOptions.Create(["--drawing=composition"], build));
        AssertModes(Drawing.Redirection, DrawingOptions.Create(["--Drawing=ReDirection"], build));
        AssertModes(Drawing.Software, DrawingOptions.Create(["--DRAWING=SOFTWARE"], build));
        AssertModes(Drawing.Default, DrawingOptions.Create(["--drawing=Composition"], build));
        AssertModes(Drawing.Software, DrawingOptions.Create(["--no-such-option", "--drawing=software"], build));
        AssertModes(Drawing.Default, DrawingOptions.Create(["--drawing=composition", "--no-such-option"], build));
    }

    [Theory]
    [InlineData("--drawing=vulkan")]
    [InlineData("--drawing=")]
    [InlineData("--drawing")]
    [InlineData("software")]
    [InlineData("--drawing=software", "--drawing=software")]
    [InlineData("--drawing=composition", "--drawing=software")]
    public void Create_WithAnythingElse_StartsAsUsual(params string[] args)
    {
        AssertModes(Drawing.Software, DrawingOptions.Create(args, Windows10));
        AssertModes(Drawing.Default, DrawingOptions.Create(args, Windows11));
    }

    [Theory]
    [InlineData("--drawing=redirection")]
    [InlineData("--drawing=software")]
    [InlineData("--drawing=composition")]
    public void Create_OnAnotherSystem_KeepsTheDefaults(string argument)
        => AssertModes(Drawing.Default, DrawingOptions.Create([argument], windowsBuild: null));

    [Theory]
    [InlineData(Drawing.Software, Windows10)]
    [InlineData(Drawing.Redirection, Windows10, "--drawing=redirection")]
    [InlineData(Drawing.Default, Windows11)]
    [InlineData(Drawing.Default, Windows10, "--drawing=composition")]
    [InlineData(Drawing.Software, Windows11, "--drawing=software")]
    [InlineData(Drawing.Default, null, "--drawing=software")]
    public async Task BuildAvaloniaApp_GivesTheOptionsToAvalonia(Drawing expected, int? build, params string[] args)
        => await SharedHeadlessSession.Instance.Dispatch(
            () => AssertModes(expected, OptionsGivenToAvalonia(Program.BuildAvaloniaApp(args, build))),
            CancellationToken.None).ConfigureAwait(true);

    // AppBuilder has no public view of what With() was given: it binds it only during setup, and a second setup is
    // not possible in a test process. So run those bindings in a locator scope of their own and read the result.
    private static Win32PlatformOptions OptionsGivenToAvalonia(AppBuilder builder)
    {
        const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        Type locator = typeof(AvaloniaObject).Assembly.GetType("Avalonia.AvaloniaLocator", throwOnError: true)!;
        Action bind = (Action)typeof(AppBuilder).GetField("_optionsInitializers", Hidden)!.GetValue(builder)!;

        using IDisposable scope = (IDisposable)locator.GetMethod("EnterScope", Hidden)!.Invoke(null, null)!;
        bind();
        object current = locator.GetProperty("Current", Hidden)!.GetValue(null)!;
        object? given = current.GetType().GetMethod("GetService", [typeof(Type)])!.Invoke(current, [typeof(Win32PlatformOptions)]);
        return Assert.IsType<Win32PlatformOptions>(given);
    }

    private static void AssertModes(Drawing expected, Win32PlatformOptions actual)
    {
        Win32PlatformOptions defaults = new();
        Assert.True(actual.OverlayPopups);
        Assert.Equal(
            expected == Drawing.Software ? [Win32RenderingMode.Software] : defaults.RenderingMode,
            actual.RenderingMode);
        Assert.Equal(
            expected == Drawing.Default ? defaults.CompositionMode : [Win32CompositionMode.RedirectionSurface],
            actual.CompositionMode);
    }
}

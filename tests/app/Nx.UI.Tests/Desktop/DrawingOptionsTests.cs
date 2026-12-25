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

    [Theory]
    [InlineData(Drawing.Default)]
    [InlineData(Drawing.Redirection, "--drawing=redirection")]
    [InlineData(Drawing.Software, "--drawing=software")]
    [InlineData(Drawing.Redirection, "--Drawing=ReDirection")]
    [InlineData(Drawing.Software, "--DRAWING=SOFTWARE")]
    [InlineData(Drawing.Software, "--showcase", "--drawing=software")]
    [InlineData(Drawing.Redirection, "--drawing=redirection", "--showcase")]
    [InlineData(Drawing.Default, "--drawing=vulkan")]
    [InlineData(Drawing.Default, "--drawing=")]
    [InlineData(Drawing.Default, "--drawing")]
    [InlineData(Drawing.Default, "software")]
    [InlineData(Drawing.Default, "--drawing=software", "--drawing=software")]
    [InlineData(Drawing.Default, "--drawing=software", "--drawing=redirection")]
    public void Create_OnWindows_ChoosesTheModes(Drawing expected, params string[] args)
        => AssertModes(expected, DrawingOptions.Create(args, isWindows: true));

    [Theory]
    [InlineData("--drawing=redirection")]
    [InlineData("--drawing=software")]
    public void Create_OnAnotherSystem_KeepsTheDefaults(string argument)
        => AssertModes(Drawing.Default, DrawingOptions.Create([argument], isWindows: false));

    [Theory]
    [InlineData(Drawing.Default, true)]
    [InlineData(Drawing.Redirection, true, "--drawing=redirection")]
    [InlineData(Drawing.Software, true, "--drawing=software")]
    [InlineData(Drawing.Default, false, "--drawing=software")]
    public async Task BuildAvaloniaApp_GivesTheOptionsToAvalonia(Drawing expected, bool isWindows, params string[] args)
        => await SharedHeadlessSession.Instance.Dispatch(
            () => AssertModes(expected, OptionsGivenToAvalonia(Program.BuildAvaloniaApp(args, isWindows))),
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

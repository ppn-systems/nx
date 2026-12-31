// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Xunit;

namespace Nx.UI.Tests.Fixtures;

/// <summary>
/// Defines the "Headless" collection and ties the shared Avalonia session's lifetime to it. No other collection runs
/// beside it: the session resets the Avalonia dispatcher before it sets the application up for each dispatch, and a test
/// that creates an Avalonia object in that gap makes its own thread the UI thread, so that the dispatch fails with "a
/// different thread owns it". The architecture test
/// HeadlessPlatformOwnershipStructureTests keeps this setting and keeps every test class that touches Avalonia in here.
/// </summary>
[CollectionDefinition("Headless", DisableParallelization = true)]
public sealed class HeadlessCollectionDefinition : ICollectionFixture<HeadlessSessionFixture>
{
}

/// <summary>
/// Collection fixture that tears the shared headless session down after the last "Headless" test, while the
/// Avalonia dispatcher is still alive, instead of leaving it to process exit.
/// </summary>
public sealed class HeadlessSessionFixture : IDisposable
{
    public void Dispose()
    {
        HeadlessWindows.CloseAllOnSession();
        SharedHeadlessSession.DisposeIfCreated();
    }
}

/// <summary>
/// Tracks windows created by headless tests so the fixture can close any a failing test left open. A closed window is
/// forgotten at once: the list would otherwise hold every view and view model of the run.
/// </summary>
internal static class HeadlessWindows
{
    private static readonly List<Window> s_windows = [];
    private static readonly Lock s_lock = new();

    public static Window Track(Window window)
    {
        lock (s_lock)
        {
            s_windows.Add(window);
        }

        window.Closed += Forget;
        return window;
    }

    private static void Forget(object? sender, EventArgs e)
    {
        lock (s_lock)
        {
            _ = s_windows.Remove((Window)sender!);
        }
    }

    public static void CloseAllOnSession()
    {
        Window[] open;
        lock (s_lock)
        {
            open = [.. s_windows];
            s_windows.Clear();
        }

        if (open.Length == 0)
        {
            return;
        }

        SharedHeadlessSession.Instance.Dispatch(
            () =>
            {
                foreach (Window window in open)
                {
                    window.Close();
                }

                Dispatcher.UIThread.RunJobs();
            },
            CancellationToken.None).GetAwaiter().GetResult();
    }
}

/// <summary>Avalonia application used by the shared headless session.</summary>
internal sealed class HeadlessTestApp : Application
{
    public override void Initialize() => this.Styles.Add(new FluentTheme());

    /// <summary>
    /// Runs once, on the session's thread, in the setup of the next dispatch: the dispatcher was just reset and nothing
    /// has read it again, the moment at which another thread's read makes that thread the UI thread.
    /// </summary>
    public static Action? DuringNextSetup;

    public static AppBuilder BuildAvaloniaApp()
    {
        AppBuilder builder = Configure();
        Action rendering = builder.RenderingSubsystemInitializer!;
        return builder.UseRenderingSubsystem(
            () =>
            {
                Interlocked.Exchange(ref DuringNextSetup, null)?.Invoke();
                rendering();
            },
            builder.RenderingSubsystemName!);
    }

    private static AppBuilder Configure()
        => AppBuilder.Configure<HeadlessTestApp>()
            .UseSkia()
            .WithInterFont()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions
            {
                UseHeadlessDrawing = false,
            });
}

/// <summary>
/// One headless Avalonia session shared by the tests in this file group. Avalonia caches styled objects
/// (brushes, text decorations, compositor resources) on the thread of the first session that touches them,
/// so a fresh session per test makes later renders throw "different thread owns it" depending on test order.
/// </summary>
internal static class SharedHeadlessSession
{
    private static readonly Lazy<HeadlessUnitTestSession> s_session =
        new(() => HeadlessUnitTestSession.StartNew(typeof(HeadlessTestApp)), LazyThreadSafetyMode.ExecutionAndPublication);

    public static HeadlessUnitTestSession Instance => s_session.Value;

    /// <summary>Disposes the session only if a test created it; called once by <see cref="HeadlessSessionFixture"/>.</summary>
    public static void DisposeIfCreated()
    {
        if (s_session.IsValueCreated)
        {
            s_session.Value.Dispose();
        }
    }
}

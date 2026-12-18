// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using Avalonia.Controls;
using Avalonia.Threading;
using Xunit;

namespace Nx.UI.Tests;

/// <summary>Defines the "Headless" collection and ties the shared Avalonia session's lifetime to it.</summary>
[CollectionDefinition("Headless")]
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

/// <summary>Tracks windows created by headless tests so the fixture can close any a failing test left open.</summary>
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

        return window;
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

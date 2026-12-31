// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Avalonia.Headless;
using Avalonia.Threading;

namespace Nx.UI.Tests.Fixtures;

/// <summary>Lets a headless window catch up. A render tick alone does not run the posted layout and binding jobs.</summary>
internal static class HeadlessPump
{
    /// <summary>Runs the posted jobs and one render tick, <paramref name="rounds"/> times.</summary>
    public static void Run(int rounds = 12)
    {
        for (int i = 0; i < rounds; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        }
    }

    /// <summary>Runs the posted jobs, <paramref name="ticks"/> render ticks at once, then what those posted.</summary>
    public static void Frames(int ticks)
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(ticks);
        Dispatcher.UIThread.RunJobs();
    }
}

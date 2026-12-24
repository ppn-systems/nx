// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Threading;
using Nx.Shell.Platform;
using Xunit;

namespace Nx.UI.Tests.Platform;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "A refused start gives no instance.")]
public sealed class SingleInstanceTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "nx-single-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public void ASecondStart_IsRefused_AndAsksTheFirst_UntilTheFirstEnds()
    {
        Assert.True(SingleInstance.TryStart(_directory, isShowcase: false, out SingleInstance? first));
        using (first)
        {
            Assert.NotNull(first);
            int asked = 0;
            first.OnShowRequested(() => Interlocked.Increment(ref asked));

            Assert.False(SingleInstance.TryStart(_directory, isShowcase: false, out SingleInstance? second));
            Assert.Null(second);
            Assert.Equal(1, Volatile.Read(ref asked));
            Assert.False(SingleInstance.TryStart(_directory, isShowcase: false, out _));
            Assert.Equal(2, Volatile.Read(ref asked));
        }

        // The lock file is still there; only holding it counts, as after a crash.
        Assert.True(SingleInstance.TryStart(_directory, isShowcase: false, out SingleInstance? next));
        using (next)
        {
            Assert.NotNull(next);
        }
    }

    [Fact]
    public void ARequestBeforeTheWindowIsThere_IsKeptForIt()
    {
        Assert.True(SingleInstance.TryStart(_directory, isShowcase: false, out SingleInstance? first));
        using (first)
        {
            Assert.False(SingleInstance.TryStart(_directory, isShowcase: false, out _));
            int asked = 0;

            first!.OnShowRequested(() => asked++);

            Assert.Equal(1, asked);
        }
    }

    [Fact]
    public void AHolderThatDoesNotAnswer_StillRefuses_AfterABoundedWait()
    {
        _ = Directory.CreateDirectory(_directory);
        using FileStream held = new(Path.Combine(_directory, "instance.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

        Assert.False(SingleInstance.TryStart(_directory, isShowcase: false, out SingleInstance? second));
        Assert.Null(second);
    }

    [Fact]
    public void APipeThatCannotBeBound_IsTriedAgain_AndAnswersOnceItCan()
    {
        // Only Unix has a socket file to stand in the way.
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string socket = Path.Combine(Path.GetTempPath(), "CoreFxPipe_" + SingleInstance.PipeName(Environment.UserName, _directory));
        _ = Directory.CreateDirectory(Path.Combine(socket, "in-the-way"));
        try
        {
            Assert.True(SingleInstance.TryStart(_directory, isShowcase: false, out SingleInstance? first));
            using (first)
            {
                int asked = 0;
                first!.OnShowRequested(() => Interlocked.Increment(ref asked));
                Assert.False(SingleInstance.TryStart(_directory, isShowcase: false, out _));
                Assert.Equal(0, Volatile.Read(ref asked));

                Directory.Delete(socket, recursive: true);

                Assert.False(SingleInstance.TryStart(_directory, isShowcase: false, out _));
                Assert.Equal(1, Volatile.Read(ref asked));
            }
        }
        finally
        {
            if (Directory.Exists(socket))
            {
                Directory.Delete(socket, recursive: true);
            }
        }
    }

    [Fact]
    public void TheDemo_IsNotLimited()
    {
        Assert.True(SingleInstance.TryStart(_directory, isShowcase: false, out SingleInstance? first));
        using (first)
        {
            Assert.True(SingleInstance.TryStart(_directory, isShowcase: true, out SingleInstance? demo));
            Assert.Null(demo);
        }
    }

    [Fact]
    public void ThePipe_DiffersPerUserAndPerDirectory()
    {
        string name = SingleInstance.PipeName("an", _directory);

        Assert.Equal(name, SingleInstance.PipeName("an", _directory));
        Assert.NotEqual(name, SingleInstance.PipeName("binh", _directory));
        Assert.NotEqual(name, SingleInstance.PipeName("an", _directory + "-khác"));
    }
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Web.ViewModels.Screens;
using Xunit;

namespace Nx.Web.Tests.Screens;

public sealed class BurstTimerTests
{
    private readonly FakeTimeProvider _time = new();
    private int _calls;

    private BurstTimer Timer() => new(_time, () =>
    {
        _calls++;
        return Task.CompletedTask;
    });

    [Fact]
    public void ABurst_GetsOneCall_NotPushedBackByItsLaterSignals_AndTheNextBurstAnother()
    {
        using BurstTimer timer = this.Timer();

        timer.Signal();
        _time.Advance(BurstTimer.Delay / 2);
        timer.Signal();
        Assert.Equal(0, _calls);
        _time.Advance(BurstTimer.Delay / 2);
        Assert.Equal(1, _calls);
        _time.Advance(BurstTimer.Delay * 3);
        Assert.Equal(1, _calls);

        timer.Signal();
        _time.Advance(BurstTimer.Delay);
        Assert.Equal(2, _calls);
    }

    [Fact]
    public void ASignalDuringTheCall_StartsTheNextWait()
    {
        BurstTimer? timer = null;
        timer = new(_time, () =>
        {
            if (++_calls == 1)
            {
                timer!.Signal();
            }

            return Task.CompletedTask;
        });

        timer.Signal();
        _time.Advance(BurstTimer.Delay);
        _time.Advance(BurstTimer.Delay);

        Assert.Equal(2, _calls);
        timer.Dispose();
    }

    [Fact]
    public void Disposed_NothingIsCalled()
    {
        BurstTimer timer = this.Timer();
        timer.Signal();
        timer.Dispose();
        timer.Signal();

        _time.Advance(BurstTimer.Delay * 2);

        Assert.Equal(0, _calls);
    }
}

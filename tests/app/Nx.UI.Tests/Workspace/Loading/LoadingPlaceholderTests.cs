// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.ViewModels.Common;
using Xunit;

namespace Nx.UI.Tests.Workspace.Loading;

/// <summary>A placeholder shows only for a wait worth showing, never flashes, and never delays a failure.</summary>
public sealed class LoadingPlaceholderTests
{
    private readonly FakeTimeProvider _time = new();

    [Fact]
    public void AnAnswerWithinTheDelay_NeverShowsIt()
    {
        LoadingPlaceholder placeholder = this.Create();
        int changes = 0;
        placeholder.PropertyChanged += (_, _) => changes++;

        placeholder.Begin();
        this.Advance(199);
        placeholder.End();
        this.Advance(1000);

        Assert.False(placeholder.IsShown);
        Assert.Equal(0, changes);
    }

    [Fact]
    public void OnceShown_ItStaysItsTime_ThenLeaves()
    {
        LoadingPlaceholder placeholder = this.Create();
        placeholder.Begin();
        this.Advance(199);
        Assert.False(placeholder.IsShown);
        this.Advance(1);
        Assert.True(placeholder.IsShown);

        this.Advance(100);
        placeholder.End();
        Assert.True(placeholder.IsShown);
        this.Advance(199);
        Assert.True(placeholder.IsShown);
        this.Advance(1);

        Assert.False(placeholder.IsShown);
    }

    [Fact]
    public void ContentAfterItsTime_ShowsAtOnce()
    {
        LoadingPlaceholder placeholder = this.Create();
        placeholder.Begin();
        this.Advance(200);
        this.Advance(300);

        placeholder.End();

        Assert.False(placeholder.IsShown);
    }

    [Fact]
    public void AFailure_IsNotDelayed()
    {
        LoadingPlaceholder placeholder = this.Create();
        placeholder.Begin();
        this.Advance(210);

        placeholder.Stop();

        Assert.False(placeholder.IsShown);
    }

    [Fact]
    public void BeginningAgain_NeitherRestartsTheDelay_NorLetsItLeave()
    {
        LoadingPlaceholder placeholder = this.Create();
        placeholder.Begin();
        this.Advance(150);
        placeholder.Begin();
        this.Advance(50);
        Assert.True(placeholder.IsShown);

        placeholder.End();
        placeholder.Begin();
        this.Advance(1000);

        Assert.True(placeholder.IsShown);
    }

    [Fact]
    public void ATickAlreadyOnItsWay_DoesNothingOnceTheWaitIsOver()
    {
        Queue<Action> posted = new();
        LoadingPlaceholder placeholder = new(_time, posted.Enqueue);
        placeholder.Begin();
        this.Advance(200);

        placeholder.End();
        posted.Dequeue()();

        Assert.False(placeholder.IsShown);
    }

    [Fact]
    public void Closed_ItNeverShowsAgain()
    {
        LoadingPlaceholder placeholder = this.Create();
        placeholder.Begin();

        placeholder.Close();
        this.Advance(1000);
        placeholder.Begin();
        this.Advance(1000);

        Assert.False(placeholder.IsShown);
    }

    private LoadingPlaceholder Create() => new(_time, static action => action());

    private void Advance(int milliseconds) => _time.Advance(TimeSpan.FromMilliseconds(milliseconds));
}

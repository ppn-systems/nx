// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nx.Web.ViewModels.Screens;
using Xunit;

namespace Nx.Web.Tests;

public sealed class LoadSequenceTests
{
    [Fact]
    public void Begin_ReturnsIncreasingTickets()
    {
        LoadSequence sequence = new();

        long first = sequence.Begin();
        long second = sequence.Begin();

        Assert.True(second > first);
        Assert.Equal(second, sequence.Latest);
    }

    [Fact]
    public void IsCurrent_OnlyForNewestTicket()
    {
        LoadSequence sequence = new();
        long older = sequence.Begin();
        long newer = sequence.Begin();

        Assert.False(sequence.IsCurrent(older));
        Assert.True(sequence.IsCurrent(newer));
    }
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Linq;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests;

public sealed class DetailsPaneWidthsTests
{
    private static bool IsMedia(DetailsSubPane p) => p is DetailsSubPane.PhotosVideos or DetailsSubPane.Files or DetailsSubPane.Links;

    [Theory]
    [InlineData(DetailsSubPane.PhotosVideos)]
    [InlineData(DetailsSubPane.Files)]
    [InlineData(DetailsSubPane.Links)]
    public void Resolve_WideHost_ReturnsMediaStorageForTheThreeMediaSubPanes(DetailsSubPane pane)
        => Assert.Equal(400, DetailsPaneWidths.Resolve(pane, 1400));

    [Fact]
    public void Resolve_WideHost_ReturnsOverviewForEveryOtherSubPane()
    {
        foreach (DetailsSubPane pane in Enum.GetValues<DetailsSubPane>().Where(p => !IsMedia(p)))
        {
            Assert.Equal(340, DetailsPaneWidths.Resolve(pane, 1400));
        }
    }

    [Fact]
    public void Resolve_NarrowHost_ReturnsLegacyMinimumForEverySubPane()
    {
        foreach (DetailsSubPane pane in Enum.GetValues<DetailsSubPane>())
        {
            Assert.Equal(292, DetailsPaneWidths.Resolve(pane, 1099));
        }
    }

    [Fact]
    public void Resolve_ExactlyAtThreshold_IsWide()
    {
        Assert.Equal(DetailsPaneWidths.MediaStorage, DetailsPaneWidths.Resolve(DetailsSubPane.Files, DetailsPaneWidths.WideHostThreshold));
        Assert.Equal(DetailsPaneWidths.Overview, DetailsPaneWidths.Resolve(DetailsSubPane.Overview, DetailsPaneWidths.WideHostThreshold));
    }

    [Fact]
    public void MediaStorage_IsWiderThanOverview_WhichIsWiderThanLegacyMinimum()
    {
        Assert.True(DetailsPaneWidths.MediaStorage > DetailsPaneWidths.Overview);
        Assert.True(DetailsPaneWidths.Overview > DetailsPaneWidths.LegacyMinimum);
    }
}

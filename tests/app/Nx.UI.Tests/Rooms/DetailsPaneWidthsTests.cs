// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Rooms;
using Xunit;

namespace Nx.UI.Tests.Rooms;

public sealed class DetailsPaneWidthsTests
{
    [Fact]
    public void Resolve_NarrowHost_ReturnsLegacyMinimum()
        => Assert.Equal(292, DetailsPaneWidths.Resolve(1099));

    [Fact]
    public void Resolve_ExactlyAtThreshold_IsWide()
    {
        Assert.Equal(DetailsPaneWidths.Panel, DetailsPaneWidths.Resolve(DetailsPaneWidths.WideHostThreshold));
        Assert.Equal(400, DetailsPaneWidths.Resolve(DetailsPaneWidths.WideHostThreshold));
    }

    [Fact]
    public void Panel_IsWiderThanLegacyMinimum_AndLeavesTheTimelineItsMinimumAtTheThreshold()
    {
        Assert.True(DetailsPaneWidths.Panel > DetailsPaneWidths.LegacyMinimum);

        // rail 60 (WorkspaceView.axaml column 0) + list 316 (WorkspaceView.axaml.cs ListPaneHost.Width)
        // + timeline MinWidth 320 (Views/Timeline/MessageListView.axaml) + the drawer panel.
        Assert.True(60 + 316 + 320 + DetailsPaneWidths.Panel <= DetailsPaneWidths.WideHostThreshold);
    }
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Nx.UI.Components.Controls;
using Nx.UI.Core.Channels;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Channels;

[Collection("Headless")]
public sealed class ChannelLogoControlTests
{
    [Fact]
    public async Task BadgeText_OfEachRow_ShowsItsLogoWithItsShape()
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            () =>
            {
                CornerRadius rounded = new(4);
                ChannelLogoControl control = new() { CornerRadius = rounded };
                Assert.All(
                    ChannelPresentationTable.All,
                    row =>
                    {
                        control.BadgeText = row.BadgeText;

                        Border frame = control.GetLogicalDescendants().OfType<Border>().Single();
                        Assert.True(control.IsVisible);
                        Assert.NotNull(Assert.IsType<Image>(frame.Child).Source);
                        Assert.Equal(row.HasSquareLogo ? rounded : default, frame.CornerRadius);
                    });
                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    [Theory]
    [InlineData("")]
    [InlineData("?")]
    public async Task BadgeText_OfNoRow_HidesTheControl(string badgeText)
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            () =>
            {
                ChannelLogoControl control = new() { BadgeText = ChannelPresentationTable.All[0].BadgeText };

                control.BadgeText = badgeText;

                Assert.False(control.IsVisible);
                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }
}

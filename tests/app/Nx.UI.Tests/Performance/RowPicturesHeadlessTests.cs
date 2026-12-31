// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading.Tasks;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Performance;

/// <summary>The three long lists on a phone and on a computer. Writes its pictures when NX_TEST_PICTURES names a folder.</summary>
[Collection("Headless")]
public sealed class RowPicturesHeadlessTests
{
    [Theory]
    [InlineData(390, 844)]
    [InlineData(1320, 844)]
    public Task TheLists_CanBePictured(int width, int height)
        => RowCostScene.RunAsync(width, height, async (workspace, window, view) =>
        {
            Assert.NotNull(await RowCostScene.MessagesAsync(workspace, view).ConfigureAwait(true));
            await RowCostScene.SettleAsync().ConfigureAwait(true);
            ViewPictures.Save(window, $"messages-{width}");
            Assert.NotNull(await RowCostScene.ContactsAsync(workspace, window).ConfigureAwait(true));
            await RowCostScene.SettleAsync().ConfigureAwait(true);
            ViewPictures.Save(window, $"contacts-{width}");
            Assert.NotNull(await RowCostScene.CustomersAsync(workspace, window).ConfigureAwait(true));
            await RowCostScene.SettleAsync().ConfigureAwait(true);
            ViewPictures.Save(window, $"customers-{width}");
        });
}

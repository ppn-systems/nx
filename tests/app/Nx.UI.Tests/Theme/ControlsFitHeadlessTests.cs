// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nx.UI.Components.Views.Contacts;
using Nx.UI.Components.Views.Settings;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Theme;

/// <summary>Controls of one row lie beside each other and inside the width they are given.</summary>
[Collection("Headless")]
public sealed class ControlsFitHeadlessTests
{
    [Theory]
    [InlineData("friends")]
    [InlineData("groups")]
    public Task SearchSortAndFilter_DoNotCoverEachOther(string tab)
        => ShowAsync(() => tab == "friends" ? new FriendsTabView() : new GroupsTabView(), 900, view =>
        {
            Grid toolbar = view.GetVisualDescendants().OfType<Grid>()
                .First(static g => g.Children is [Border, Button, Button]);
            List<Rect> parts = [.. toolbar.Children.Where(static c => c.IsEffectivelyVisible).Select(static c => c.Bounds)];

            Assert.Equal(3, parts.Count);
            for (int i = 1; i < parts.Count; i++)
            {
                Assert.True(parts[i].Left >= parts[i - 1].Right, $"Part {i} covers the one before it: {parts[i - 1]} and {parts[i]}.");
                Assert.Equal(parts[0].Height, parts[i].Height, 0.5);
            }
        });

    [Fact]
    public Task TheThreeThemes_FitAPhone()
        => ShowAsync(static () => new ThemeSettingsView(), 328, view =>
        {
            Button[] cards = [.. view.GetVisualDescendants().OfType<Button>().Where(static b => b is not ToggleSwitch && b.IsEffectivelyVisible)];

            Assert.Equal(3, cards.Length);
            Assert.All(cards, card =>
            {
                double left = card.TranslatePoint(default, view)!.Value.X;
                Assert.True(left >= 0 && left + card.Bounds.Width <= view.Bounds.Width, $"A card reaches from {left} to {left + card.Bounds.Width}.");
            });
        });

    private static async Task ShowAsync(Func<Control> create, double width, Action<Control> body)
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            () =>
            {
                Control view = create();
                Window window = HeadlessWindows.Track(new Window { Width = width, Height = 700, Content = view });
                window.Show();
                try
                {
                    Dispatcher.UIThread.RunJobs();
                    body(view);
                }
                finally
                {
                    window.Close();
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
}

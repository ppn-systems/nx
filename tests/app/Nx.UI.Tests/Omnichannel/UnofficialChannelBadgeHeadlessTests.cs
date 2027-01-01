// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Nx.Contracts.Omnichannel;
using Nx.UI.Components.Views.Timeline;
using Nx.UI.Core.Rooms;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

[Collection("Headless")]
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "The shell and the fake session are disposed via await using.")]
public sealed class UnofficialChannelBadgeHeadlessTests
{
    [Theory]
    [InlineData(900)]
    [InlineData(360)]
    public async Task Header_ZaloConversation_ShowsTheBadgeInsideTheWindow_WithTheRiskSentence(int width)
    {
        Badge badge = await RenderAsync(ChannelKind.ZaloPersonal, width).ConfigureAwait(true);

        Assert.True(badge.Visible);
        Assert.False(string.IsNullOrWhiteSpace(badge.Label));
        Assert.Equal(badge.Risk, badge.AccessibleName);
        Assert.True(badge.Risk.Length > badge.Label.Length);
        Assert.True(badge.Left >= 0 && badge.Right <= badge.Limit && badge.Right > badge.Left, $"{badge.Left}..{badge.Right}, limit {badge.Limit} of {width}");
    }

    [Fact]
    public async Task Header_OfficialChannelAndInternalRoom_ShowNoBadge()
    {
        Assert.False((await RenderAsync(ChannelKind.FacebookPage, 900).ConfigureAwait(true)).Visible);
        Assert.False((await RenderAsync(null, 900).ConfigureAwait(true)).Visible);
    }

    private sealed record Badge(bool Visible, string Label, string Risk, string AccessibleName, double Left, double Right, double Limit);

    private static async Task<Badge> RenderAsync(ChannelKind? channel, int width)
    {
        HeadlessUnitTestSession headless = SharedHeadlessSession.Instance;
        return await headless.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero));
                AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), time, startInWorkspace: false);
                await using (shell.ConfigureAwait(true))
                {
                    FakeWorkspaceSession session = new(time);
                    await using (session.ConfigureAwait(true))
                    {
                        IReadOnlyList<ConversationRoomItem> rooms = await session.LoadRoomsAsync().ConfigureAwait(true);
                        ConversationRoomItem room = rooms.First(r => r.ExternalChannel == channel);
                        await shell.AttachSessionAsync(session).ConfigureAwait(true);
                        WorkspaceViewModel vm = shell.ActiveWorkspace!;
                        await vm.SelectRoomAsync(room.RoomId).ConfigureAwait(true);
                        vm.Navigation.IsCompactLayout = width < 600;

                        ConversationTimelineView view = new() { DataContext = vm };
                        Window window = HeadlessWindows.Track(new Window { Width = width, Height = 700, Content = view, RequestedThemeVariant = ThemeVariant.Light });
                        window.Show();
                        Dispatcher.UIThread.RunJobs();

                        Button badge = view.GetVisualDescendants().OfType<Button>().Single(static b => b.Name == "UnofficialChannelBadge");
                        double left = badge.TranslatePoint(new Point(0, 0), window)?.X ?? -1;
                        // On a phone the badge must also stay clear of the header buttons on the right.
                        Button info = view.GetVisualDescendants().OfType<Button>().Single(static b => b.Name == "MobileInfoButton");
                        double limit = info.IsEffectivelyVisible ? info.GetVisualParent()!.TranslatePoint(new Point(0, 0), window)?.X ?? -1 : width;
                        return new Badge(
                            badge.IsEffectivelyVisible,
                            vm.L.UnofficialChannelBadge,
                            vm.L.UnofficialChannelRisk,
                            AutomationProperties.GetName(badge) ?? string.Empty,
                            left,
                            left + badge.Bounds.Width,
                            limit);
                    }
                }
            },
            CancellationToken.None).ConfigureAwait(true);
    }
}

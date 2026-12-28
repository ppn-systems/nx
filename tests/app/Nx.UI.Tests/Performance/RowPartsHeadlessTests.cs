// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.UI.Components.Controls;
using Nx.UI.Components.Views;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations;
using Xunit;

namespace Nx.UI.Tests.Performance;

/// <summary>A conversation row and its avatar build only what they show, and build it when it comes.</summary>
[Collection("Headless")]
public sealed class RowPartsHeadlessTests
{
    [Fact]
    public Task APlainConversation_BuildsNoHiddenPart_AndEachPartComesAndGoes()
        => RunAsync(EmptyListSession.Chat() with { Kind = ConversationKind.Direct }, (row, item) =>
        {
            // Nothing the row holds is hidden: what it does not show was never built.
            Assert.All(row.GetVisualDescendants().OfType<PathIcon>(), static _ => Assert.Fail("a plain direct chat has no icon"));
            Assert.All(row.GetVisualDescendants().OfType<TextBlock>(), static text => Assert.True(text.IsEffectivelyVisible));
            Assert.Empty(row.GetVisualDescendants().OfType<LabelTagIconControl>());

            item.PreviewText = "xem trước";
            item.DraftPreviewText = "nháp";
            item.UnreadCount = 3;
            item.MentionCount = 1;
            item.IsMuted = true;
            item.MuteText = "đã tắt tiếng";
            item.HasPrimaryLabel = true;
            Pump();

            Assert.Contains(Texts(row), static text => text.EndsWith("nháp", StringComparison.Ordinal));
            Assert.DoesNotContain(Texts(row), static text => text.EndsWith("xem trước", StringComparison.Ordinal));
            Assert.Contains("3", Texts(row));
            Assert.Contains("@", Texts(row));
            _ = Assert.Single(row.GetVisualDescendants().OfType<PathIcon>(), static icon => "đã tắt tiếng".Equals(ToolTip.GetTip(icon)));
            _ = Assert.Single(row.GetVisualDescendants().OfType<LabelTagIconControl>());
            Assert.All(row.GetVisualDescendants().OfType<TextBlock>(), static text => Assert.True(text.IsEffectivelyVisible));

            item.DraftPreviewText = string.Empty;
            item.UnreadCount = 0;
            item.MentionCount = 0;
            item.IsMuted = false;
            item.HasPrimaryLabel = false;
            item.IsMarkedUnread = true;
            item.PreviewText = "chào";
            Pump();

            Assert.DoesNotContain(Texts(row), static text => text.EndsWith("nháp", StringComparison.Ordinal));
            Assert.DoesNotContain("@", Texts(row));
            Assert.Contains(Texts(row), static text => text.EndsWith("chào", StringComparison.Ordinal));
            Assert.Empty(row.GetVisualDescendants().OfType<PathIcon>());
            Assert.Empty(row.GetVisualDescendants().OfType<LabelTagIconControl>());
            Border unreadDot = Assert.Single(row.GetVisualDescendants().OfType<Border>(), static dot => dot.Width == 8 && dot.Height == 8 && dot.IsEffectivelyVisible);
            Assert.Equal(new LocalizationService().ConversationUnreadDotAutomationName, AutomationProperties.GetName(unreadDot));
        });

    [Fact]
    public Task APinnedOverseenGroup_ShowsItsThreeIcons()
        => RunAsync(EmptyListSession.Chat() with { IsPinned = true, IsOverseeReadOnly = true, IsGroup = true, ManagedUnitKind = OrganizationUnitKind.Class }, (row, item) =>
        {
            Assert.True(item.IsGroup);
            Assert.NotEmpty(item.UnitBadgeText);
            Assert.Contains(item.UnitBadgeText, Texts(row));
            Assert.Equal(3, row.GetVisualDescendants().OfType<PathIcon>().Count(static icon => icon.IsEffectivelyVisible));
            Assert.Equal(3, row.GetVisualDescendants().OfType<PathIcon>().Count());
        });

    [Fact]
    public async Task AnAvatar_BuildsItsBadgesOnlyWhenItHasThem()
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            () =>
            {
                AvatarBadgeControl avatar = new() { Initials = "AB", AvatarSize = 44 };
                Window window = HeadlessWindows.Track(new Window { Width = 200, Height = 200, Content = avatar });
                window.Show();
                try
                {
                    Pump();
                    Assert.Null(Part(avatar, "ChannelBadgeHost"));
                    Assert.Null(Part(avatar, "AdminKeyBadge"));

                    ChannelPresentation channel = ChannelPresentationTable.For(ChannelKind.ZaloPersonal);
                    SolidColorBrush brush = new(Colors.Blue);
                    window.Resources[channel.BadgeBrushKey] = brush;
                    string zalo = channel.BadgeText;
                    avatar.ChannelBadgeText = zalo;
                    avatar.ShowAdminKey = true;
                    Pump();

                    Control host = Part(avatar, "ChannelBadgeHost")!;
                    Assert.True(host.IsEffectivelyVisible);
                    Assert.Equal(19, host.Bounds.Width);
                    Assert.NotNull(Part(avatar, "AdminKeyBadge"));
                    Image logo = Assert.IsType<Image>(Part(avatar, "ChannelLogoImage"));
                    Assert.Equal(avatar.HasChannelBadgeImage, logo.IsEffectivelyVisible);
                    Assert.Same(avatar.ChannelBadgeBitmap, logo.Source);
                    Assert.Equal(avatar.ChannelBadgeCornerRadius, ((Border)host).CornerRadius);

                    // With a logo the lettered badge is not drawn over it.
                    Assert.True(avatar.HasChannelBadgeImage);
                    Assert.True(Assert.IsType<Border>(Part(avatar, "ChannelImageBorder")).IsVisible);
                    Border lettered = Assert.IsType<Border>(Part(avatar, "ChannelTextBorder"));
                    Assert.False(lettered.IsVisible);
                    Assert.Same(brush, lettered.Background);

                    // A badge no platform owns has no logo: its letters show instead.
                    avatar.ChannelBadgeText = "?";
                    Pump();
                    Assert.False(Assert.IsType<Border>(Part(avatar, "ChannelImageBorder")).IsVisible);
                    Assert.True(Assert.IsType<Border>(Part(avatar, "ChannelTextBorder")).IsVisible);
                    Assert.Equal("?", Assert.IsType<TextBlock>(Part(avatar, "ChannelBadgeLabel")).Text);
                    avatar.ChannelBadgeText = zalo;
                    Pump();

                    avatar.AvatarSize = 64;
                    Pump();
                    Assert.Equal(24, Part(avatar, "ChannelBadgeHost")!.Bounds.Width);

                    avatar.ChannelBadgeText = string.Empty;
                    avatar.ShowAdminKey = false;
                    Pump();
                    Assert.Null(Part(avatar, "ChannelBadgeHost"));
                    Assert.Null(Part(avatar, "AdminKeyBadge"));
                }
                finally
                {
                    window.Close();
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);

    private static Control? Part(Visual root, string name)
        => root.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == name);

    private static string[] Texts(Visual row)
        => [.. row.GetVisualDescendants().OfType<TextBlock>().Select(static text => text.Inlines is { Count: > 0 } runs
            ? string.Concat(runs.OfType<Run>().Select(static run => run.Text))
            : text.Text ?? string.Empty)];

    private static void Pump()
    {
        for (int i = 0; i < 4; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        }
    }

    private static async Task RunAsync(ConversationRoomItem room, Action<ListBoxItem, ConversationListItemViewModel> test)
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                EmptyListSession server = new();
                server.Served(room);
                WorkspaceViewModel vm = server.Create();
                await using (vm.ConfigureAwait(true))
                {
                    ConversationListView view = new() { DataContext = vm };
                    Window window = HeadlessWindows.Track(new Window { Width = 360, Height = 600, Content = view });
                    window.Show();
                    try
                    {
                        await vm.InitializeAsync().ConfigureAwait(true);
                        Pump();
                        ListBox list = view.GetVisualDescendants().OfType<ListBox>().First(static l => l.Name == "ConversationsListBox");
                        ListBoxItem row = list.GetVisualDescendants().OfType<ListBoxItem>().Single();
                        test(row, Assert.IsType<ConversationListItemViewModel>(row.DataContext));
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }
}

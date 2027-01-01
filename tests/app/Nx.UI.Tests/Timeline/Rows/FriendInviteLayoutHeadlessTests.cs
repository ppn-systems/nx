// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using NSubstitute;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.UI.Components.Controls;
using Nx.UI.Components.Views.Conversations;
using Nx.UI.Components.Views.Timeline;
using Nx.UI.Components.Views.Timeline.Rows;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Timeline.Rows;

/// <summary>The card and the mark fit a phone and a desk, with a long name and a long greeting.</summary>
[Collection("Headless")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The window is closed by the test and NSubstitute doubles hold nothing.")]
public sealed class FriendInviteLayoutHeadlessTests
{
    private const string LongName = "Nguyễn Thị Minh Khai — Phòng Đào tạo và Công tác sinh viên khu vực phía Bắc";
    private static readonly string s_greeting = string.Concat(Enumerable.Repeat("Chào shop, mình muốn kết bạn để hỏi về khóa học cho cả nhóm. ", 8));
    private static readonly Guid s_message = Guid.Parse("01930000-0000-7000-8000-0000000000b1");
    private static readonly DateTimeOffset s_now = new(2026, 12, 23, 8, 0, 0, TimeSpan.Zero);

    private static Task<WorkspaceViewModel> OpenAsync(ChannelFriendInviteState state, ChannelFriendInviteNote note, bool compact)
    {
        IWorkspaceSession session = Substitute.For<IWorkspaceSession, IChannelFriendInviteWorkspaceSession>();
        _ = session.OmnichannelPermissions.Returns(FakeWorkspaceData.AllPermissions);
        _ = ((IChannelFriendInviteWorkspaceSession)session).CanAnswerChannelFriendInvites.Returns(true);
        ChatMessageItem asking = new()
        {
            MessageId = s_message,
            RoomId = PhoneRoom.Room,
            RoomSeq = 1,
            SenderId = Guid.Parse("01930000-0000-7000-8000-0000000000b2"),
            SenderName = LongName,
            IsFromCustomer = true,
            Body = s_greeting,
            CreatedAtUtc = s_now,
            FriendInvite = new ChannelFriendInviteItem(state, note, s_now),
        };
        return PhoneRoom.OpenAsync([asking], compact, session, static room => room with
        {
            Section = WorkspaceSection.Omnichannel,
            Kind = ConversationKind.ExternalCustomer,
            ExternalChannel = ChannelKind.ZaloPersonal,
            Title = LongName,
            IsCustomerStranger = true,
        });
    }

    private static void Pump()
    {
        for (int i = 0; i < 8; i++)
        {
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        }
    }

    private static Rect Within(Control control, Visual root) => new(control.TranslatePoint(default, root)!.Value, control.Bounds.Size);

    [Theory]
    [InlineData(320, ChannelFriendInviteState.Waiting, ChannelFriendInviteNote.OutcomeUnknown)]
    [InlineData(360, ChannelFriendInviteState.Waiting, ChannelFriendInviteNote.None)]
    [InlineData(412, ChannelFriendInviteState.Waiting, ChannelFriendInviteNote.Refused)]
    [InlineData(1320, ChannelFriendInviteState.Waiting, ChannelFriendInviteNote.None)]
    [InlineData(360, ChannelFriendInviteState.Accepting, ChannelFriendInviteNote.None)]
    [InlineData(360, ChannelFriendInviteState.Declining, ChannelFriendInviteNote.None)]
    [InlineData(360, ChannelFriendInviteState.Accepted, ChannelFriendInviteNote.None)]
    [InlineData(360, ChannelFriendInviteState.Declined, ChannelFriendInviteNote.None)]
    [InlineData(360, ChannelFriendInviteState.NoLongerOpen, ChannelFriendInviteNote.None)]
    public async Task TheCard_FitsTheList_WithTargetsAndTextLargeEnough(int width, ChannelFriendInviteState state, ChannelFriendInviteNote note)
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                WorkspaceViewModel vm = await OpenAsync(state, note, width < 1000).ConfigureAwait(true);
                await using (vm.ConfigureAwait(true))
                {
                    ConversationTimelineView view = new() { DataContext = vm };
                    Window window = HeadlessWindows.Track(new Window { Width = width, Height = 700, Content = view }).Themed();
                    window.Show();
                    try
                    {
                        Pump();
                        ListBox list = view.GetVisualDescendants().OfType<ListBox>().First(static l => l.Name == "TimelineListBox");
                        FriendInviteView card = view.GetVisualDescendants().OfType<FriendInviteView>().Single();
                        Border frame = card.GetVisualDescendants().OfType<Border>().Single(static b => b.Name == "FriendInviteCardFrame");
                        Rect framed = Within(frame, list);

                        Assert.True(framed.Width <= 340.5, $"card {framed.Width}");
                        Assert.True(framed.Left >= 0 && framed.Right <= list.Bounds.Width + 0.5, $"card {framed} in {list.Bounds.Width}");
                        foreach (Button button in card.GetVisualDescendants().OfType<Button>().Where(static b => b.IsEffectivelyVisible))
                        {
                            Assert.True(button.Bounds.Height >= 44, $"{button.Name} {button.Bounds.Height}");
                            Rect placed = Within(button, frame);
                            Assert.True(placed.Left >= 0 && placed.Right <= frame.Bounds.Width + 0.5, $"{button.Name} {placed}");
                        }

                        Assert.All(card.GetVisualDescendants().OfType<TextBlock>().Where(static t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text)),
                            static t => Assert.True(t.FontSize >= 12 || t.FindAncestorOfType<AvatarBadgeControl>() is not null, $"{t.Text} {t.FontSize}"));
                        TextBlock line = card.GetVisualDescendants().OfType<TextBlock>().Single(static t => t.Name == "FriendInviteLine");
                        Assert.True(line.TextLayout.TextLines.Count <= 6);
                        ViewPictures.Save(window, $"friend-invite-{width}-{state}-{note}");
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);

    [Theory]
    [InlineData(320)]
    [InlineData(360)]
    [InlineData(412)]
    [InlineData(1320)]
    public async Task TheMarkInTheInbox_KeepsItsWidth_AndTheNameShortens(int width)
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                WorkspaceViewModel vm = await OpenAsync(ChannelFriendInviteState.Waiting, ChannelFriendInviteNote.None, width < 1000).ConfigureAwait(true);
                await using (vm.ConfigureAwait(true))
                {
                    await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
                    ConversationListView view = new() { DataContext = vm };
                    // The desk gives the list its own column.
                    Window window = HeadlessWindows.Track(new Window { Width = width < 1000 ? width : 320, Height = 700, Content = view }).Themed();
                    window.Show();
                    try
                    {
                        Pump();
                        Border pill = view.GetVisualDescendants().OfType<Border>().Single(static b => b.Name == "StrangerPill" && b.IsEffectivelyVisible);
                        DockPanel title = pill.FindAncestorOfType<DockPanel>()!;
                        TextBlock name = title.Children.OfType<TextBlock>().Single();
                        TextBlock words = pill.GetVisualDescendants().OfType<TextBlock>().Single();

                        Assert.Equal(vm.L.Get("CustomerStrangerPill"), words.Text);
                        Assert.True(words.FontSize >= 12);
                        Assert.True(words.Bounds.Width >= words.DesiredSize.Width - 0.5);
                        Assert.True(Within(pill, window).Right <= window.ClientSize.Width);
                        Assert.True(Within(name, window).Right <= Within(pill, window).Left + 0.5);
                        Assert.Contains(name.TextLayout.TextLines, static l => l.HasCollapsed);
                        ViewPictures.Save(window, $"friend-invite-list-{width}");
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

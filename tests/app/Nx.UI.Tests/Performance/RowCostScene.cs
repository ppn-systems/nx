// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NSubstitute;
using Nx.Contracts.Omnichannel;
using Nx.Shell.Platform;
using Nx.Shell.Theme;
using Nx.UI.Components.Views.Contacts;
using Nx.UI.Components.Views.Conversations;
using Nx.UI.Components.Views.Customers.Book;
using Nx.UI.Components.Views.Shell;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Scenes;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;

namespace Nx.UI.Tests.Performance;

/// <summary>
/// The real app at one window size with long invented lists: messages of colleagues with pictures, friends and the
/// customers of the book. For the cost of a row and for the pictures of a pull request.
/// </summary>
internal static class RowCostScene
{
    private static readonly string[] s_bodies =
    [
        "Dạ", "Chiều nay cả nhóm họp ở phòng 204 nhé", "Em gửi anh bảng báo giá mới, anh xem giúp em mục 3 và mục 7 rồi phản hồi trước 5 giờ chiều nha anh",
        "Ok, cảm ơn bạn nhiều", "Xem link này nha https://example.test/bao-gia", "Đã nhận", "Mai mình đi công tác, có gì mọi người nhắn trong nhóm giúp mình",
    ];

    public static Task RunAsync(double width, double height, Func<WorkspaceViewModel, Window, AppShellView, Task> body)
        => SharedHeadlessSession.Instance.Dispatch(async () =>
        {
            SectionScene scene = new(12, 2, 400, new UIDispatcher(), Picture());
            Fill(scene);
            AppShellViewModel shell = FakeWorkspaceShell.Create(new UIDispatcher(), startInWorkspace: false);
            await shell.AttachSessionAsync(scene.Session).ConfigureAwait(true);
            WorkspaceViewModel workspace = shell.ActiveWorkspace!;
            AppShellView view = new() { DataContext = shell };
            Window window = HeadlessWindows.Track(new Window { Width = width, Height = height });
            window.Styles.Add(new ClientStyles());
            window.Content = view;
            window.Show();
            Pump();
            await body(workspace, window, view).ConfigureAwait(true);
            window.Close();
            await shell.DisposeAsync().ConfigureAwait(true);
            return true;
        }, CancellationToken.None);

    /// <summary>The chat list alone, with many conversations.</summary>
    public static Task RunListAsync(int rooms, double width, Func<Action, ListBox, Window, Task> body)
        => SharedHeadlessSession.Instance.Dispatch(async () =>
        {
            SectionScene scene = new(rooms, 0, 1, new UIDispatcher(), Picture());
            await using (scene.ConfigureAwait(true))
            {
                await scene.Workspace.InitializeAsync().ConfigureAwait(true);
                scene.Workspace.Navigation.IsCompactLayout = width < 700;
                Window window = HeadlessWindows.Track(new Window { Width = width, Height = 844 });
                window.Styles.Add(new ClientStyles());
                ConversationListView view = new() { DataContext = scene.Workspace };
                _ = window.Themed();
                window.Content = view;
                window.Show();
                Pump();
                ListBox list = Named(view, "ConversationsListBox");
                try
                {
                    await body(() => Pump(), list, window).ConfigureAwait(true);
                }
                finally
                {
                    window.Close();
                }
            }

            return true;
        }, CancellationToken.None);

    public static void Pump(int frames = 8)
    {
        for (int i = 0; i < frames; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        }
    }

    public static async Task<ListBox> MessagesAsync(WorkspaceViewModel workspace, AppShellView view)
    {
        await workspace.SelectRoomAsync(SectionScene.InternalId(0)).ConfigureAwait(true);
        Pump();
        return Named(view, "TimelineListBox");
    }

    public static async Task<ListBox> ContactsAsync(WorkspaceViewModel workspace, Window window)
    {
        await workspace.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Contacts).ConfigureAwait(true);
        await workspace.Contacts.RefreshAsync().ConfigureAwait(true);
        return Show(window, new FriendsTabView { DataContext = workspace }, "FriendsListBox");
    }

    public static async Task<ListBox> CustomersAsync(WorkspaceViewModel workspace, Window window)
    {
        await workspace.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
        workspace.Customers.ShowBookCommand.Execute(null);
        await workspace.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Crm).ConfigureAwait(true);
        return Show(window, new CustomerBookView { DataContext = workspace }, "BookRows");
    }

    private static ListBox Show(Window window, Control view, string list)
    {
        UserControl host = new() { Content = view };
        host.Classes.Set("phone", window.Width < 700);
        window.Content = host.Themed(window);
        Pump();
        return Named(view, list);
    }

    private static UserControl Themed(this UserControl host, Window window)
    {
        if (window.Resources.MergedDictionaries.Count == 0)
        {
            _ = window.Themed();
        }

        return host;
    }

    public static ListBox Named(Visual root, string name)
        => root.GetVisualDescendants().OfType<ListBox>().First(l => l.Name == name && l.IsEffectivelyVisible);

    private static void Fill(SectionScene scene)
    {
        Guid[] senders = [.. Enumerable.Range(3, 3).Select(static n => Guid.Parse($"01930000-0000-7000-8000-00000000000{n}"))];
        string[] names = ["Nguyễn Minh Khai", "Trần Bảo", "Lê Thu"];
        ConversationMemberItem[] members = [.. senders.Select((id, i) => new ConversationMemberItem { MemberId = id, DisplayName = names[i], AvatarObjectId = Guid.CreateVersion7() })];
        _ = scene.Session.LoadCachedMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>(members));
        _ = scene.Session.LoadMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>(members));
        for (int i = 0; i < 400; i++)
        {
            int k = i;
            scene.Change(SectionScene.InternalId(0), i, message =>
            {
                int who = k % 3;
                message = message with { Body = s_bodies[k % s_bodies.Length], IsMine = k % 5 is 1 or 2, SenderId = senders[who], SenderName = names[who] };
                if (k % 9 == 4)
                {
                    message = message with { QuoteReply = new QuoteReplyPreview(Guid.CreateVersion7(), "Trần Bảo", s_bodies[1]) };
                }

                return k % 7 == 3 ? message with { Reactions = [new ReactionSummaryItem("👍", 3, false)] } : message;
            });
        }

        FriendContactItem[] friends = [.. Enumerable.Range(1, 200).Select(i => new FriendContactItem
        {
            MemberId = new Guid(i, 0, 0, new byte[8]),
            DisplayName = $"{(char)('A' + (i / 9))} Nguyễn {i:D3}",
            Email = $"u{i}@example.test",
            AvatarColorIndex = i % 6,
        })];
        _ = scene.Session.Contacts.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new ContactsSnapshot { Friends = friends }));
        FakeCustomerBook book = new();
        for (int i = 0; i < 200; i++)
        {
            book.Customers.Add(new CustomerBookRow
            {
                ContactId = new Guid(i + 1, 1, 0, new byte[8]),
                Name = $"Khách {i:D3}",
                MaskedPhone = "•••567",
                Channels = [ChannelKind.ZaloPersonal],
                AssigneeIds = [],
                TimesBought = 2,
                LastPurchaseAtUtc = SectionScene.Now.AddDays(-3),
                LastMessageAtUtc = SectionScene.Now.AddHours(-1),
            });
        }

        _ = scene.Session.CustomerBook.Returns(book);
        _ = scene.Session.CustomerCareClient.Returns(new FakeCustomerCareClient());
    }

    // Two plain halves, so that a picture is seen to be the picture and resampling changes next to nothing.
    private static byte[] Picture()
    {
        using RenderTargetBitmap bitmap = new(new PixelSize(96, 96));
        using (DrawingContext context = bitmap.CreateDrawingContext())
        {
            context.FillRectangle(Brushes.SeaGreen, new Rect(0, 0, 96, 96));
            context.FillRectangle(Brushes.Gold, new Rect(0, 48, 96, 48));
        }

        using MemoryStream stream = new();
        bitmap.Save(stream, new PngBitmapEncoderOptions());
        return stream.ToArray();
    }
}

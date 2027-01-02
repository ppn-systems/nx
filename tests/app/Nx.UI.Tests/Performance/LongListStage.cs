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
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Contracts.Omnichannel.FollowUps;
using Nx.Shell.Platform;
using Nx.Shell.Theme;
using Nx.UI.Components.Controls.Lists;
using Nx.UI.Components.Views.Contacts;
using Nx.UI.Components.Views.Customers;
using Nx.UI.Components.Views.Customers.Pipelines;
using Nx.UI.Components.Views.Details;
using Nx.UI.Components.Views.Rooms;
using Nx.UI.Components.Views.Timeline.Dialogs;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.Scenes;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations.NewChat;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.Rooms.Details;
using Nx.UI.ViewModels.Workspace.Timeline.Forwarding;

namespace Nx.UI.Tests.Performance;

/// <summary>One long list of contacts, customers, members or a dialog on a screen, with invented rows.</summary>
internal sealed class LongListStage
{
    private readonly string _kind;

    private LongListStage(string kind, SectionScene scene, WorkspaceViewModel workspace, Window window, Control view)
    {
        _kind = kind;
        this.Scene = scene;
        this.Workspace = workspace;
        this.Window = window;
        this.View = view;
    }

    public SectionScene Scene { get; }

    public WorkspaceViewModel Workspace { get; }

    public Window Window { get; }

    public Control View { get; }

    // What the account of the scene has; a test changes it and refreshes.
    public List<FriendContactItem> Friends { get; } = [];

    // "closed" is the column of the deals won, beside the ones of the steps.
    public RowListBox List => this.View.GetVisualDescendants().OfType<RowListBox>()
        .Where(l => l.IsEffectivelyVisible && l.ItemCount > 0
            && (_kind != "closed" || l.FindAncestorOfType<ClosedDealsColumnView>() is not null))
        .OrderByDescending(static l => l.ItemCount).First();

    private bool HasRows => this.View.GetVisualDescendants().OfType<RowListBox>()
        .Any(l => l.IsEffectivelyVisible && l.GetRealizedContainers().Any()
            && (_kind != "closed" || l.FindAncestorOfType<ClosedDealsColumnView>() is not null));

    public RowStackPanel Panel => this.List.GetVisualDescendants().OfType<RowStackPanel>().Single();

    // The list's own, or the one around a list that has none.
    public ScrollViewer Scroll
    {
        get
        {
            RowListBox list = this.List;
            return list.IsPlain
                ? list.GetVisualAncestors().OfType<ScrollViewer>().First(static s => s.Extent.Height > s.Viewport.Height + 1)
                : list.GetVisualDescendants().OfType<ScrollViewer>().First();
        }
    }

    public IEnumerable<Control> Pooled => this.Panel.Children.Where(static c => !c.IsVisible);

    public static Control Tree(Control container) => ((ContentControl)container).Presenter!.Child!;

    public void Pump()
    {
        for (int i = 0; i < 10; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        }
    }

    // To the end and back, a third of a screen at a time; every row tree that showed an item is added to `trees`.
    public void Sweep(HashSet<Control> trees)
    {
        this.Seen(trees);
        ScrollViewer scroll = this.Scroll;
        foreach (int direction in new[] { 1, -1 })
        {
            for (int steps = 0; steps < 2000; steps++)
            {
                double y = scroll.Offset.Y;
                scroll.Offset = scroll.Offset.WithY(Math.Clamp(y + (direction * 280), 0, Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height)));
                this.Pump();
                this.Seen(trees);
                if (Math.Abs(scroll.Offset.Y - y) < 0.5)
                {
                    break;
                }
            }
        }
    }

    public void Seen(HashSet<Control> trees)
    {
        foreach (Control container in this.List.GetRealizedContainers())
        {
            _ = trees.Add(Tree(container));
        }
    }

    // Shows `kind` at `width`, and hands it to `test`.
    public static Task ShowAsync(string kind, int width, Func<LongListStage, Task> test)
        => SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                SectionScene scene = new(kind == "groups" ? 300 : 12, 2, 1, new UIDispatcher(), Picture());
                await using (scene.ConfigureAwait(true))
                {
                    List<FriendContactItem> friends = [.. Enumerable.Range(1, 500).Select(Friend)];
                    Fill(scene, friends);
                    WorkspaceViewModel workspace = new(scene.Session, new UIDispatcher(), new LocalizationService(), new FakeFilePickerService(), scene.Time);
                    await workspace.InitializeAsync().ConfigureAwait(true);
                    workspace.Navigation.IsCompactLayout = width < 700;
                    Window window = HeadlessWindows.Track(new Window { Width = width, Height = 844 });
                    window.Styles.Add(new ClientStyles());
                    _ = window.Themed();
                    Control view = await OpenAsync(kind, workspace).ConfigureAwait(true);
                    UserControl host = new() { Content = view };
                    host.Classes.Set("phone", width < 700);
                    LongListStage stage = new(kind, scene, workspace, window, view);
                    stage.Friends.AddRange(friends);
                    _ = scene.Session.Contacts.LoadContactsAsync(Arg.Any<CancellationToken>())
                        .Returns(_ => Task.FromResult(new ContactsSnapshot { Friends = [.. stage.Friends] }));
                    window.Content = host;
                    window.Show();
                    try
                    {
                        stage.Pump();
                        Populate(kind, workspace);
                        // The rows come after what the screen loads.
                        using (CancellationTokenSource bound = new(TimeSpan.FromSeconds(30)))
                        {
                            while (!stage.HasRows)
                            {
                                await Task.Delay(5, bound.Token).ConfigureAwait(true);
                                stage.Pump();
                            }
                        }

                        await test(stage).ConfigureAwait(true);
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            CancellationToken.None);

    public static FriendContactItem Friend(int number)
        => new()
        {
            MemberId = new Guid(number, 0, 0, new byte[8]),
            DisplayName = $"{(char)('A' + (number / 20))} Nguyễn {number:D3}",
            Email = $"u{number}@example.test",
            AvatarColorIndex = number % 6,
            AvatarBytes = number % 2 == 0 ? Picture() : null,
        };

    private static async Task<Control> OpenAsync(string kind, WorkspaceViewModel workspace)
    {
        switch (kind)
        {
            case "friends":
            case "groups":
                await workspace.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Contacts).ConfigureAwait(true);
                await workspace.Contacts.RefreshAsync().ConfigureAwait(true);
                return kind == "friends" ? new FriendsTabView { DataContext = workspace } : new GroupsTabView { DataContext = workspace };
            case "members":
            case "hits":
                await workspace.SelectRoomAsync(SectionScene.InternalId(0)).ConfigureAwait(true);
                _ = await workspace.Room.RoomMembers.ReloadAsync().ConfigureAwait(true);
                workspace.Room.DetailsDrawer.SubPane = kind == "members" ? DetailsSubPane.Members : DetailsSubPane.SearchInChat;
                return new ConversationDetailsView { DataContext = workspace };
            case "candidates":
                return new AddRoomMembersDialogView { DataContext = workspace.Room.AddMembersDialog };
            case "share":
                return new ShareMessageDialogView { DataContext = workspace.MessageTimeline.ShareDialog };
            default:
                if (kind == "book")
                {
                    workspace.Customers.ShowBookCommand.Execute(null);
                }
                else if (kind == "column")
                {
                    workspace.Customers.ShowListCommand.Execute(null);
                }
                else
                {
                    workspace.Customers.ShowBoardCommand.Execute(null);
                }

                await workspace.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Crm).ConfigureAwait(true);
                return new CustomerSectionView { DataContext = workspace };
        }
    }

    // The rows of a list that no server call of the scene fills.
    private static void Populate(string kind, WorkspaceViewModel workspace)
    {
        switch (kind)
        {
            case "hits":
                workspace.MessageTimeline.InChatSearch.Results.ReplaceAll(Enumerable.Range(1, 300).Select(static i => new RoomSearchHitViewModel(
                    SectionScene.InternalId(0), new Guid(i, 4, 0, new byte[8]), i, $"Người gửi {i:D3}", $"tìm thấy {i:D3}", "08:00", static (_, _, _) => { })));
                break;
            case "candidates":
                workspace.Room.AddMembersDialog.IsOpen = true;
                workspace.Room.AddMembersDialog.Candidates.ReplaceAll(Enumerable.Range(1, 300).Select(static i => new AddMemberCandidateViewModel(
                    new Guid(i, 5, 0, new byte[8]), $"Đồng nghiệp {i:D3}", "Nhân viên", i == 2, "Đã tham gia", static () => { })));
                break;
            case "share":
                workspace.MessageTimeline.ShareDialog.IsOpen = true;
                workspace.MessageTimeline.ShareDialog.FilteredTargets.ReplaceAll(Enumerable.Range(1, 300).Select(static i => new ShareTargetItemViewModel(
                    new Guid(i, 6, 0, new byte[8]), ConversationKind.PrivateChannel, $"Nơi nhận {i:D3}", "NN", i % 6, static () => { })));
                break;
            default:
                break;
        }
    }

    private static void Fill(SectionScene scene, List<FriendContactItem> friends)
    {
        _ = scene.Session.Contacts.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new ContactsSnapshot { Friends = [.. friends] }));
        ConversationMemberItem[] members = [.. Enumerable.Range(1, 300).Select(static i => new ConversationMemberItem
        {
            MemberId = new Guid(i, 2, 0, new byte[8]),
            DisplayName = $"Thành viên {i:D3}",
            Role = i == 1 ? RoomMemberRole.Owner : i % 7 == 0 ? RoomMemberRole.Moderator : RoomMemberRole.Member,
        })];
        _ = scene.Session.LoadCachedMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>(members));
        _ = scene.Session.LoadMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>(members));
        FakeCustomerBook book = new();
        for (int i = 0; i < 500; i++)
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
        FakeCustomerCareClient care = new();
        static CustomerListEntry Entry(int i)
        {
            Guid contact = new(i + 1, 3, 0, new byte[8]);
            return new(
                $"Khách {i:D3}", Guid.Empty, ChannelKind.ZaloPersonal, [],
                new CustomerDeal(contact, contact, FakeCustomerCareClient.New, string.Empty, 1_000_000, DealOutcome.Open, DealLostReason.None, null, 1),
                i % 3 == 0 ? new CustomerTask(contact, contact, Guid.Empty, FollowUpKind.Call, string.Empty, SectionScene.Now.AddDays(1), 1, null) : null,
                new CustomerListKey(contact, false, 0));
        }

        CustomerListEntry[] many = [.. Enumerable.Range(0, 500).Select(Entry)];
        care.Page = (request, _) => new(OpStatus.Ok, request.StageId == Guid.Empty || request.StageId == FakeCustomerCareClient.New ? many : [], null);
        care.Won.AddRange(many.Take(100));
        _ = scene.Session.CustomerCareClient.Returns(care);
    }

    private static byte[] Picture()
    {
        using RenderTargetBitmap bitmap = new(new PixelSize(96, 96));
        using (DrawingContext context = bitmap.CreateDrawingContext())
        {
            context.FillRectangle(Brushes.SeaGreen, new Rect(0, 0, 96, 96));
        }

        using MemoryStream stream = new();
        bitmap.Save(stream, new PngBitmapEncoderOptions());
        return stream.ToArray();
    }
}

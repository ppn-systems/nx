using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Nx.UI.Components.Views;
using Nx.UI.Components.Views.Composer;
using Nx.UI.Components.Views.Customers;
using Nx.UI.Components.Views.Timeline;
using Nx.UI.Core.Models;
using Nx.UI.Core.Platform;
using Nx.UI.Showcase;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline;
using static H;

static class Scenes
{
    static AppShellViewModel S = null!;
    static ShowcaseWorkspaceSession Sess = null!;
    static WorkspaceViewModel V => S.ActiveWorkspace!;
    static readonly Guid Zalo = Guid.Parse("01930000-0000-7000-8000-000000002001");

    static void Light() { S.Settings.Theme = ThemePreference.Light; Pump(150); }
    static void Dark() { S.Settings.Theme = ThemePreference.Dark; Pump(150); }
    static void Both(string n) { Shot(n + "-light"); Dark(); Shot(n + "-dark"); Light(); }

    static void Do(string what, Action a)
    {
        try { a(); }
        catch (Exception e) { Console.WriteLine($"FAILED {what}: {e.GetType().Name} {e.Message}\n{string.Join('\n', (e.StackTrace ?? "").Split('\n').Take(4))}"); }
        Life.Bars.Children.RemoveAll([.. Life.Bars.Children.Where(static c => c.Name == "kb")]);
    }

    static void Go(WorkspaceSection s) { V.BackToConversationListCommand.Execute(null); V.SwitchSectionCommand.Execute(s); Pump(500); }
    static void Open(Guid room, WorkspaceSection s = WorkspaceSection.InternalChat)
    {
        if (V.Navigation.IsMobileConversationOpen) { V.BackToConversationListCommand.Execute(null); }
        if (V.Navigation.ActiveSection != s) { V.SwitchSectionCommand.Execute(s); }
        Pump(300);
        V.ConversationList.SelectedConversation = V.ConversationList.Conversations.First(c => c.RoomId == room);
        Pump(700);
    }
    static ScrollViewer Timeline => Named<ListBox>("TimelineListBox").GetVisualDescendants().OfType<ScrollViewer>().First();
    static void ScrollTo(double part)
    {
        for (int i = 0; i < 6; i++) { Timeline.Offset = new Vector(0, (Timeline.Extent.Height - Timeline.Viewport.Height) * part); Pump(120); }
    }
    static void ScrollTop()
    {
        ListBox l = Named<ListBox>("TimelineListBox");
        for (int i = 0; i < 6; i++) { l.ScrollIntoView(0); Pump(120); }
        Console.WriteLine($"top {Timeline.Offset} of {Timeline.Extent}: {string.Join(", ", l.Items.Take(5).Select(static x => x!.GetType().Name))}; first {string.Join(", ", l.GetRealizedContainers().Take(4).Select(c => $"{l.IndexFromContainer(c)}@{c.Bounds.Y}h{c.Bounds.Height}"))}");
    }
    static MessageEntryViewModel Row(Func<MessageEntryViewModel, bool> f) => V.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().First(f);
    static void HoldBubble(MessageEntryViewModel row)
    {
        Control r = All<Border>().First(b => ReferenceEquals(b.DataContext, row) && b.Name == "Bubble" && b.IsEffectivelyVisible);
        Control host = (Control)r.GetVisualAncestors().First(a => a is IncomingMessageRow or OutgoingMessageRow);
        foreach (Nx.UI.Components.Controls.PointerPart p in host.GetVisualDescendants().OfType<Nx.UI.Components.Controls.PointerPart>().ToList()) { _ = p.Reach(); }
        Pump(100); OverlayPopups();
        Rect vis = new(r.TranslatePoint(default, W)!.Value, r.Bounds.Size);
        Hold(r);
        MessageActionsBar? bar = host.GetVisualDescendants().OfType<MessageActionsBar>().FirstOrDefault();
        FlyoutBase? fly = bar?.GetVisualDescendants().OfType<Button>().FirstOrDefault(static b => b.Name == "MoreButton")?.Flyout;
        Console.WriteLine($"hold {vis} bar={bar is not null} actions={row.HasMessageActions} open={fly?.IsOpen}");
        if (fly is { IsOpen: false } && bar is not null) { bool ok = bar.ShowBubbleMenu(r, byFinger: true); Pump(300); Console.WriteLine($"  direct {ok} open={fly.IsOpen}"); }
    }

    static void Keyboard(double h)
    {
        Root.CoverWithKeyboard(new Rect(0, W.Height - h, W.Width, h));
        Life.Bars.Children.Add(new Border
        {
            Name = "kb", Height = h, VerticalAlignment = VerticalAlignment.Bottom, Background = Brushes.Silver,
            Child = new TextBlock { Text = "(system keyboard)", FontFamily = Root.FontFamily, Foreground = Brushes.DimGray, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        });
        Pump(400);
    }
    static void NoKeyboard() { Root.CoverWithKeyboard(default); Life.Bars.Children.RemoveAll([.. Life.Bars.Children.Where(static c => c.Name == "kb")]); Pump(200); }

    public static void Run(AppShellViewModel shell)
    {
        S = shell;
        Light();
        PinnedServerEndpoint server = new() { HostKey = "chat.example.test:443", WebSocketUrl = "wss://chat.example.test/ws/", ServerPublicKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90" };
        Do("signin", () =>
        {
            Both("shell-01-server");
            S.ChooseServer.PendingTofuServer = server; Shot("shell-02-server-confirm-light"); S.ChooseServer.PendingTofuServer = null;
            S.ChooseServer.PinnedServer = server; Pump();
            Both("shell-03-signin");
            S.ChooseServer.EmailInput = "thanh-vien@example.test"; S.ChooseServer.PasswordInput = "matkhau-mau";
            Size(360, 740); Shot("shell-04-signin-filled-360-light"); Size(390, 844);
        });

        ShowcaseWorkspaceSession none = new();
        Seed.Fill(none); Seed.Empty(none);
        _ = shell.AttachSessionAsync(none);
        Pump(1200);
        Do("empty", () =>
        {
            Shot("lists-01-chats-empty-light");
            Go(WorkspaceSection.Omnichannel); Shot("lists-02-inbox-empty-light");
        });

        Sess = new(); Seed.Fill(Sess);
        _ = shell.AttachSessionAsync(Sess);
        Pump(1200);
        Go(WorkspaceSection.InternalChat);

        Do("lists", () =>
        {
            Both("lists-03-chats");
            OverlayPopups(); Tap(Named<Button>("MobileListPlusButton")); Shot("lists-04-chats-plus-menu-light"); Esc();
            Size(360, 740); Shot("lists-05-chats-360-light"); Size(390, 844);
            Go(WorkspaceSection.Omnichannel); Both("lists-06-inbox");
            OverlayPopups(); Tap(Named<Button>("InboxFilterButton")); OverlayPopups(); Both("lists-07-inbox-filter"); Esc();
        });

        Do("contacts", () =>
        {
            Go(WorkspaceSection.Contacts); Both("lists-08-contacts-friends");
            V.Contacts.SelectSubTabCommand.Execute(ContactsSubTab.JoinedGroups); Shot("lists-09-contacts-groups-light");
            V.Contacts.SelectSubTabCommand.Execute(ContactsSubTab.FriendRequests); Shot("lists-10-contacts-requests-light");
            V.Contacts.SelectSubTabCommand.Execute(ContactsSubTab.GroupInvitations); Shot("lists-11-contacts-invitations-light");
            V.Contacts.SelectSubTabCommand.Execute(ContactsSubTab.FriendsList);
        });

        Do("customers", () =>
        {
            Go(WorkspaceSection.Crm); Pump(500);
            Both("lists-12-customers-list");
            V.Customers.ShowBoardCommand.Execute(null); Shot("lists-13-customers-board-light");
            V.Customers.ShowBookCommand.Execute(null); Pump(400); Shot("lists-14-customers-book-light");
            V.Customers.ShowListCommand.Execute(null); Pump(300);
            Tap(All<CustomerColumnView>().First(static c => c.IsEffectivelyVisible).GetVisualDescendants().OfType<ListBoxItem>().First());
            Pump(500); Both("lists-15-customer-record");
            
            Tap(Named<Button>("CustomerRecordBackButton")); Pump(300);
            V.Customers.ShowBookCommand.Execute(null); Pump(500);
            TapAt(new Point(200, 640)); Pump(700); Shot("lists-16-customer-record-from-book-light");
            Console.WriteLine("book record open");
            V.BackToConversationListCommand.Execute(null); if (All<Button>().FirstOrDefault(static b => b.Name == "CustomerRecordBackButton" && b.IsEffectivelyVisible) is { } back) { Tap(back); }
            V.Customers.ShowListCommand.Execute(null); Pump(300);
        });
        Do("pipelines", () =>
        {
            V.Customers.Pipelines.Open(); Pump(400); Shot("lists-17-pipelines-light");
            V.Customers.Pipelines.EditCommand.Execute(V.Customers.Pipelines.Items[0]); Pump(300); Shot("lists-18-pipeline-steps-light");
            V.Customers.Pipelines.Close();
        });

        Do("chat", () =>
        {
            Open(Seed.Chat);
            Both("chat-02-newest");
            ScrollTo(0); Both("chat-01-text-quote-reactions"); ScrollTop(); Shot("chat-28-group-card-system-line-light");
            ScrollTo(0.5); Shot("chat-03-picture-file-light");
            ScrollTo(1);
            Sess.ShowcasePresence.RaiseTyping(Seed.Chat, Seed.Anh, true); Pump(300); Shot("chat-04-typing-light");
            Sess.ShowcasePresence.RaiseTyping(Seed.Chat, Seed.Anh, false); Pump(300);
        });
        Do("actions", () =>
        {
            HoldBubble(Row(static r => r.Message.Body.StartsWith("Cảm ơn"))); Shot("chat-05-actions-other-light"); Esc();
            HoldBubble(Row(static r => r.Message.Body.StartsWith("Dạ không"))); Dark(); Shot("chat-06-actions-own-dark"); Light(); Esc();
        });
        Do("composer", () =>
        {
            Tap(Named<TextBox>("ComposerInput")); Keyboard(336); Shot("chat-07-composer-keyboard-light"); NoKeyboard();
            V.MessageComposer.ComposerText = "Chị ơi, em gửi lại danh sách khách mời đã xác nhận. Còn khoảng 12 người chưa trả lời, chiều nay em gọi lại từng người rồi cập nhật vào bảng.\nNếu kịp thì tối nay em chốt suất ăn luôn ạ.";
            Pump(300); Keyboard(336); Shot("chat-08-composer-long-light"); NoKeyboard();
            V.MessageComposer.ComposerText = string.Empty;
            Row(static r => r.Message.Body.StartsWith("Đẹp đó")).ReplyCommand.Execute(null); Pump(300); Shot("chat-09-composer-reply-light");
            V.MessageComposer.CancelQuoteReplyCommand.Execute(null); V.MessageComposer.ComposerText = string.Empty; Pump(300);
            _ = V.MessageComposer.Attachments.TryAttachAsync(static () => Task.FromResult<IReadOnlyList<PickedMediaFile>>(
            [
                new PickedMediaFile { FileName = "anh-1.png", ContentType = "image/png", Data = Seed.Pictures[0] },
                new PickedMediaFile { FileName = "anh-2.png", ContentType = "image/png", Data = Seed.Pictures[2] },
                new PickedMediaFile { FileName = "Danh_sach_khach_moi.xlsx", ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", Data = [1, 2, 3] },
            ]));
            Pump(600); Both("chat-10-composer-attachments");
            foreach (var a in V.MessageComposer.Attachments.PendingAttachments.ToList()) { a.RemoveCommand.Execute(null); }
            V.MessageComposer.Panels.ToggleMobileToolsCommand.Execute(null); Pump(300); Both("chat-11-tools-drawer");
            V.MessageComposer.Panels.ToggleMobileStickerCommand.Execute(null); Shot("chat-12-emoji-drawer-light");
            V.MessageComposer.Panels.CloseAll();
        });
        Do("details", () =>
        {
            V.ToggleDetailsPaneCommand.Execute(null); Pump(600); Both("chat-13-details");
            V.ToggleDetailsPaneCommand.Execute(null); Pump(200);
        });
        Do("polls", () =>
        {
            Open(Seed.Polls); Pump(400);
            Both("chat-14-polls-open-voted");
            ScrollTo(0); Both("chat-15-polls-ended");
            ScrollTo(0.36); Both("chat-26-polls-mine-several-options");
            Button who = All<Button>().First(static b => b.Classes.Contains("poll-voters") && b.IsEffectivelyVisible && b.DataContext is PollOptionViewModel { IsMine: true } && Mid(b).Y is > 350 and < 700);
            Tap(who); Pump(400); Shot("chat-27-polls-voters-open-light");
            Size(360, 740); ScrollTo(1); Shot("chat-16-polls-360-light"); Size(390, 844);
            V.MessageComposer.OpenCreatePollCommand.Execute(null); Pump(400); Shot("chat-17-create-poll-empty-light");
            var m = V.MessageComposer.PollModal;
            m.Question = "Cuối tuần này đi đâu?"; m.AddOptionCommand.Execute(null);
            string[] t = ["Đi biển", "Cắm trại", "Ở nhà nghỉ ngơi"]; for (int i = 0; i < t.Length && i < m.Options.Count; i++) { m.Options[i].Text = t[i]; }
            Pump(300); Both("chat-18-create-poll-filled"); m.IsOpen = false; Pump(200);
        });
        Do("customer chat", () =>
        {
            Open(Zalo, WorkspaceSection.Omnichannel); Both("chat-19-customer-chat");
            V.MessageComposer.SetInternalNoteModeCommand.Execute(null); V.MessageComposer.ComposerText = "Khách đã hẹn gặp chiều thứ Năm."; Pump(300); Shot("chat-20-customer-note-mode-light");
            V.MessageComposer.ComposerText = string.Empty; V.MessageComposer.SetPublicReplyModeCommand.Execute(null);
            V.ToggleDetailsPaneCommand.Execute(null); Pump(600); Shot("chat-21-customer-details-light"); V.ToggleDetailsPaneCommand.Execute(null);
        });
        Do("chat360", () =>
        {
            Size(360, 740); Open(Seed.Chat); Shot("chat-22-newest-360-light");
            HoldBubble(Row(static r => r.Message.Body.StartsWith("Dạ không"))); Shot("chat-23-actions-own-360-light"); Esc(); Size(390, 844);
        });

        Do("me", () =>
        {
            Go(WorkspaceSection.PersonalMe); Both("shell-05-me");
            S.OpenOwnProfileCommand.Execute(null); Pump(500); Shot("shell-06-own-profile-light"); S.Profile.CloseCommand.Execute(null); Pump(200);
            S.OpenMobileSettingsMenuCommand.Execute(null); Pump(300); Both("shell-07-settings-menu");
            void Page(SettingsSection s, string n, bool both = false) { S.Settings.SelectSectionCommand.Execute(s); Pump(400); if (both) { Both(n); } else { Shot(n + "-light"); } S.Settings.BackToMobileMenuCommand.Execute(null); }
            Page(SettingsSection.Theme, "shell-08-settings-theme", true);
            Page(SettingsSection.Notification, "shell-09-settings-notifications");
            Page(SettingsSection.AccountSecurity, "shell-10-settings-account");
            Page(SettingsSection.General, "shell-11-settings-general");
            S.Settings.Close();
            Size(360, 740); Shot("shell-12-me-360-light"); Size(390, 844);
        });
        Do("dialogs", () =>
        {
            Go(WorkspaceSection.InternalChat);
            V.CreateGroupModal.OpenCommand.Execute(null); Pump(600); Shot("shell-13-create-group-light");
            V.CreateGroupModal.Name = "Nhóm du lịch hè"; foreach (var c in V.CreateGroupModal.Candidates.Take(2)) { c.IsSelected = true; }
            Pump(300); Dark(); Shot("shell-14-create-group-filled-dark"); Light();
            Size(360, 740); Shot("shell-15-create-group-360-light"); Size(390, 844);
            V.CreateGroupModal.IsOpen = false; Pump(200);
            V.NewDirectChatModal.OpenCommand.Execute(null); Pump(600); Both("shell-16-new-chat"); V.NewDirectChatModal.IsOpen = false; Pump(200);
        });
        Do("desktop", () =>
        {
            Size(1366, 768); Open(Seed.Polls); Pump(700); ScrollTo(1); Both("chat-24-polls-desktop-1366");
            ScrollTo(0); Shot("chat-25-polls-desktop-1366-top-light");
        });
    }

}

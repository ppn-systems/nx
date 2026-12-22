// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Behaviors;
using Nx.UI.Components.Controls;
using Nx.UI.Components.Services;
using Nx.UI.Components.Views;
using Nx.UI.Core.Models;
using Nx.UI.Core.Platform;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Onboarding;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests.Workspace;

[Collection("Headless")]
public sealed class HeadlessWorkspaceViewTests
{
    [Fact]
    public async Task RenderedViews_DarkLightMobileAndOmnichannel_AndVietnameseImeGuard_WorkCorrectly()
    {
        HeadlessUnitTestSession session = SharedHeadlessSession.Instance;

        _ = await session.Dispatch(
            async () =>
            {
                string captureDir = Path.Combine(Path.GetTempPath(), $"nx-captures-{Guid.NewGuid():N}");
                try
                {
                    FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 17, 13, 30, 0, TimeSpan.Zero));
                    AppShellView view = new();
                    VisualScreenCaptureService captureService = new(view, captureDir, time);
                    AppShellViewModel shell = ShowcaseShellFactory.Create(
                        new SynchronousUIDispatcher(),
                        time,
                        startInWorkspace: false,
                        screenCaptureService: captureService,
                        clipboardService: new ClipboardService(view));
                    await using (shell.ConfigureAwait(true))
                    {
                        view.DataContext = shell;
                        Window window = HeadlessWindows.Track(new Window
                        {
                            Width = 1320,
                            Height = 840,
                            Content = view,
                            FontFamily = new Avalonia.Media.FontFamily("avares://Avalonia.Fonts.Inter/Assets#Inter, Inter, Segoe UI, sans-serif"),
                            RequestedThemeVariant = ThemeVariant.Dark,
                        });

                        try
                        {
                            window.Show();
                            AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);

                            // 1. Choose-Server Screen (Dark)
                            using WriteableBitmap? chooseFrame = window.CaptureRenderedFrame();
                            Assert.NotNull(chooseFrame);
                            SaveScreenshotIfConfigured(chooseFrame, "01-choose-server-dark.png");

                            // 1b. SSH TOFU Confirmation Modal inside ChooseServerView
                            if (shell.ChooseServer is ChooseServerViewModel chooseVm)
                            {
                                chooseVm.PendingTofuServer = new PinnedServerEndpoint
                                {
                                    HostKey = "chat.ppnsystems.vn:443",
                                    WebSocketUrl = "wss://chat.ppnsystems.vn/ws/",
                                    ServerPublicKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
                                };
                                AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
                                using WriteableBitmap? tofuFrame = window.CaptureRenderedFrame();
                                Assert.NotNull(tofuFrame);
                                SaveScreenshotIfConfigured(tofuFrame, "01b-choose-server-tofu-dark.png");
                                chooseVm.PendingTofuServer = null;

                                chooseVm.PinnedServer = new PinnedServerEndpoint
                                {
                                    HostKey = "chat.ppnsystems.vn:443",
                                    WebSocketUrl = "wss://chat.ppnsystems.vn/ws/",
                                    ServerPublicKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
                                };
                                AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
                                using WriteableBitmap? signInFrame = window.CaptureRenderedFrame();
                                Assert.NotNull(signInFrame);
                                SaveScreenshotIfConfigured(signInFrame, "01c-choose-server-signin-dark.png");
                                chooseVm.PinnedServer = null;
                            }

                            // 2. Enter Showcase Workspace (Internal Chat Dark)
                            shell.ChooseServer.EnterShowcaseCommand.Execute(null);
                            AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);

                            // 2.0 Verify Ctrl+Alt+S (CaptureWindow) & Ctrl+Alt+A (CaptureClean) produce real PNG snapshots.
                            WorkspaceView? workspaceView = view.GetVisualDescendants().OfType<WorkspaceView>().FirstOrDefault();
                            Assert.NotNull(workspaceView);

                            workspaceView.RaiseEvent(new KeyEventArgs
                            {
                                RoutedEvent = InputElement.KeyDownEvent,
                                Key = Key.S,
                                KeyModifiers = KeyModifiers.Control | KeyModifiers.Alt,
                            });
                            AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
                            Assert.True(shell.ActiveWorkspace!.MessageComposer.Attachments.HasPendingAttachment);
                            shell.ActiveWorkspace.MessageComposer.Attachments.ClearPendingAttachmentCommand.Execute(null);

                            workspaceView.RaiseEvent(new KeyEventArgs
                            {
                                RoutedEvent = InputElement.KeyDownEvent,
                                Key = Key.A,
                                KeyModifiers = KeyModifiers.Control | KeyModifiers.Alt,
                            });
                            AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
                            Assert.True(shell.ActiveWorkspace.MessageComposer.Attachments.HasPendingAttachment);
                            Assert.Equal(1, captureService!.CleanCaptureWindowCloakCount);
                            Assert.Equal(2, Directory.GetFiles(captureDir, "*.png").Length);
                            shell.ActiveWorkspace.MessageComposer.Attachments.ClearPendingAttachmentCommand.Execute(null);
                            shell.Toast.DismissCommand.Execute(null);

                            // 2.0b Verify Lock Screen overlay & Test Notification Toast render cleanly without binding errors.
                            shell.Settings.TestNotificationCommand.Execute(null);
                            AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
                            Assert.True(shell.Toast.IsVisible);
                            shell.Toast.DismissCommand.Execute(null);

                            shell.Settings.LockNowCommand.Execute(null);
                            AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
                            Assert.True(shell.IsWorkspaceLocked);
                            shell.UnlockWorkspaceCommand.Execute(null);
                            AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);

                            using WriteableBitmap? chatDarkFrame = window.CaptureRenderedFrame();
                            Assert.NotNull(chatDarkFrame);
                            SaveScreenshotIfConfigured(chatDarkFrame, "02-internal-chat-dark.png");

                            // 2.1 Verify switching across every Internal Chat conversation via ListBox.SelectedIndex never crashes and preserves drafts
                            ListBox? convListBox = view.GetVisualDescendants()
                                .OfType<ConversationListView>()
                                .First()
                                .GetVisualDescendants()
                                .OfType<ListBox>()
                                .FirstOrDefault();
                            Assert.NotNull(convListBox);

                            Guid firstRoomId = shell.ActiveWorkspace!.Room.ActiveRoomId;
                            shell.ActiveWorkspace.MessageComposer.ComposerText = "Draft test";
                            for (int idx = 1; idx < shell.ActiveWorkspace.ConversationList.Conversations.Count; idx++)
                            {
                                convListBox.SelectedIndex = idx;
                                AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
                                Assert.Equal(shell.ActiveWorkspace.ConversationList.Conversations[idx].RoomId, shell.ActiveWorkspace.Room.ActiveRoomId);
                                Assert.Contains(shell.ActiveWorkspace.Room.ActiveRoomTitle, shell.ActiveWorkspace.MessageComposer.ComposerWatermark, StringComparison.Ordinal);
                            }

                            convListBox.SelectedIndex = 0;
                            AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
                            Assert.Equal(firstRoomId, shell.ActiveWorkspace.Room.ActiveRoomId);
                            Assert.Equal("Draft test", shell.ActiveWorkspace.MessageComposer.ComposerText);
                            shell.ActiveWorkspace.MessageComposer.ComposerText = string.Empty;

                            // 2a. Rail Avatar Flyout & Removed ConversationList Header (Dark)
                            Button? avatarButton = view.GetVisualDescendants()
                                .OfType<Button>()
                                .FirstOrDefault(static b => b.Name == "AvatarMenuButton");
                            Assert.NotNull(avatarButton);
                            AvatarBadgeControl? avatarBadge = avatarButton.GetVisualDescendants()
                                .OfType<AvatarBadgeControl>()
                                .FirstOrDefault();
                            Assert.NotNull(avatarBadge);
                            Assert.Equal(shell.ShowSelfOnlineStatus, avatarBadge.IsOnline);
                            Flyout flyout = Assert.IsType<Flyout>(avatarButton.Flyout);
                            Assert.NotNull(flyout.FlyoutPresenterTheme);
                            avatarButton.Flyout.ShowAt(avatarButton);
                            AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
                            avatarButton.Flyout.Hide();
                            AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);

                            ConversationListView convListView = view.GetVisualDescendants()
                                .OfType<ConversationListView>()
                                .First();
                            Assert.DoesNotContain(
                                convListView.GetVisualDescendants().OfType<TextBlock>(),
                                tb => string.Equals(tb.Text, shell.ActiveOrganizationName, StringComparison.Ordinal));

                            // 2a-bis. Simplified 2-tab filter bar, short "Tìm kiếm" placeholder, Labels filter + ManageLabelsModalView
                            Assert.Equal("Tìm kiếm", shell.L.SearchPlaceholder);
                            Assert.Equal(2, shell.ActiveWorkspace!.ConversationList.FilterTabs.Count);
                            Assert.Equal(ConversationFilterKind.All, shell.ActiveWorkspace.ConversationList.FilterTabs[0].Kind);
                            Assert.Equal(ConversationFilterKind.Unread, shell.ActiveWorkspace.ConversationList.FilterTabs[1].Kind);

                            int unfilteredCount = shell.ActiveWorkspace.ConversationList.Conversations.Count;
                            Assert.NotEmpty(shell.ActiveWorkspace.ConversationList.Labels.Items);
                            shell.ActiveWorkspace.ConversationList.Labels.Items[0].IsFilterChecked = true;
                            Assert.True(shell.ActiveWorkspace.ConversationList.Labels.HasActiveFilter);
                            Assert.True(shell.ActiveWorkspace.ConversationList.Conversations.Count < unfilteredCount);
                            shell.ActiveWorkspace.ConversationList.Labels.ClearFiltersCommand.Execute(null);
                            Assert.False(shell.ActiveWorkspace.ConversationList.Labels.HasActiveFilter);
                            Assert.Equal(unfilteredCount, shell.ActiveWorkspace.ConversationList.Conversations.Count);

                            shell.ActiveWorkspace.ConversationList.Labels.OpenManageModalCommand.Execute(null);
                            AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
                            ManageLabelsModalView? manageLabelsModal = view.GetVisualDescendants()
                                .OfType<ManageLabelsModalView>()
                                .FirstOrDefault();
                            Assert.NotNull(manageLabelsModal);
                            shell.ActiveWorkspace.ConversationList.Labels.StartCreateLabelCommand.Execute(null);
                            shell.ActiveWorkspace.ConversationList.Labels.DraftName = "VIP";
                            await shell.ActiveWorkspace.ConversationList.Labels.SaveLabelCommand.ExecuteAsync(null).ConfigureAwait(true);
                            Assert.Contains(shell.ActiveWorkspace.ConversationList.Labels.Items, l => string.Equals(l.Name, "VIP", StringComparison.Ordinal));
                            shell.ActiveWorkspace.ConversationList.Labels.CloseModalCommand.Execute(null);
                            AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);

                            await shell.ActiveWorkspace.NewDirectChatModal.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
                            Assert.True(shell.ActiveWorkspace.NewDirectChatModal.IsOpen);
                            Assert.NotEmpty(shell.ActiveWorkspace.NewDirectChatModal.Colleagues);
                            shell.ActiveWorkspace.NewDirectChatModal.CloseCommand.Execute(null);

                            // 2a-ter. Strangers Filter Pill & Contacts 4-tab view render cleanly
                            await shell.ActiveWorkspace.OpenStrangersFilterCommand.ExecuteAsync(null).ConfigureAwait(true);
                            AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
                            Assert.True(shell.ActiveWorkspace.ConversationList.IsStrangersFilterActive);
                            await shell.ActiveWorkspace.ClearStrangersFilterCommand.ExecuteAsync(null).ConfigureAwait(true);
                            AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);

                            await shell.ActiveWorkspace.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Contacts).ConfigureAwait(true);
                            shell.ActiveWorkspace.Contacts.SelectSubTabCommand.Execute(ContactsSubTab.FriendsList);
                            AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
                            shell.ActiveWorkspace.Contacts.SelectSubTabCommand.Execute(ContactsSubTab.JoinedGroups);
                            AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
                            shell.ActiveWorkspace.Contacts.SelectSubTabCommand.Execute(ContactsSubTab.FriendRequests);
                            AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
                            shell.ActiveWorkspace.Contacts.SelectSubTabCommand.Execute(ContactsSubTab.GroupInvitations);
                            AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
                            await shell.ActiveWorkspace.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.InternalChat).ConfigureAwait(true);
                            AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);

                            // 2b. Gear Flyout Open Above Button (Dark)
                            Button? gearButton = view.GetVisualDescendants()
                                .OfType<Button>()
                                .FirstOrDefault(static b => b.Name == "SettingsGearButton");
                            if (gearButton?.Flyout is not null)
                            {
                                gearButton.Flyout.ShowAt(gearButton);
                                AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
                                using WriteableBitmap? flyoutFrame = window.CaptureRenderedFrame();
                                Assert.NotNull(flyoutFrame);
                                SaveScreenshotIfConfigured(flyoutFrame, "11-gear-flyout-open-dark.png");
                                gearButton.Flyout.Hide();
                                AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
                            }

                            // 2b. Settings Modal Screenshots (General, Storage, Theme, Notification, Utilities)
                            await shell.Settings.LoadAsync().ConfigureAwait(true);
                            shell.OpenSettingsSectionCommand.Execute(SettingsSection.General);
                            AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
                            using WriteableBitmap? settingsGeneral = window.CaptureRenderedFrame();
                            Assert.NotNull(settingsGeneral);
                            SaveScreenshotIfConfigured(settingsGeneral, "06-settings-general-dark.png");

                            shell.OpenSettingsSectionCommand.Execute(SettingsSection.AccountSecurity);
                            AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
                            using WriteableBitmap? settingsAccount = window.CaptureRenderedFrame();
                            Assert.NotNull(settingsAccount);

                            SettingsModalView? settingsModal = view.GetVisualDescendants()
                                .OfType<SettingsModalView>()
                                .FirstOrDefault();
                            Assert.NotNull(settingsModal);

                            shell.OpenSettingsSectionCommand.Execute(SettingsSection.Storage);
                            AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
                            using WriteableBitmap? settingsStorage = window.CaptureRenderedFrame();
                            Assert.NotNull(settingsStorage);
                            SaveScreenshotIfConfigured(settingsStorage, "07-settings-storage-dark.png");

                            shell.OpenSettingsSectionCommand.Execute(SettingsSection.Theme);
                            AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
                            using WriteableBitmap? settingsTheme = window.CaptureRenderedFrame();
                            Assert.NotNull(settingsTheme);
                            SaveScreenshotIfConfigured(settingsTheme, "08-settings-theme-dark.png");

                            shell.OpenSettingsSectionCommand.Execute(SettingsSection.Notification);
                            AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
                            using WriteableBitmap? settingsNotif = window.CaptureRenderedFrame();
                            Assert.NotNull(settingsNotif);
                            SaveScreenshotIfConfigured(settingsNotif, "09-settings-notification-dark.png");

                            shell.OpenSettingsSectionCommand.Execute(SettingsSection.Utilities);
                            AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
                            using WriteableBitmap? settingsUtil = window.CaptureRenderedFrame();
                            Assert.NotNull(settingsUtil);
                            SaveScreenshotIfConfigured(settingsUtil, "10-settings-utilities-dark.png");

                            shell.Settings.CloseCommand.Execute(null);
                            AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);

                            // 3. Switch to Light Theme
                            shell.ThemePreference = ThemePreference.Light;
                            window.RequestedThemeVariant = ThemeVariant.Light;
                            AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);

                            using WriteableBitmap? chatLightFrame = window.CaptureRenderedFrame();
                            Assert.NotNull(chatLightFrame);
                            SaveScreenshotIfConfigured(chatLightFrame, "03-internal-chat-light.png");

                            // 4. Switch to Omnichannel (Zalo + Amber Internal Note + / quick-reply popup)
                            await shell.ActiveWorkspace!.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
                            shell.ActiveWorkspace.MessageComposer.SetInternalNoteModeCommand.Execute(null);
                            shell.ActiveWorkspace.MessageComposer.ComposerText = "/";
                            AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);

                            using WriteableBitmap? omniFrame = window.CaptureRenderedFrame();
                            Assert.NotNull(omniFrame);
                            SaveScreenshotIfConfigured(omniFrame, "04-omnichannel-light.png");

                            // 4b. Omnichannel Dark Theme
                            shell.ThemePreference = ThemePreference.Dark;
                            window.RequestedThemeVariant = ThemeVariant.Dark;
                            AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
                            using WriteableBitmap? omniDarkFrame = window.CaptureRenderedFrame();
                            Assert.NotNull(omniDarkFrame);
                            SaveScreenshotIfConfigured(omniDarkFrame, "04b-omnichannel-dark.png");
                            shell.ThemePreference = ThemePreference.Light;
                            window.RequestedThemeVariant = ThemeVariant.Light;
                            AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);

                            // 5. Narrow Mobile Viewport (< 780px)
                            window.Width = 420;
                            window.Height = 840;
                            shell.ActiveWorkspace.MessageComposer.ComposerText = string.Empty;
                            AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);

                            using WriteableBitmap? mobileFrame = window.CaptureRenderedFrame();
                            Assert.NotNull(mobileFrame);
                            SaveScreenshotIfConfigured(mobileFrame, "05-mobile-chat-light.png");

                            // 6. Verify Vietnamese IME guard: Enter with active PreeditText MUST NOT send!
                            TextBox? composerInput = view.GetVisualDescendants()
                                .OfType<TextBox>()
                                .FirstOrDefault(static tb => tb.Name == "ComposerInput");
                            Assert.NotNull(composerInput);

                            TextPresenter? presenter = composerInput.FindDescendantOfType<TextPresenter>();
                            Assert.NotNull(presenter);

                            int beforeCount = shell.ActiveWorkspace.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Count();
                            shell.ActiveWorkspace.MessageComposer.ComposerText = "Tieng Viet";
                            presenter.PreeditText = "viê";

                            KeyEventArgs enterWhileComposing = new()
                            {
                                RoutedEvent = InputElement.KeyDownEvent,
                                Key = Key.Enter,
                                KeyModifiers = KeyModifiers.None,
                            };
                            ComposerKeyboardBehavior.HandleComposerKeyDown(
                                composerInput,
                                enterWhileComposing,
                                shell.ActiveWorkspace.MessageComposer.SendMessageCommand,
                                shell.ActiveWorkspace.MessageComposer.CancelQuoteReplyCommand);
                            Assert.False(enterWhileComposing.Handled);
                            Assert.Equal(beforeCount, shell.ActiveWorkspace.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Count());

                            // Clear preedit -> Enter sends message cleanly.
                            presenter.PreeditText = string.Empty;
                            KeyEventArgs enterToSend = new()
                            {
                                RoutedEvent = InputElement.KeyDownEvent,
                                Key = Key.Enter,
                                KeyModifiers = KeyModifiers.None,
                            };
                            ComposerKeyboardBehavior.HandleComposerKeyDown(
                                composerInput,
                                enterToSend,
                                shell.ActiveWorkspace.MessageComposer.SendMessageCommand,
                                shell.ActiveWorkspace.MessageComposer.CancelQuoteReplyCommand);
                            Assert.True(enterToSend.Handled);
                            Assert.Equal(beforeCount + 1, shell.ActiveWorkspace.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Count());

                        }
                        finally
                        {
                            window.Close();
                        }
                    }
                }
                finally
                {
                    if (Directory.Exists(captureDir))
                    {
                        Directory.Delete(captureDir, recursive: true);
                    }
                }
            },
            System.Threading.CancellationToken.None).ConfigureAwait(true);
    }

    [Fact]
    public async Task Composer_TypingWithIndicatorEnabled_ShowsNoSelfTypingNote()
    {
        HeadlessUnitTestSession session = SharedHeadlessSession.Instance;

        _ = await session.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 17, 13, 30, 0, TimeSpan.Zero));
                AppShellView view = new();
                AppShellViewModel shell = ShowcaseShellFactory.Create(
                    new SynchronousUIDispatcher(),
                    time,
                    startInWorkspace: false,
                    clipboardService: new ClipboardService(view));
                await using (shell.ConfigureAwait(true))
                {
                    view.DataContext = shell;
                    Window window = HeadlessWindows.Track(new Window { Width = 1320, Height = 840, Content = view });
                    window.Show();
                    try
                    {
                        AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);

                        shell.ChooseServer.EnterShowcaseCommand.Execute(null);
                        AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);

                        ConversationListView list = view.GetVisualDescendants().OfType<ConversationListView>().First();
                        ListBox convListBox = list.GetVisualDescendants().OfType<ListBox>().First();
                        convListBox.SelectedIndex = 0;
                        AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);

                        shell.ActiveWorkspace!.MessageComposer.ComposerText = "Xin chao";
                        AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);

                        ShowcaseWorkspaceSession showcase = Assert.IsType<ShowcaseWorkspaceSession>(shell.ActiveWorkspace.Session);
                        Assert.True(showcase.TypingHistory[^1].IsTyping);

                        const string OldNote = "Đang hiển thị trạng thái soạn tin với người nhận...";
                        ConversationTimelineView timeline = view.GetVisualDescendants().OfType<ConversationTimelineView>().First();
                        Assert.DoesNotContain(
                            timeline.GetVisualDescendants().OfType<TextBlock>(),
                            t => t.IsVisible && string.Equals(t.Text, OldNote, StringComparison.Ordinal));
                    }
                    finally
                    {
                        window.Close();
                    }
                }
            },
            System.Threading.CancellationToken.None).ConfigureAwait(true);
    }

    private static void SaveScreenshotIfConfigured(WriteableBitmap frame, string fileName)
    {
        string? dir = Environment.GetEnvironmentVariable("NX_UI_SCREENSHOT_DIR");
        if (string.IsNullOrWhiteSpace(dir))
        {
            return;
        }

        _ = Directory.CreateDirectory(dir);
        frame.Save(Path.Combine(dir, fileName), new PngBitmapEncoderOptions());
    }
}

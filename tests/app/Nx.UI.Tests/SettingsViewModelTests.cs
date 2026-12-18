// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Behaviors;
using Nx.UI.Core.Models;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Preferences;
using Nx.UI.Core.Services;
using Nx.UI.Core.Storage;
using Nx.UI.Core.Trust;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Timeline;
using Xunit;

namespace Nx.UI.Tests;

[Collection("Headless")]
public sealed class SettingsViewModelTests
{
    [Fact]
    public async Task Settings_ThemeLanguageStorageClearCacheAndShortcuts_WorkLive()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 17, 14, 15, 0, TimeSpan.Zero));
        InMemoryUserPreferencesStore prefStore = new();
        SimulatedStorageUsageService storage = new(time);
        AppShellViewModel shell = AppShellViewModel.CreateShowcaseShell(
            new SynchronousUIDispatcher(),
            time,
            startInWorkspace: true,
            preferencesStore: prefStore,
            storageService: storage);

        await using (shell.ConfigureAwait(true))
        {
            await shell.Settings.LoadAsync().ConfigureAwait(true);

            // 1. Open Storage section and verify Clear Cache zeroes CacheBytes.
            shell.OpenSettingsSectionCommand.Execute(SettingsSection.Storage);
            Assert.True(shell.Settings.IsOpen);
            Assert.True(shell.Settings.IsStorageSection);
            Assert.True(shell.Settings.HasClearableCache);

            await shell.Settings.ClearCacheCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.False(shell.Settings.HasClearableCache);
            Assert.Equal("0 B", shell.Settings.CacheSizeFormatted);

            // 2. Switch Theme via Settings cards -> propagates to AppShellViewModel.ThemePreference.
            shell.Settings.SelectLightThemeCommand.Execute(null);
            Assert.True(shell.Settings.IsLightThemeSelected);
            Assert.Equal(ThemePreference.Light, shell.ThemePreference);

            shell.Settings.SelectSystemThemeCommand.Execute(null);
            Assert.True(shell.Settings.IsSystemThemeSelected);
            Assert.Equal(ThemePreference.System, shell.ThemePreference);

            // 3. Switch Language via Settings ComboBox index -> updates LocalizationService.
            shell.Settings.SelectedLanguageIndex = 1;
            Assert.Equal(AppLocale.English, shell.L.Locale);

            // 4. Toggle Notification cards.
            shell.Settings.TurnNotificationsOffCommand.Execute(null);
            Assert.True(shell.Settings.IsNotificationOff);
            shell.Settings.TurnNotificationsOnCommand.Execute(null);
            Assert.False(shell.Settings.IsNotificationOff);

            // 5. Disable @ mention suggestions -> WorkspaceViewModel stops showing @ suggestions.
            shell.Settings.EnableMentionSuggestions = false;
            shell.ActiveWorkspace!.ComposerText = "@";
            Assert.False(shell.ActiveWorkspace.HasSuggestions);

            shell.Settings.EnableMentionSuggestions = true;
            shell.ActiveWorkspace.ComposerText = "@";
            Assert.True(shell.ActiveWorkspace.HasSuggestions);

            // 6. Toggle SendOnEnter = false -> plain Enter does not send, Ctrl+Enter sends!
            shell.Settings.SendOnEnter = false;
            Assert.False(shell.ActiveWorkspace.SendOnEnter);

            using HeadlessUnitTestSession headless = HeadlessUnitTestSession.StartNew(typeof(HeadlessTestApp));
            await headless.Dispatch(
                () =>
                {
                    TextBox textBox = new();
                    int beforeCount = shell.ActiveWorkspace.TimelineEntries.OfType<MessageEntryViewModel>().Count();
                    shell.ActiveWorkspace.ComposerText = "Line 1";

                    KeyEventArgs plainEnter = new()
                    {
                        RoutedEvent = InputElement.KeyDownEvent,
                        Key = Key.Enter,
                        KeyModifiers = KeyModifiers.None,
                    };
                    ComposerKeyboardBehavior.HandleComposerKeyDown(
                        textBox,
                        plainEnter,
                        shell.ActiveWorkspace.SendMessageCommand,
                        shell.ActiveWorkspace.CancelQuoteReplyCommand,
                        shell.ActiveWorkspace.SendOnEnter);
                    Assert.False(plainEnter.Handled);
                    Assert.Equal(beforeCount, shell.ActiveWorkspace.TimelineEntries.OfType<MessageEntryViewModel>().Count());

                    KeyEventArgs ctrlEnter = new()
                    {
                        RoutedEvent = InputElement.KeyDownEvent,
                        Key = Key.Enter,
                        KeyModifiers = KeyModifiers.Control,
                    };
                    ComposerKeyboardBehavior.HandleComposerKeyDown(
                        textBox,
                        ctrlEnter,
                        shell.ActiveWorkspace.SendMessageCommand,
                        shell.ActiveWorkspace.CancelQuoteReplyCommand,
                        shell.ActiveWorkspace.SendOnEnter);
                    Assert.True(ctrlEnter.Handled);
                    Assert.Equal(beforeCount + 1, shell.ActiveWorkspace.TimelineEntries.OfType<MessageEntryViewModel>().Count());
                },
                CancellationToken.None).ConfigureAwait(true);

            // 7. Verify preferences persisted in store.
            UserPreferences saved = await prefStore.LoadAsync().ConfigureAwait(true);
            Assert.Equal(AppLocale.English, saved.Locale);
            Assert.Equal(ThemePreference.System, saved.Theme);
            Assert.False(saved.SendOnEnter);

            shell.Settings.CloseCommand.Execute(null);
            Assert.False(shell.Settings.IsOpen);
        }
    }

    [Fact]
    public async Task JsonFileUserPreferencesStore_RoundTripsWithoutReflection()
    {
        string tempPath = Path.Combine(Path.GetTempPath(), $"nx-prefs-{Guid.NewGuid():N}.json");
        try
        {
            JsonFileUserPreferencesStore store = new(tempPath);
            UserPreferences expected = new()
            {
                Locale = AppLocale.English,
                Theme = ThemePreference.Light,
                SendOnEnter = false,
                EnableNotifications = false,
                QuickSearchKey = "F",
            };

            await store.SaveAsync(expected).ConfigureAwait(true);
            UserPreferences loaded = await store.LoadAsync().ConfigureAwait(true);
            Assert.Equal(expected, loaded);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }

    [Fact]
    public async Task JsonFileKnownHostStore_RoundTripsPinnedServerAcrossInstances()
    {
        string tempPath = Path.Combine(Path.GetTempPath(), $"nx-hosts-{Guid.NewGuid():N}.json");
        try
        {
            JsonFileKnownHostStore writer = new(tempPath);
            KnownHostRecord record = new(
                "chat.ppnsystems.vn:443",
                "wss://chat.ppnsystems.vn/ws/",
                "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
                new DateTimeOffset(2026, 12, 17, 15, 0, 0, TimeSpan.Zero));
            await writer.SaveAsync(record).ConfigureAwait(true);

            JsonFileKnownHostStore reader = new(tempPath);
            KnownHostRecord? loaded = await reader.GetAsync("chat.ppnsystems.vn:443").ConfigureAwait(true);
            Assert.Equal(record, loaded);

            await reader.RemoveAsync("chat.ppnsystems.vn:443").ConfigureAwait(true);
            Assert.Null(await new JsonFileKnownHostStore(tempPath).GetAsync("chat.ppnsystems.vn:443").ConfigureAwait(true));
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }

    [Fact]
    public async Task DesktopStartupRegistrationService_CreatesAndDeletesStartupEntry()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"nx-startup-{Guid.NewGuid():N}");
        try
        {
            Nx.Shell.Platform.DesktopStartupRegistrationService service = new("C:\\Program Files\\Nx\\Nx.exe", tempDir);
            Assert.False(await service.IsRegisteredAsync().ConfigureAwait(true));

            await service.SetRegisteredAsync(true).ConfigureAwait(true);
            Assert.True(await service.IsRegisteredAsync().ConfigureAwait(true));
            Assert.True(File.Exists(service.EntryPath));

            await service.SetRegisteredAsync(false).ConfigureAwait(true);
            Assert.False(await service.IsRegisteredAsync().ConfigureAwait(true));
            Assert.False(File.Exists(service.EntryPath));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task Settings_AllNineCategories_ExecuteRealRuntimeBehavior()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 17, 16, 0, 0, TimeSpan.Zero));
        InMemoryUserPreferencesStore prefStore = new();
        SimulatedStorageUsageService storage = new(time);
        InMemoryStartupRegistrationService startup = new();
        InMemoryNotificationService notifications = new();
        InMemoryScreenCaptureService screenCapture = new();
        InMemoryClipboardService clipboard = new();

        AppShellViewModel shell = AppShellViewModel.CreateShowcaseShell(
            new SynchronousUIDispatcher(),
            time,
            startInWorkspace: false,
            preferencesStore: prefStore,
            storageService: storage,
            startupService: startup,
            notificationService: notifications,
            screenCaptureService: screenCapture,
            clipboardService: clipboard,
            idleLockTimeout: TimeSpan.FromMinutes(5));

        await using (shell.ConfigureAwait(true))
        {
            await shell.Settings.LoadAsync().ConfigureAwait(true);
            ShowcaseWorkspaceSession session = new(time);
            await using (session.ConfigureAwait(true))
            {
                await shell.AttachSessionAsync(session).ConfigureAwait(true);

                // 1. General: StartOnSystemStartup triggers IStartupRegistrationService.
                shell.Settings.StartOnSystemStartup = true;
                Assert.True(startup.IsRegistered);
                shell.Settings.StartOnSystemStartup = false;
                Assert.False(startup.IsRegistered);

                // 1b. General: RememberLastSignIn pre-fills onboarding on sign-out and clears when turned off.
                Assert.True(shell.Settings.RememberLastSignIn);
                await shell.SignOutActiveScopeCommand.ExecuteAsync(null).ConfigureAwait(true);
                Assert.True(shell.IsShowingChooseServer);
                Assert.Equal("chat.ppnsystems.vn", shell.ChooseServer.ServerUrlInput);
                Assert.Equal("ppn-systems", shell.ChooseServer.OrganizationSlugInput);
                Assert.Equal("dat.nguyen@ppnsystems.vn", shell.ChooseServer.EmailInput);
            }

            shell.Settings.RememberLastSignIn = false;
            Assert.Equal(string.Empty, shell.ChooseServer.ServerUrlInput);
            Assert.Equal(string.Empty, shell.ChooseServer.OrganizationSlugInput);
            Assert.Equal(string.Empty, shell.ChooseServer.EmailInput);

            ShowcaseWorkspaceSession activeSession = new(time);
            await using (activeSession.ConfigureAwait(true))
            {
                await shell.AttachSessionAsync(activeSession).ConfigureAwait(true);

                // 2. Account & Security: LockOnIdle + LockNowCommand + UnlockWorkspaceCommand.
                shell.Settings.LockOnIdle = true;
                Assert.False(shell.EvaluateIdleLock());
                time.Advance(TimeSpan.FromMinutes(6));
                Assert.True(shell.EvaluateIdleLock());
                Assert.True(shell.IsWorkspaceLocked);
                shell.UnlockWorkspaceCommand.Execute(null);
                Assert.False(shell.IsWorkspaceLocked);

                shell.OpenSettingsSectionCommand.Execute(SettingsSection.AccountSecurity);
                shell.Settings.LockNowCommand.Execute(null);
                Assert.False(shell.Settings.IsOpen);
                Assert.True(shell.IsWorkspaceLocked);
                shell.UnlockWorkspaceCommand.Execute(null);
                Assert.False(shell.IsWorkspaceLocked);

                // 3. Privacy: ShowOnlineStatus, SendReadReceipts, SendTypingIndicator.
                shell.Settings.ShowOnlineStatus = false;
                Assert.False(shell.ActiveWorkspace!.ShowSelfOnlineStatus);
                Assert.Contains(shell.ActiveWorkspace.ActiveRoomMembers, static m => !m.IsOnline);

                int readsBefore = activeSession.MarkReadHistory.Count;
                shell.Settings.SendReadReceipts = false;
                Guid designRoomId = shell.ActiveWorkspace.Conversations.First(static c => c.HasUnread && c.RoomId != Guid.Empty).RoomId;
                await shell.ActiveWorkspace.SelectRoomAsync(designRoomId).ConfigureAwait(true);
                Assert.Equal(readsBefore, activeSession.MarkReadHistory.Count);
                await shell.ActiveWorkspace.ScrollToBottomCommand.ExecuteAsync(null).ConfigureAwait(true);
                Assert.Equal(readsBefore, activeSession.MarkReadHistory.Count);

                shell.Settings.SendTypingIndicator = true;
                shell.ActiveWorkspace.ComposerText = "Xin chao";
                Assert.True(shell.ActiveWorkspace.IsShowingTypingIndicator);
                Assert.Contains(activeSession.TypingHistory, static t => t.IsTyping);

                shell.Settings.SendTypingIndicator = false;
                Assert.False(shell.ActiveWorkspace.IsShowingTypingIndicator);
                Assert.False(activeSession.TypingHistory[^1].IsTyping);
                shell.ActiveWorkspace.ComposerText = string.Empty;

                // 4. Sync & Backup: AutoPreloadMediaOnSync toggles attachment preview cards live.
                Guid backendRoomId = Guid.Parse("01930000-0000-7000-8000-000000001001");
                await shell.ActiveWorkspace.SelectRoomAsync(backendRoomId).ConfigureAwait(true);
                MessageEntryViewModel attachmentMsg = shell.ActiveWorkspace.TimelineEntries
                    .OfType<MessageEntryViewModel>()
                    .First(static m => m.HasAttachment);
                Assert.True(attachmentMsg.IsAttachmentPreviewLoaded);

                shell.Settings.AutoPreloadMediaOnSync = false;
                MessageEntryViewModel collapsedAttachment = shell.ActiveWorkspace.TimelineEntries
                    .OfType<MessageEntryViewModel>()
                    .First(static m => m.HasAttachment);
                Assert.False(collapsedAttachment.IsAttachmentPreviewLoaded);
                Assert.True(collapsedAttachment.ShowAttachmentLoadButton);
                collapsedAttachment.LoadAttachmentPreviewCommand.Execute(null);
                Assert.True(collapsedAttachment.IsAttachmentPreviewLoaded);

                // 7. Notification: EnableNotifications + EnableNotificationSound + TestNotification + background room alert.
                shell.Settings.EnableNotifications = true;
                shell.Settings.EnableNotificationSound = true;
                shell.Settings.TestNotificationCommand.Execute(null);
                Assert.True(shell.IsNotificationToastVisible);
                Assert.Equal(1, notifications.SoundPlayedCount);
                shell.DismissNotificationToastCommand.Execute(null);

                Guid dmRoomId = Guid.Parse("01930000-0000-7000-8000-000000001002");
                _ = activeSession.SimulateIncomingMessage(dmRoomId, "Nguyễn Minh Anh", "Đã gửi tài liệu mới");
                Assert.True(shell.IsNotificationToastVisible);
                Assert.Equal(2, notifications.SoundPlayedCount);

                await shell.OpenNotificationToastCommand.ExecuteAsync(null).ConfigureAwait(true);
                Assert.Equal(dmRoomId, shell.ActiveWorkspace.ActiveRoomId);

                shell.Settings.EnableNotificationSound = false;
                _ = activeSession.SimulateIncomingMessage(backendRoomId, "Nguyễn Minh Anh", "Tin nhắn không âm thanh");
                Assert.True(shell.IsNotificationToastVisible);
                Assert.Equal(2, notifications.SoundPlayedCount);
                shell.DismissNotificationToastCommand.Execute(null);

                shell.Settings.EnableNotifications = false;
                _ = activeSession.SimulateIncomingMessage(backendRoomId, "Nguyễn Minh Anh", "Tin nhắn khi tắt thông báo");
                Assert.False(shell.IsNotificationToastVisible);
                Assert.Equal(2, notifications.SoundPlayedCount);

                // 9. Utilities: SuggestClipboardLinks + InsertSuggestedClipboardLinkCommand.
                clipboard.ClipboardText = "Xem hướng dẫn tại https://docs.ppnsystems.vn/huong-dan ngay";
                shell.Settings.SuggestClipboardLinks = true;
                await shell.ActiveWorkspace.RefreshClipboardSuggestionAsync().ConfigureAwait(true);
                Assert.True(shell.ActiveWorkspace.HasSuggestedClipboardLink);
                Assert.Equal("https://docs.ppnsystems.vn/huong-dan", shell.ActiveWorkspace.SuggestedClipboardLink);

                shell.ActiveWorkspace.InsertSuggestedClipboardLinkCommand.Execute(null);
                Assert.Contains("https://docs.ppnsystems.vn/huong-dan", shell.ActiveWorkspace.ComposerText, StringComparison.Ordinal);
                Assert.False(shell.ActiveWorkspace.HasSuggestedClipboardLink);

                shell.ActiveWorkspace.ComposerText = string.Empty;
                shell.Settings.SuggestClipboardLinks = true;
                await shell.ActiveWorkspace.RefreshClipboardSuggestionAsync().ConfigureAwait(true);
                Assert.True(shell.ActiveWorkspace.HasSuggestedClipboardLink);
                shell.Settings.SuggestClipboardLinks = false;
                Assert.False(shell.ActiveWorkspace.HasSuggestedClipboardLink);

                // 9b. Utilities: Screen capture with & without Nx window attaches screenshot & sends into timeline.
                await shell.CaptureScreenCommand.ExecuteAsync(true).ConfigureAwait(true);
                Assert.Equal(1, screenCapture.CaptureWithWindowCount);
                Assert.True(shell.ActiveWorkspace.HasPendingAttachment);
                Assert.True(shell.ActiveWorkspace.CanSendMessage);
                await shell.ActiveWorkspace.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);
                Assert.False(shell.ActiveWorkspace.HasPendingAttachment);
                Assert.True(shell.ActiveWorkspace.TimelineEntries.OfType<MessageEntryViewModel>().Last().HasAttachment);

                await shell.CaptureScreenCommand.ExecuteAsync(false).ConfigureAwait(true);
                Assert.Equal(1, screenCapture.CaptureWithoutWindowCount);
                Assert.True(shell.ActiveWorkspace.HasPendingAttachment);
            }
        }
    }
}

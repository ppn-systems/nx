// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Microsoft.Extensions.Time.Testing;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Messages;
using Nx.UI.Components.Behaviors;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Platform;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Storage.Preferences;
using Nx.UI.Storage.Trust;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Settings;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests.Shell;

[Collection("Headless")]
public sealed class SettingsViewModelTests
{
    [Fact]
    public void EveryPreferenceToggle_RaisesPreferencesChanged()
    {
        (string Name, Action<SettingsViewModel> Toggle)[] toggles =
        [
            (nameof(SettingsViewModel.SelectedLanguageIndex), s => s.SelectedLanguageIndex = 1),
            (nameof(SettingsViewModel.StartOnSystemStartup), s => s.StartOnSystemStartup = true),
            (nameof(SettingsViewModel.RememberLastSignIn), s => s.RememberLastSignIn = false),
            (nameof(SettingsViewModel.LockOnIdle), s => s.LockOnIdle = true),
            (nameof(SettingsViewModel.SendTypingIndicator), s => s.SendTypingIndicator = false),
            (nameof(SettingsViewModel.AutoPreloadMediaOnSync), s => s.AutoPreloadMediaOnSync = false),
            (nameof(SettingsViewModel.Theme), s => s.Theme = ThemePreference.Light),
            (nameof(SettingsViewModel.UseConversationTintBackground), s => s.UseConversationTintBackground = true),
            (nameof(SettingsViewModel.EnableNotifications), s => s.EnableNotifications = false),
            (nameof(SettingsViewModel.ShowMessageInNotification), s => s.ShowMessageInNotification = false),
            (nameof(SettingsViewModel.EnableNotificationSound), s => s.EnableNotificationSound = false),
            (nameof(SettingsViewModel.SendOnEnter), s => s.SendOnEnter = false),
            (nameof(SettingsViewModel.AutoRestoreDrafts), s => s.AutoRestoreDrafts = false),
            (nameof(SettingsViewModel.QuickSearchCtrl), s => s.QuickSearchCtrl = false),
            (nameof(SettingsViewModel.QuickSearchAlt), s => s.QuickSearchAlt = true),
            (nameof(SettingsViewModel.QuickSearchShift), s => s.QuickSearchShift = true),
            (nameof(SettingsViewModel.QuickSearchKey), s => s.QuickSearchKey = "J"),
            (nameof(SettingsViewModel.CaptureWindowCtrl), s => s.CaptureWindowCtrl = false),
            (nameof(SettingsViewModel.CaptureWindowAlt), s => s.CaptureWindowAlt = false),
            (nameof(SettingsViewModel.CaptureWindowShift), s => s.CaptureWindowShift = true),
            (nameof(SettingsViewModel.CaptureWindowKey), s => s.CaptureWindowKey = "J"),
            (nameof(SettingsViewModel.CaptureCleanCtrl), s => s.CaptureCleanCtrl = false),
            (nameof(SettingsViewModel.CaptureCleanAlt), s => s.CaptureCleanAlt = false),
            (nameof(SettingsViewModel.CaptureCleanShift), s => s.CaptureCleanShift = true),
            (nameof(SettingsViewModel.CaptureCleanKey), s => s.CaptureCleanKey = "J"),
            (nameof(SettingsViewModel.SuggestClipboardLinks), s => s.SuggestClipboardLinks = true),
            (nameof(SettingsViewModel.EnableMentionSuggestions), s => s.EnableMentionSuggestions = false),
            (nameof(SettingsViewModel.EnableQuickReplySuggestions), s => s.EnableQuickReplySuggestions = false),
            (nameof(SettingsViewModel.EnableEmojiShortcuts), s => s.EnableEmojiShortcuts = false),
        ];

        FakeTimeProvider time = new();
        foreach ((string name, Action<SettingsViewModel> toggle) in toggles)
        {
            SettingsViewModel settings = new(
                new LocalizationService(),
                new InMemoryUserPreferencesStore(),
                new SimulatedStorageUsageService(time),
                time,
                static () => Task.CompletedTask,
                new InMemoryStartupRegistrationService());
            int raised = 0;
            settings.PreferencesChanged += _ => raised++;

            toggle(settings);

            Assert.True(raised > 0, $"Toggling {name} did not raise PreferencesChanged.");
        }
    }

    [Fact]
    public async Task Settings_ThemeLanguageStorageClearCacheAndShortcuts_WorkLive()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 17, 14, 15, 0, TimeSpan.Zero));
        InMemoryUserPreferencesStore prefStore = new();
        SimulatedStorageUsageService storage = new(time);
        AppShellViewModel shell = ShowcaseShellFactory.Create(
            new SynchronousUIDispatcher(),
            time,
            startInWorkspace: true,
            preferencesStore: prefStore,
            storageService: storage);

        await using (shell.ConfigureAwait(true))
        {
            await shell.Settings.LoadAsync().ConfigureAwait(true);

            // 1. Open Storage section and verify Clear Cache zeroes the media figure.
            shell.OpenSettingsSectionCommand.Execute(SettingsSection.Storage);
            Assert.True(shell.Settings.IsOpen);
            Assert.True(shell.Settings.IsStorageSection);
            Assert.True(shell.Settings.Storage.HasClearableMedia);

            await shell.Settings.Storage.ClearCacheCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.False(shell.Settings.Storage.HasClearableMedia);
            Assert.Equal("0 B", shell.Settings.Storage.MediaSizeFormatted);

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
            shell.ActiveWorkspace!.MessageComposer.ComposerText = "@";
            Assert.False(shell.ActiveWorkspace.MessageComposer.Autocomplete.HasSuggestions);

            shell.Settings.EnableMentionSuggestions = true;
            shell.ActiveWorkspace.MessageComposer.ComposerText = "@";
            Assert.True(shell.ActiveWorkspace.MessageComposer.Autocomplete.HasSuggestions);

            // 6. Toggle SendOnEnter = false -> plain Enter does not send, Ctrl+Enter sends!
            shell.Settings.SendOnEnter = false;
            Assert.False(shell.ActiveWorkspace.MessageComposer.SendOnEnter);

            HeadlessUnitTestSession headless = SharedHeadlessSession.Instance;
            await headless.Dispatch(
                () =>
                {
                    TextBox textBox = new();
                    int beforeCount = shell.ActiveWorkspace.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Count();
                    shell.ActiveWorkspace.MessageComposer.ComposerText = "Line 1";

                    KeyEventArgs plainEnter = new()
                    {
                        RoutedEvent = InputElement.KeyDownEvent,
                        Key = Key.Enter,
                        KeyModifiers = KeyModifiers.None,
                    };
                    ComposerKeyboardBehavior.HandleComposerKeyDown(
                        textBox,
                        plainEnter,
                        shell.ActiveWorkspace.MessageComposer.SendMessageCommand,
                        shell.ActiveWorkspace.MessageComposer.CancelQuoteReplyCommand,
                        shell.ActiveWorkspace.MessageComposer.SendOnEnter);
                    Assert.False(plainEnter.Handled);
                    Assert.Equal(beforeCount, shell.ActiveWorkspace.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Count());

                    KeyEventArgs ctrlEnter = new()
                    {
                        RoutedEvent = InputElement.KeyDownEvent,
                        Key = Key.Enter,
                        KeyModifiers = KeyModifiers.Control,
                    };
                    ComposerKeyboardBehavior.HandleComposerKeyDown(
                        textBox,
                        ctrlEnter,
                        shell.ActiveWorkspace.MessageComposer.SendMessageCommand,
                        shell.ActiveWorkspace.MessageComposer.CancelQuoteReplyCommand,
                        shell.ActiveWorkspace.MessageComposer.SendOnEnter);
                    Assert.True(ctrlEnter.Handled);
                    Assert.Equal(beforeCount + 1, shell.ActiveWorkspace.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Count());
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
    public async Task APreferencesFileWrittenBeforeTheCustomersSection_Loads()
    {
        string tempPath = Path.Combine(Path.GetTempPath(), $"nx-prefs-{Guid.NewGuid():N}.json");
        try
        {
            JsonFileUserPreferencesStore store = new(tempPath);
            await store.SaveAsync(new UserPreferences { Theme = ThemePreference.Dark }).ConfigureAwait(true);
            System.Text.Json.Nodes.JsonObject written = System.Text.Json.Nodes.JsonNode.Parse(
                await File.ReadAllTextAsync(tempPath).ConfigureAwait(true))!.AsObject();
            string property = written.Single(static p => p.Key.Equals("customerBoardChoices", StringComparison.OrdinalIgnoreCase)).Key;
            _ = written.Remove(property);
            await File.WriteAllTextAsync(tempPath, written.ToJsonString()).ConfigureAwait(true);

            Assert.Empty((await store.LoadAsync().ConfigureAwait(true)).CustomerBoardChoices);
            AppShellViewModel shell = ShowcaseShellFactory.Create(new SynchronousUIDispatcher(), preferencesStore: store);
            await using (shell.ConfigureAwait(true))
            {
                await shell.Settings.LoadAsync().ConfigureAwait(true);

                Assert.Equal(ThemePreference.Dark, shell.Settings.ToPreferences().Theme);
                Assert.Empty(shell.Settings.ToPreferences().CustomerBoardChoices);
            }
        }
        finally
        {
            File.Delete(tempPath);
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
                IsThemeChosen = true,
                SendOnEnter = false,
                EnableNotifications = false,
                QuickSearchKey = "F",
                RememberLastSignIn = false,
                LastShownScopeKey = "0123456789abcdef",
                CustomerBoardChoices = new Dictionary<string, bool> { ["0123456789abcdef"] = true },
                CustomerBookChoices = new Dictionary<string, bool> { ["fedcba9876543210"] = true },
                CustomerPipelineChoices = new Dictionary<string, Guid> { ["0123456789abcdef"] = Guid.Parse("01930000-0000-7000-8000-00000000d101") },
                CustomerListOnePipelineChoices = new Dictionary<string, bool> { ["0123456789abcdef"] = true },
            };

            await store.SaveAsync(expected).ConfigureAwait(true);
            UserPreferences loaded = await store.LoadAsync().ConfigureAwait(true);
            Assert.Equal(expected.CustomerBoardChoices, loaded.CustomerBoardChoices);
            Assert.Equal(expected.CustomerBookChoices, loaded.CustomerBookChoices);
            Assert.Equal(expected.CustomerPipelineChoices, loaded.CustomerPipelineChoices);
            Assert.Equal(expected.CustomerListOnePipelineChoices, loaded.CustomerListOnePipelineChoices);
            Assert.Equal(expected, loaded with
            {
                CustomerBoardChoices = expected.CustomerBoardChoices,
                CustomerBookChoices = expected.CustomerBookChoices,
                CustomerPipelineChoices = expected.CustomerPipelineChoices,
                CustomerListOnePipelineChoices = expected.CustomerListOnePipelineChoices,
            });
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

    [Theory]
    [InlineData(true, null, true)]
    [InlineData(true, false, false)]
    [InlineData(false, null, false)]
    [InlineData(false, true, true)]
    public async Task StartingWithTheSystem_FollowsThePlatform_UntilTheMemberChooses(bool onByDefault, bool? chosen, bool registered)
    {
        InMemoryStartupRegistrationService startup = new() { IsOnByDefault = onByDefault };
        InMemoryUserPreferencesStore store = new();
        await store.SaveAsync(new UserPreferences { StartsWithSystem = chosen }).ConfigureAwait(true);
        FakeTimeProvider time = new();
        SettingsViewModel settings = new(
            new LocalizationService(),
            store,
            new SimulatedStorageUsageService(time),
            time,
            static () => Task.CompletedTask,
            startup);

        await settings.LoadAsync().ConfigureAwait(true);

        Assert.Equal(registered, settings.StartOnSystemStartup);
        Assert.Equal(registered, startup.IsRegistered);
    }

    // Windows alone has a registry; there the service writes the user's own Run key, which no test may touch.
    [Fact]
    public void WindowsRunEntry_StartsInTheTray_AndReplacesTheFileOfAnEarlierBuild()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        string keyPath = $"Software\\NxTests\\{Guid.NewGuid():N}";
        string earlierFile = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.cmd");
        File.WriteAllText(earlierFile, "start");
        Nx.Shell.Platform.WindowsRunEntry entry = new(keyPath, earlierFile);
        try
        {
            Assert.True(entry.Exists());

            entry.Write("C:\\Người dùng\\Nx.exe");

            Assert.False(File.Exists(earlierFile));
            Assert.True(entry.Exists());
            using (Microsoft.Win32.RegistryKey key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(keyPath)!)
            {
                Assert.Equal("\"C:\\Người dùng\\Nx.exe\" --tray", key.GetValue(Path.GetFileNameWithoutExtension(earlierFile)));
            }

            entry.Remove();
            Assert.False(entry.Exists());
        }
        finally
        {
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false);
        }
    }

    [Fact]
    public async Task DesktopStartupRegistrationService_CreatesAndDeletesStartupEntry()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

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

        AppShellViewModel shell = ShowcaseShellFactory.Create(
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

                // 2b. Account & Security: Password validation & ChangeOwnPasswordAsync wiring.
                shell.Settings.Password.CurrentPasswordInput = "initial-secret";
                shell.Settings.Password.NewPasswordInput = "short";
                shell.Settings.Password.ConfirmNewPasswordInput = "short";
                await shell.Settings.Password.ChangePasswordCommand.ExecuteAsync(null).ConfigureAwait(true);
                Assert.False(shell.Settings.Password.IsPasswordChangeSucceeded);
                Assert.True(shell.Settings.Password.HasPasswordChangeFeedback);

                shell.Settings.Password.NewPasswordInput = "NewStrongPass123!";
                shell.Settings.Password.ConfirmNewPasswordInput = "Mismatch123!";
                await shell.Settings.Password.ChangePasswordCommand.ExecuteAsync(null).ConfigureAwait(true);
                Assert.False(shell.Settings.Password.IsPasswordChangeSucceeded);

                shell.Settings.Password.ConfirmNewPasswordInput = "NewStrongPass123!";
                shell.Settings.Password.RevokeOtherSessionsOnPasswordChange = true;
                await shell.Settings.Password.ChangePasswordCommand.ExecuteAsync(null).ConfigureAwait(true);
                Assert.True(shell.Settings.Password.IsPasswordChangeSucceeded);
                Assert.Equal(string.Empty, shell.Settings.Password.CurrentPasswordInput);
                Assert.Equal(string.Empty, shell.Settings.Password.NewPasswordInput);
                Assert.Equal(string.Empty, shell.Settings.Password.ConfirmNewPasswordInput);
                Assert.True(activeSession.LastPasswordChangeRevokedOthers);

                // Old password is now rejected.
                shell.Settings.Password.CurrentPasswordInput = "initial-secret";
                shell.Settings.Password.NewPasswordInput = "AnotherStrongPass123!";
                shell.Settings.Password.ConfirmNewPasswordInput = "AnotherStrongPass123!";
                await shell.Settings.Password.ChangePasswordCommand.ExecuteAsync(null).ConfigureAwait(true);
                Assert.False(shell.Settings.Password.IsPasswordChangeSucceeded);

                // 3. Privacy: SendTypingIndicator.
                shell.Settings.SendTypingIndicator = true;
                shell.ActiveWorkspace!.MessageComposer.ComposerText = "Xin chao";
                Assert.True(activeSession.TypingHistory[^1].IsTyping);

                shell.Settings.SendTypingIndicator = false;
                Assert.False(activeSession.TypingHistory[^1].IsTyping);
                shell.ActiveWorkspace.MessageComposer.ComposerText = string.Empty;

                // 4. Sync & Backup: AutoPreloadMediaOnSync toggles attachment preview cards live.
                Guid backendRoomId = Guid.Parse("01930000-0000-7000-8000-000000001001");
                await shell.ActiveWorkspace.SelectRoomAsync(backendRoomId).ConfigureAwait(true);
                MessageEntryViewModel attachmentMsg = shell.ActiveWorkspace.MessageTimeline.TimelineEntries
                    .OfType<MessageEntryViewModel>()
                    .First(static m => m.HasAttachment);
                Assert.True(attachmentMsg.IsAttachmentPreviewLoaded);

                shell.Settings.AutoPreloadMediaOnSync = false;
                MessageEntryViewModel collapsedAttachment = shell.ActiveWorkspace.MessageTimeline.TimelineEntries
                    .OfType<MessageEntryViewModel>()
                    .First(static m => m.HasAttachment);
                Assert.False(collapsedAttachment.IsAttachmentPreviewLoaded);
                Assert.True(collapsedAttachment.ShowAttachmentLoadButton);
                collapsedAttachment.PrimaryAttachmentCardActionCommand.Execute(null);
                Assert.True(collapsedAttachment.IsAttachmentPreviewLoaded);

                // 7. Notification: EnableNotifications + EnableNotificationSound + TestNotification + background room alert.
                shell.Settings.EnableNotifications = true;
                shell.Settings.EnableNotificationSound = true;
                shell.Settings.TestNotificationCommand.Execute(null);
                Assert.True(shell.Toast.IsVisible);
                Assert.Equal(1, notifications.SoundPlayedCount);
                shell.Toast.DismissCommand.Execute(null);

                Guid dmRoomId = Guid.Parse("01930000-0000-7000-8000-000000001002");
                _ = activeSession.SimulateIncomingMessage(dmRoomId, "Nguyễn Minh Anh", "Đã gửi tài liệu mới");
                Assert.True(shell.Toast.IsVisible);
                Assert.Equal(2, notifications.SoundPlayedCount);

                await shell.Toast.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
                Assert.Equal(dmRoomId, shell.ActiveWorkspace.Room.ActiveRoomId);

                shell.Settings.EnableNotificationSound = false;
                _ = activeSession.SimulateIncomingMessage(backendRoomId, "Nguyễn Minh Anh", "Tin nhắn không âm thanh");
                Assert.True(shell.Toast.IsVisible);
                Assert.Equal(2, notifications.SoundPlayedCount);
                shell.Toast.DismissCommand.Execute(null);

                shell.Settings.EnableNotifications = false;
                _ = activeSession.SimulateIncomingMessage(backendRoomId, "Nguyễn Minh Anh", "Tin nhắn khi tắt thông báo");
                Assert.False(shell.Toast.IsVisible);
                Assert.Equal(2, notifications.SoundPlayedCount);

                // 9. Utilities: SuggestClipboardLinks + InsertSuggestedClipboardLinkCommand.
                clipboard.ClipboardText = "Xem hướng dẫn tại https://docs.ppnsystems.vn/huong-dan ngay";
                shell.Settings.SuggestClipboardLinks = true;
                await shell.ActiveWorkspace.MessageComposer.ClipboardLink.RefreshClipboardSuggestionAsync().ConfigureAwait(true);
                Assert.True(shell.ActiveWorkspace.MessageComposer.ClipboardLink.HasSuggestedClipboardLink);
                Assert.Equal("https://docs.ppnsystems.vn/huong-dan", shell.ActiveWorkspace.MessageComposer.ClipboardLink.SuggestedClipboardLink);

                shell.ActiveWorkspace.MessageComposer.ClipboardLink.InsertSuggestedClipboardLinkCommand.Execute(null);
                Assert.Contains("https://docs.ppnsystems.vn/huong-dan", shell.ActiveWorkspace.MessageComposer.ComposerText, StringComparison.Ordinal);
                Assert.False(shell.ActiveWorkspace.MessageComposer.ClipboardLink.HasSuggestedClipboardLink);

                shell.ActiveWorkspace.MessageComposer.ComposerText = string.Empty;
                shell.Settings.SuggestClipboardLinks = true;
                await shell.ActiveWorkspace.MessageComposer.ClipboardLink.RefreshClipboardSuggestionAsync().ConfigureAwait(true);
                Assert.True(shell.ActiveWorkspace.MessageComposer.ClipboardLink.HasSuggestedClipboardLink);
                shell.Settings.SuggestClipboardLinks = false;
                Assert.False(shell.ActiveWorkspace.MessageComposer.ClipboardLink.HasSuggestedClipboardLink);

                // 9b. Utilities: Screen capture with & without Nx window attaches screenshot & sends into timeline.
                await shell.CaptureScreenCommand.ExecuteAsync(true).ConfigureAwait(true);
                Assert.Equal(1, screenCapture.CaptureWithWindowCount);
                Assert.True(shell.ActiveWorkspace.MessageComposer.Attachments.HasPendingAttachment);
                Assert.True(shell.ActiveWorkspace.MessageComposer.CanSendMessage);
                await shell.ActiveWorkspace.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);
                Assert.False(shell.ActiveWorkspace.MessageComposer.Attachments.HasPendingAttachment);
                Assert.True(shell.ActiveWorkspace.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Last().HasAttachment);

                await shell.CaptureScreenCommand.ExecuteAsync(false).ConfigureAwait(true);
                Assert.Equal(1, screenCapture.CaptureWithoutWindowCount);
                Assert.True(shell.ActiveWorkspace.MessageComposer.Attachments.HasPendingAttachment);
            }
        }
    }

    [Fact]
    public async Task AppShellViewModel_HasMultipleServers_TogglesWithAttachedScopes()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 17, 17, 0, 0, TimeSpan.Zero));
        AppShellViewModel shell = ShowcaseShellFactory.Create(
            new SynchronousUIDispatcher(),
            time,
            startInWorkspace: false);

        await using (shell.ConfigureAwait(true))
        {
            ShowcaseWorkspaceSession firstSession = new(time);
            await using (firstSession.ConfigureAwait(true))
            {
                ShowcaseWorkspaceSession innerSecond = new(time);
                await using (innerSecond.ConfigureAwait(true))
                {
                    SecondScopeSession secondSession = new(innerSecond);
                    await using (secondSession.ConfigureAwait(true))
                    {
                        await shell.AttachSessionAsync(firstSession).ConfigureAwait(true);
                        Assert.False(shell.HasMultipleServers);

                        await shell.AttachSessionAsync(secondSession).ConfigureAwait(true);
                        Assert.True(shell.HasMultipleServers);

                        await shell.SignOutActiveScopeCommand.ExecuteAsync(null).ConfigureAwait(true);
                        Assert.False(shell.HasMultipleServers);
                    }
                }
            }
        }
    }

    internal sealed class SecondScopeSession : IWorkspaceSession
    {
        private readonly ShowcaseWorkspaceSession _inner;

        public SecondScopeSession(ShowcaseWorkspaceSession inner)
        {
            _inner = inner;
            this.Account = inner.Account with
            {
                ScopeKey = "second-scope",
                OrganizationId = Guid.Parse("01930000-0000-7000-8000-000000000002"),
                OrganizationName = "Second Organization",
                OrganizationSlug = "second-organization",
            };
        }

        public ServerAccountDescriptor Account { get; }

        public bool IsPasswordChangeRequired => false;

        public event Action? PasswordChangeRequirementEnded
        {
            add => _inner.PasswordChangeRequirementEnded += value;
            remove => _inner.PasswordChangeRequirementEnded -= value;
        }

        public event Action<Guid, Guid, ChannelPollItem>? ChannelPollChanged { add { } remove { } }

        public bool CanReadChannelPolls => false;

        public Task<ChannelPollRefresh> RefreshChannelPollAsync(Guid roomId, Guid messageId, CancellationToken ct = default) => throw new NotSupportedException();

        public bool CanActOnChannelPolls => false;

        public Task<ChannelPollActResult> VoteChannelPollAsync(Guid roomId, Guid messageId, int version, IReadOnlyList<int> positions, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<ChannelPollActResult> EndChannelPollAsync(Guid roomId, Guid messageId, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<ChannelPollActResult> CreateChannelPollAsync(Guid roomId, NewChannelPoll poll, CancellationToken ct = default) => throw new NotSupportedException();

        public string? ChannelPollMemberName(Guid memberId) => null;

        public event Action<Guid, Guid, PollItem>? PollChanged
        {
            add => _inner.PollChanged += value;
            remove => _inner.PollChanged -= value;
        }

        public Task<OpStatus> CreatePollAsync(Guid roomId, Guid clientMessageId, NewPoll poll, CancellationToken ct = default)
            => _inner.CreatePollAsync(roomId, clientMessageId, poll, ct);

        public Task<OpStatus> VotePollAsync(Guid roomId, Guid messageId, int optionMask, CancellationToken ct = default)
            => _inner.VotePollAsync(roomId, messageId, optionMask, ct);

        public Task<OpStatus> ClosePollAsync(Guid roomId, Guid messageId, CancellationToken ct = default)
            => _inner.ClosePollAsync(roomId, messageId, ct);

        public Task RefreshPollsAsync(Guid roomId, IReadOnlyList<Guid> messageIds, CancellationToken ct = default)
            => _inner.RefreshPollsAsync(roomId, messageIds, ct);

        public Task<(OpStatus Status, IReadOnlyList<PollVoterItem> Voters, bool HasMore)> ListPollVotersAsync(Guid roomId, Guid messageId, int optionIndex, Guid afterMemberId, CancellationToken ct = default)
            => _inner.ListPollVotersAsync(roomId, messageId, optionIndex, afterMemberId, ct);

        public IChannelFriendRequestClient? FriendRequestClient => null;

        public IGroupParticipantClient? GroupParticipantClient => null;

        public IConversationHistoryClient? ConversationHistoryClient => null;

        public event Action? AnnouncementsChanged
        {
            add => _inner.AnnouncementsChanged += value;
            remove => _inner.AnnouncementsChanged -= value;
        }

        public Task<(OpStatus Status, System.Collections.Generic.IReadOnlyList<AnnouncementItem> Announcements)> ListAnnouncementsAsync(CancellationToken ct = default)
            => _inner.ListAnnouncementsAsync(ct);

        public Task<OpStatus> DismissAnnouncementAsync(Guid announcementId, CancellationToken ct = default)
            => _inner.DismissAnnouncementAsync(announcementId, ct);

        public event Action? OrganizationProfileChanged
        {
            add => _inner.OrganizationProfileChanged += value;
            remove => _inner.OrganizationProfileChanged -= value;
        }

        public bool CanManageOrganizationProfile => _inner.CanManageOrganizationProfile;

        public Task<PublicChannelPage> ListPublicChannelsAsync(string query, Guid afterRoomId, CancellationToken ct = default)
            => _inner.ListPublicChannelsAsync(query, afterRoomId, ct);

        public Task<OpStatus> JoinPublicChannelAsync(Guid roomId, CancellationToken ct = default)
            => _inner.JoinPublicChannelAsync(roomId, ct);

        public Task<(OpStatus Status, Guid ObjectId)> UploadOrganizationLogoAsync(PickedMediaFile file, CancellationToken ct = default)
            => _inner.UploadOrganizationLogoAsync(file, ct);

        public Task<OpStatus> SetOrganizationLogoAsync(Guid objectId, CancellationToken ct = default)
            => _inner.SetOrganizationLogoAsync(objectId, ct);

        public event Action<ChatMessageItem>? MessageReceived
        {
            add => _inner.MessageReceived += value;
            remove => _inner.MessageReceived -= value;
        }

        public event Action<Guid, long, int>? RoomReadStateUpdated
        {
            add => _inner.RoomReadStateUpdated += value;
            remove => _inner.RoomReadStateUpdated -= value;
        }

        public bool LastRoomListLoadFailed => false;

        public bool LastConversationListLoadFailed => false;

        public bool HasNoChannelAccount => false;

        public System.Threading.Tasks.Task<System.Collections.Generic.IReadOnlyList<ConversationRoomItem>> LoadRoomsAsync(CancellationToken ct = default)
            => _inner.LoadRoomsAsync(ct);

        public System.Threading.Tasks.Task<System.Collections.Generic.IReadOnlyList<ChatMessageItem>> LoadMessagesAsync(Guid roomId, CancellationToken ct = default)
            => _inner.LoadMessagesAsync(roomId, ct);

        public bool LastMessageLoadFailed(Guid roomId) => _inner.LastMessageLoadFailed(roomId);

        public System.Threading.Tasks.Task<System.Collections.Generic.IReadOnlyList<ConversationMemberItem>> LoadMembersAsync(Guid roomId, CancellationToken ct = default)
            => _inner.LoadMembersAsync(roomId, ct);

        public System.Threading.Tasks.Task<LoadQuickRepliesResult> LoadQuickRepliesAsync(CancellationToken ct = default)
            => _inner.LoadQuickRepliesAsync(ct);

        public System.Threading.Tasks.Task<ChatMessageItem> SendMessageAsync(
            Guid roomId,
            Guid clientMessageId,
            string body,
            QuoteReplyPreview? quoteReply,
            bool isInternalNote,
            System.Collections.Generic.IReadOnlyList<Guid> mentionIds,
            bool mentionAll,
            System.Collections.Generic.IReadOnlyList<ChannelMentionWire> channelMentions,
            CancellationToken ct = default)
            => _inner.SendMessageAsync(roomId, clientMessageId, body, quoteReply, isInternalNote, mentionIds, mentionAll, channelMentions, ct);

        public System.Threading.Tasks.Task<(Nx.Contracts.Common.OpStatus Status, System.Collections.Generic.IReadOnlyList<ReactionSummaryItem> Reactions)> ToggleReactionAsync(
            Guid roomId,
            Guid messageId,
            string emoji,
            CancellationToken ct = default)
            => _inner.ToggleReactionAsync(roomId, messageId, emoji, ct);

        public System.Threading.Tasks.Task<Nx.Contracts.Common.OpStatus> MarkReadAsync(Guid roomId, long upToRoomSeq, CancellationToken ct = default)
            => _inner.MarkReadAsync(roomId, upToRoomSeq, ct);

        public Nx.UI.Core.Abstractions.IRoomPresenceSource Presence => _inner.Presence;

        public System.Threading.Tasks.Task SendTypingAsync(Guid roomId, bool isTyping, CancellationToken ct = default)
            => _inner.SendTypingAsync(roomId, isTyping, ct);

        public ValueTask DisposeAsync() => _inner.DisposeAsync();

        public Task<System.Collections.Generic.IReadOnlyList<ConversationRoomItem>> LoadCachedRoomsAsync(CancellationToken ct = default)
            => Task.FromResult<System.Collections.Generic.IReadOnlyList<ConversationRoomItem>>([]);

        public Task<System.Collections.Generic.IReadOnlyList<ChatMessageItem>> LoadCachedMessagesAsync(Guid roomId, CancellationToken ct = default)
            => Task.FromResult<System.Collections.Generic.IReadOnlyList<ChatMessageItem>>([]);

        public Task<System.Collections.Generic.IReadOnlyList<ConversationMemberItem>> LoadCachedMembersAsync(Guid roomId, CancellationToken ct = default)
            => Task.FromResult<System.Collections.Generic.IReadOnlyList<ConversationMemberItem>>([]);

        public Task<System.Collections.Generic.IReadOnlyList<ConversationLabelItem>> LoadCachedLabelsAsync(CancellationToken ct = default)
            => Task.FromResult<System.Collections.Generic.IReadOnlyList<ConversationLabelItem>>([]);

        public Task<System.Collections.Generic.IReadOnlyDictionary<Guid, RoomDraftState>> LoadDraftsAsync(CancellationToken ct = default)
            => Task.FromResult<System.Collections.Generic.IReadOnlyDictionary<Guid, RoomDraftState>>(new System.Collections.Generic.Dictionary<Guid, RoomDraftState>());

        public Task SaveDraftAsync(Guid roomId, RoomDraftState? draft, CancellationToken ct = default)
            => Task.CompletedTask;

        public bool IsRoomKindKnown(Guid roomId) => true;

        public Task<System.Collections.Generic.IReadOnlyList<KeptMessage>> LoadKeptMessagesAsync(CancellationToken ct = default)
            => Task.FromResult<System.Collections.Generic.IReadOnlyList<KeptMessage>>([]);

        public Task SaveKeptMessageAsync(KeptMessage kept, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task RemoveKeptMessageAsync(Guid roomId, Guid clientMessageId, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task<System.Collections.Generic.IReadOnlyDictionary<Guid, string>> LoadSavedAttachmentPathsAsync(CancellationToken ct = default)
            => Task.FromResult<System.Collections.Generic.IReadOnlyDictionary<Guid, string>>(new System.Collections.Generic.Dictionary<Guid, string>());

        public Task SetSavedAttachmentPathAsync(Guid messageId, string localPath, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task<ConversationRoomItem?> CreateChannelAsync(
            string name,
            string topic,
            bool isPrivate = true,
            System.Collections.Generic.IReadOnlyList<Guid>? initialMemberIds = null,
            CancellationToken ct = default)
            => _inner.CreateChannelAsync(name, topic, isPrivate, initialMemberIds, ct);

        public Task<(OpStatus Status, int MinPasswordLength)> ChangeOwnPasswordAsync(
            string currentPassword,
            string newPassword,
            bool revokeOtherSessions = false,
            CancellationToken ct = default)
            => _inner.ChangeOwnPasswordAsync(currentPassword, newPassword, revokeOtherSessions, ct);

        public Task<(OpStatus Status, System.Collections.Generic.IReadOnlyList<DeviceSessionItem> Sessions)> ListOwnDeviceSessionsAsync(CancellationToken ct = default)
            => _inner.ListOwnDeviceSessionsAsync(ct);

        public Task<OpStatus> RevokeOwnDeviceSessionAsync(Guid deviceSessionId, CancellationToken ct = default)
            => _inner.RevokeOwnDeviceSessionAsync(deviceSessionId, ct);

        public event Action<System.Collections.Generic.IReadOnlyList<ConversationLabelItem>>? LabelsChanged
        {
            add => _inner.LabelsChanged += value;
            remove => _inner.LabelsChanged -= value;
        }

        public System.Threading.Tasks.Task<MemberSearchPage> SearchOrganizationMembersAsync(string query, MemberSearchCursor? after = null, CancellationToken ct = default)
            => _inner.SearchOrganizationMembersAsync(query, after, ct);

        public System.Threading.Tasks.Task<System.Collections.Generic.IReadOnlyDictionary<Guid, string>> ResolveMemberNamesAsync(System.Collections.Generic.IReadOnlyList<Guid> memberIds, CancellationToken ct = default)
            => _inner.ResolveMemberNamesAsync(memberIds, ct);

        public Task<ConversationRoomItem?> OpenDirectConversationAsync(Guid peerMemberId, CancellationToken ct = default)
            => _inner.OpenDirectConversationAsync(peerMemberId, ct);

        public System.Threading.Tasks.Task<System.Collections.Generic.IReadOnlyList<ConversationLabelItem>> LoadLabelsAsync(CancellationToken ct = default)
            => _inner.LoadLabelsAsync(ct);

        public event Action? ContactsChanged
        {
            add => _inner.ContactsChanged += value;
            remove => _inner.ContactsChanged -= value;
        }

        public Task<ContactsSnapshot> LoadContactsAsync(CancellationToken ct = default)
            => _inner.LoadContactsAsync(ct);

        public Task<(OpStatus Status, Guid RequestId, bool AutoAccepted)> SendFriendRequestAsync(
            Guid targetMemberId,
            string greeting,
            string source,
            CancellationToken ct = default)
            => _inner.SendFriendRequestAsync(targetMemberId, greeting, source, ct);

        public Task<OpStatus> RespondFriendRequestAsync(Guid requestId, bool accept, CancellationToken ct = default)
            => _inner.RespondFriendRequestAsync(requestId, accept, ct);

        public Task<OpStatus> CancelFriendRequestAsync(Guid requestId, CancellationToken ct = default)
            => _inner.CancelFriendRequestAsync(requestId, ct);

        public Task<OpStatus> RemoveFriendAsync(Guid peerMemberId, CancellationToken ct = default)
            => _inner.RemoveFriendAsync(peerMemberId, ct);

        public Task<OpStatus> SendRoomInvitationAsync(Guid roomId, Guid inviteeMemberId, CancellationToken ct = default)
            => _inner.SendRoomInvitationAsync(roomId, inviteeMemberId, ct);

        public Task<OpStatus> RespondRoomInvitationAsync(Guid invitationId, bool accept, CancellationToken ct = default)
            => _inner.RespondRoomInvitationAsync(invitationId, accept, ct);

        public Task<OpStatus> SetStrangerMessagingPrivacyAsync(bool allowStrangerMessages, CancellationToken ct = default)
            => _inner.SetStrangerMessagingPrivacyAsync(allowStrangerMessages, ct);

        public Task<(OpStatus Status, ConversationLabelItem? Label)> UpsertLabelAsync(
            Guid labelId,
            string name,
            byte colorIndex,
            int sortOrder,
            System.Collections.Generic.IReadOnlyList<Guid> roomIds,
            CancellationToken ct = default)
            => _inner.UpsertLabelAsync(labelId, name, colorIndex, sortOrder, roomIds, ct);

        public Task<OpStatus> DeleteLabelAsync(Guid labelId, CancellationToken ct = default)
            => _inner.DeleteLabelAsync(labelId, ct);

        public Task<OpStatus> SetRoomLabelsAsync(
            Guid roomId,
            System.Collections.Generic.IReadOnlyList<Guid> labelIds,
            CancellationToken ct = default)
            => _inner.SetRoomLabelsAsync(roomId, labelIds, ct);

        public Task<(OpStatus Status, MemberProfileModel? Profile)> GetMemberProfileAsync(
            Guid? targetMemberId = null,
            CancellationToken ct = default)
            => _inner.GetMemberProfileAsync(targetMemberId, ct);

        public Task<(OpStatus Status, MemberProfileModel? Profile)> ReadOwnProfileAsync(CancellationToken ct = default)
            => _inner.ReadOwnProfileAsync(ct);

        public Task<(OpStatus Status, MemberProfileModel? Profile)> UpdateOwnProfileAsync(
            string displayName,
            string bioDescription,
            Nx.Contracts.Identity.Members.MemberGender gender,
            byte birthDay,
            byte birthMonth,
            short birthYear,
            string phoneNumber,
            Guid avatarObjectId,
            Guid coverObjectId,
            CancellationToken ct = default)
            => _inner.UpdateOwnProfileAsync(displayName, bioDescription, gender, birthDay, birthMonth, birthYear, phoneNumber, avatarObjectId, coverObjectId, ct);

        public Task<(OpStatus Status, Guid ObjectId)> UploadProfileImageAsync(
            Nx.Contracts.Storage.StorageObjectPurpose purpose,
            PickedMediaFile file,
            CancellationToken ct = default)
            => _inner.UploadProfileImageAsync(purpose, file, ct);

        public Task<OpStatus> AddRoomMembersAsync(Guid roomId, System.Collections.Generic.IReadOnlyList<Guid> memberIds, CancellationToken ct = default)
            => _inner.AddRoomMembersAsync(roomId, memberIds, ct);

        public Task<OpStatus> RemoveRoomMemberAsync(Guid roomId, Guid targetMemberId, CancellationToken ct = default)
            => _inner.RemoveRoomMemberAsync(roomId, targetMemberId, ct);

        public Task<OpStatus> SetRoomMemberRoleAsync(Guid roomId, Guid targetMemberId, Nx.Contracts.Chat.Rooms.RoomMemberRole role, CancellationToken ct = default)
            => _inner.SetRoomMemberRoleAsync(roomId, targetMemberId, role, ct);

        public Task<OpStatus> UpdateRoomProfileAsync(Guid roomId, string name, string topic, Guid avatarObjectId, CancellationToken ct = default)
            => _inner.UpdateRoomProfileAsync(roomId, name, topic, avatarObjectId, ct);

        public Task<(OpStatus Status, Guid ObjectId)> UploadRoomAvatarAsync(Guid roomId, PickedMediaFile file, CancellationToken ct = default)
            => _inner.UploadRoomAvatarAsync(roomId, file, ct);

        public Task<OpStatus> UpdateRoomManagementAsync(
            Guid roomId,
            Nx.Contracts.Chat.Rooms.RoomMemberPermissions memberPermissions,
            bool highlightAdminMessages,
            bool allowNewMemberHistory,
            int disappearingSeconds,
            CancellationToken ct = default)
            => _inner.UpdateRoomManagementAsync(roomId, memberPermissions, highlightAdminMessages, allowNewMemberHistory, disappearingSeconds, ct);

        public Task<OpStatus> SetRoomSharingBlockedAsync(Guid roomId, bool isBlocked, CancellationToken ct = default)
            => _inner.SetRoomSharingBlockedAsync(roomId, isBlocked, ct);

        public Task<OpStatus> LeaveRoomAsync(Guid roomId, CancellationToken ct = default)
            => _inner.LeaveRoomAsync(roomId, ct);

        public Task<OpStatus> DeleteRoomAsync(Guid roomId, CancellationToken ct = default)
            => _inner.DeleteRoomAsync(roomId, ct);

        public Task<OpStatus> SetRoomPreferenceAsync(Guid roomId, bool isPinned, long mutedUntilUnixMs, bool isHidden, CancellationToken ct = default)
            => _inner.SetRoomPreferenceAsync(roomId, isPinned, mutedUntilUnixMs, isHidden, ct);

        public Task<OpStatus> ClearRoomHistoryAsync(Guid roomId, long upToRoomSeq, CancellationToken ct = default)
            => _inner.ClearRoomHistoryAsync(roomId, upToRoomSeq, ct);

        public Task<OpStatus> ClearRoomHistoryForEveryoneAsync(Guid roomId, long upToRoomSeq, CancellationToken ct = default)
            => _inner.ClearRoomHistoryForEveryoneAsync(roomId, upToRoomSeq, ct);

        public Task<OpStatus> SetMessagePinnedAsync(Guid roomId, Guid messageId, bool isPinned, CancellationToken ct = default)
            => _inner.SetMessagePinnedAsync(roomId, messageId, isPinned, ct);

        public Task<OpStatus> HideMessageForMeAsync(Guid roomId, Guid messageId, CancellationToken ct = default)
            => _inner.HideMessageForMeAsync(roomId, messageId, ct);

        public Task<OpStatus> EditMessageAsync(Guid roomId, Guid messageId, string body, CancellationToken ct = default)
            => _inner.EditMessageAsync(roomId, messageId, body, ct);

        public Task<OpStatus> RecallMessageAsync(Guid roomId, Guid messageId, CancellationToken ct = default)
            => _inner.RecallMessageAsync(roomId, messageId, ct);

        public Task<ChannelRecallResult> RecallChannelMessageAsync(Guid roomId, Guid messageId, CancellationToken ct = default)
            => Task.FromResult(new ChannelRecallResult(OpStatus.Forbidden, Task.FromResult(false)));

        public Task<MessageSearchPage> SearchRoomMessagesAsync(
            Guid roomId,
            string query,
            Guid? senderMemberId = null,
            DateTimeOffset? fromUtc = null,
            DateTimeOffset? toUtc = null,
            int limit = 30,
            MessageSearchCursor? before = null,
            CancellationToken ct = default)
            => _inner.SearchRoomMessagesAsync(roomId, query, senderMemberId, fromUtc, toUtc, limit, before, ct);

        public Task<RoomHistoryPage> LoadRoomHistoryAsync(Guid roomId, long beforeRoomSeq, int limit, CancellationToken ct = default)
            => _inner.LoadRoomHistoryAsync(roomId, beforeRoomSeq, limit, ct);

        public Task<RoomHistoryPage> LoadRoomHistoryAroundAsync(Guid roomId, Guid messageId, int limit, CancellationToken ct = default)
            => _inner.LoadRoomHistoryAroundAsync(roomId, messageId, limit, ct);
        public System.Collections.Generic.IReadOnlyList<ChatMessageItem>? SyncedChanges(Guid roomId)
            => _inner.SyncedChanges(roomId);

        public Task<System.Collections.Generic.IReadOnlyList<ConversationRoomItem>> LoadMutualGroupsAsync(Guid peerMemberId, CancellationToken ct = default)
            => _inner.LoadMutualGroupsAsync(peerMemberId, ct);

        public Task<System.Collections.Generic.IReadOnlyList<RoomBoardEntryItem>> LoadRoomBoardItemsAsync(Guid roomId, CancellationToken ct = default)
            => _inner.LoadRoomBoardItemsAsync(roomId, ct);

        public Task<(OpStatus Status, RoomBoardEntryItem? Item)> UpsertRoomBoardItemAsync(
            Guid itemId,
            Guid roomId,
            Nx.Contracts.Chat.Board.RoomBoardItemKind kind,
            string title,
            string content,
            DateTimeOffset? dueAtUtc,
            bool isPinned,
            CancellationToken ct = default)
            => _inner.UpsertRoomBoardItemAsync(itemId, roomId, kind, title, content, dueAtUtc, isPinned, ct);

        public Task<OpStatus> DeleteRoomBoardItemAsync(Guid roomId, Guid itemId, CancellationToken ct = default)
            => _inner.DeleteRoomBoardItemAsync(roomId, itemId, ct);

        public Task<ChatMessageItem> SendAttachmentMessageAsync(
            Guid roomId,
            Guid clientMessageId,
            PickedMediaFile file,
            string captionBody,
            QuoteReplyPreview? quoteReply,
            System.Collections.Generic.IReadOnlyList<Guid> mentionIds,
            bool mentionAll,
            CancellationToken ct = default)
            => _inner.SendAttachmentMessageAsync(roomId, clientMessageId, file, captionBody, quoteReply, mentionIds, mentionAll, ct);

        public Task<ChatMessageItem> RepeatAttachmentMessageAsync(
            Guid roomId,
            Guid clientMessageId,
            PickedMediaFile file,
            string captionBody,
            QuoteReplyPreview? quoteReply,
            System.Collections.Generic.IReadOnlyList<Guid> mentionIds,
            bool mentionAll,
            CancellationToken ct = default)
            => _inner.RepeatAttachmentMessageAsync(roomId, clientMessageId, file, captionBody, quoteReply, mentionIds, mentionAll, ct);

        public Task<ChatMessageItem> ForwardAttachmentMessageAsync(
            Guid roomId,
            Guid clientMessageId,
            ChatAttachmentPreview attachment,
            string captionBody,
            CancellationToken ct = default)
            => _inner.ForwardAttachmentMessageAsync(roomId, clientMessageId, attachment, captionBody, ct);

        public Task<byte[]?> DownloadObjectBytesAsync(Guid objectId, CancellationToken ct = default)
            => _inner.DownloadObjectBytesAsync(objectId, ct);

        public bool IsObjectCachedLocally(Guid objectId) => false;

        public Task<byte[]?> TryReadCachedObjectBytesAsync(Guid objectId, CancellationToken ct = default)
            => Task.FromResult<byte[]?>(null);

        public event Action<System.Collections.Generic.IReadOnlyList<ConversationLabelItem>>? OmnichannelLabelsChanged
        {
            add => _inner.OmnichannelLabelsChanged += value;
            remove => _inner.OmnichannelLabelsChanged -= value;
        }

#pragma warning disable CS0067 // The second scope never raises omnichannel conversation changes.
        public event Action<ConversationRoomItem>? OmnichannelConversationChanged;

        public event Action<System.Collections.Generic.IReadOnlyList<ChannelAccountNoticeItem>>? ChannelAccountNoticesChanged;
#pragma warning restore CS0067

        public event Action<Guid>? OmnichannelConversationGone
        {
            add { }
            remove { }
        }

        public event Action<Guid>? OmnichannelMessagesCaughtUp
        {
            add { }
            remove { }
        }

        public string? FindChannelAccountName(Guid channelAccountId) => null;

        public Task<System.Collections.Generic.IReadOnlyList<ChannelAccountNoticeItem>> LoadChannelAccountNoticesAsync(CancellationToken ct = default)
            => Task.FromResult<System.Collections.Generic.IReadOnlyList<ChannelAccountNoticeItem>>([]);

        public Task<(OpStatus Status, System.Collections.Generic.IReadOnlyList<Guid> AssigneeIds, string AssigneeSummary)> SetOmnichannelAssigneesAsync(
            Guid roomId,
            System.Collections.Generic.IReadOnlyList<Guid> assigneeMemberIds,
            CancellationToken ct = default)
            => _inner.SetOmnichannelAssigneesAsync(roomId, assigneeMemberIds, ct);

        public Task<(OpStatus Status, ConversationRoomItem? Room)> MakeOmnichannelConversationKnownAsync(Guid roomId, CancellationToken ct = default)
            => _inner.MakeOmnichannelConversationKnownAsync(roomId, ct);

        public Task<OpStatus> UpdateOmnichannelCustomerInfoAsync(Guid roomId, string customerName, string customerHandle, CancellationToken ct = default)
            => _inner.UpdateOmnichannelCustomerInfoAsync(roomId, customerName, customerHandle, ct);

        public Task<OpStatus> MergeOmnichannelCustomersAsync(Guid roomId, System.Collections.Generic.IReadOnlyList<Guid> sourceContactIds, CancellationToken ct = default)
            => _inner.MergeOmnichannelCustomersAsync(roomId, sourceContactIds, ct);

        public event Action<System.Collections.Generic.IReadOnlyList<QuickReplyTemplate>>? QuickRepliesChanged
        {
            add { }
            remove { }
        }

        public event Action<bool>? OrganizationAdminChanged
        {
            add { }
            remove { }
        }

        public event Action<OmnichannelPermissionSet>? OmnichannelPermissionsChanged
        {
            add { }
            remove { }
        }

        public OmnichannelPermissionSet OmnichannelPermissions => _inner.OmnichannelPermissions;

        public bool IsChannelAccountManager(Guid channelAccountId) => _inner.IsChannelAccountManager(channelAccountId);

        public IAgentAvailabilityClient? AgentAvailabilityClient => _inner.AgentAvailabilityClient;

        public ICustomerCareClient? CustomerCareClient => _inner.CustomerCareClient;

        public ICustomerBook? CustomerBook => _inner.CustomerBook;

        public IInboxClient? InboxClient => _inner.InboxClient;

        public void CloseOverseeRooms() => _inner.CloseOverseeRooms();

        public Task<(OpStatus Status, bool HasMore, System.Collections.Generic.IReadOnlyList<ConversationRoomItem> Rooms)> ListOverseeRoomsAsync(
            Guid afterRoomId,
            int limit = 50,
            CancellationToken ct = default)
            => _inner.ListOverseeRoomsAsync(afterRoomId, limit, ct);

        public Task<(OpStatus Status, bool HasMore, System.Collections.Generic.IReadOnlyList<ChatMessageItem> Messages)> ReadOverseeRoomHistoryAsync(
            Guid roomId,
            long beforeRoomSeq,
            int limit = 50,
            CancellationToken ct = default)
            => _inner.ReadOverseeRoomHistoryAsync(roomId, beforeRoomSeq, limit, ct);

        public event Action<System.Collections.Generic.IReadOnlyList<ConversationRoomItem>>? RoomPreferencesChanged
        {
            add => _inner.RoomPreferencesChanged += value;
            remove => _inner.RoomPreferencesChanged -= value;
        }

        public event Action<Guid, bool>? RoomRemoved
        {
            add => _inner.RoomRemoved += value;
            remove => _inner.RoomRemoved -= value;
        }

        public Task<OpStatus> SetRoomNotifyLevelAsync(Guid roomId, Nx.Contracts.Chat.Rooms.NotifyLevel level, CancellationToken ct = default)
            => _inner.SetRoomNotifyLevelAsync(roomId, level, ct);

        public Task<OpStatus> SetOmnichannelManualUnreadAsync(Guid roomId, bool unread, CancellationToken ct = default)
            => _inner.SetOmnichannelManualUnreadAsync(roomId, unread, ct);

        public Task<System.Collections.Generic.IReadOnlyList<PhoneDuplicateItem>> ListPhoneDuplicatesAsync(Guid contactId, CancellationToken ct = default)
            => _inner.ListPhoneDuplicatesAsync(contactId, ct);

        public Task<(OpStatus Status, string Phone)> LoadOmnichannelContactAsync(Guid roomId, CancellationToken ct = default)
            => _inner.LoadOmnichannelContactAsync(roomId, ct);

        public Task<(OpStatus Status, System.Collections.Generic.IReadOnlyList<QuickReplyTemplate> Templates)> UpsertQuickReplyAsync(
            Guid id,
            Nx.Contracts.Omnichannel.QuickReplies.QuickReplyScope scope,
            string shortcut,
            string title,
            string content,
            CancellationToken ct = default)
            => _inner.UpsertQuickReplyAsync(id, scope, shortcut, title, content, ct);

        public Task<(OpStatus Status, System.Collections.Generic.IReadOnlyList<QuickReplyTemplate> Templates)> DeleteQuickReplyAsync(
            Guid id,
            CancellationToken ct = default)
            => _inner.DeleteQuickReplyAsync(id, ct);

        public Task<System.Collections.Generic.IReadOnlyList<ConversationLabelItem>> LoadOmnichannelLabelsAsync(CancellationToken ct = default)
            => _inner.LoadOmnichannelLabelsAsync(ct);

        public Task<(OpStatus Status, ConversationLabelItem? Label)> UpsertOmnichannelLabelAsync(
            Guid labelId,
            string name,
            byte colorIndex,
            int sortOrder,
            System.Collections.Generic.IReadOnlyList<Guid> roomIds,
            CancellationToken ct = default)
            => _inner.UpsertOmnichannelLabelAsync(labelId, name, colorIndex, sortOrder, roomIds, ct);

        public Task<OpStatus> DeleteOmnichannelLabelAsync(Guid labelId, CancellationToken ct = default)
            => _inner.DeleteOmnichannelLabelAsync(labelId, ct);

        public Task<OpStatus> SetOmnichannelRoomLabelsAsync(
            Guid roomId,
            System.Collections.Generic.IReadOnlyList<Guid> labelIds,
            CancellationToken ct = default)
            => _inner.SetOmnichannelRoomLabelsAsync(roomId, labelIds, ct);
    }
}

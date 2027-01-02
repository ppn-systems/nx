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
using Nx.UI.Components.Behaviors;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Platform;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Storage.Preferences;
using Nx.UI.Storage.Trust;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Settings;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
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
                new PreferencesKeeper(new FakeUserPreferencesStore(), startsWithSystemByDefault: false),
                new FakeStorageUsageService(time),
                time,
                static () => Task.CompletedTask,
                new FakeStartupRegistrationService());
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
        FakeUserPreferencesStore prefStore = new();
        FakeStorageUsageService storage = new(time);
        AppShellViewModel shell = FakeWorkspaceShell.Create(
            new FakeSynchronousUIDispatcher(),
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
    public async Task ASignInThatIsNotToBeRemembered_LeavesNothingOnTheSignInScreen()
    {
        FakeTimeProvider time = new();
        AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), time, startInWorkspace: false);
        await using (shell.ConfigureAwait(true))
        {
            await shell.Settings.LoadAsync().ConfigureAwait(true);
            shell.Settings.RememberLastSignIn = false;
            shell.ChooseServer.EmailInput = "an@example.com";

            FakeWorkspaceSession session = new(time);
            await using (session.ConfigureAwait(true))
            {
                await shell.AttachSessionAsync(session).ConfigureAwait(true);

                Assert.Equal(string.Empty, shell.ChooseServer.EmailInput);
            }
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
            string property = written.Single(static p => p.Key.Equals("customerViewChoices", StringComparison.OrdinalIgnoreCase)).Key;
            _ = written.Remove(property);
            await File.WriteAllTextAsync(tempPath, written.ToJsonString()).ConfigureAwait(true);

            Assert.Empty((await store.LoadAsync().ConfigureAwait(true)).CustomerViewChoices);
            AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), preferencesStore: store);
            await using (shell.ConfigureAwait(true))
            {
                await shell.Settings.LoadAsync().ConfigureAwait(true);

                Assert.Equal(ThemePreference.Dark, shell.Settings.ToPreferences().Theme);
                Assert.Empty(shell.Settings.ToPreferences().CustomerViewChoices);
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
                CustomerViewChoices = new Dictionary<string, CustomerViewChoice>
                {
                    ["0123456789abcdef"] = new() { Board = true, PipelineId = Guid.Parse("01930000-0000-7000-8000-00000000d101"), OnePipelineList = true },
                    ["fedcba9876543210"] = new() { Book = true },
                },
            };

            await store.SaveAsync(expected).ConfigureAwait(true);
            UserPreferences loaded = await store.LoadAsync().ConfigureAwait(true);
            Assert.Equal(expected.CustomerViewChoices, loaded.CustomerViewChoices);
            Assert.Equal(expected, loaded with { CustomerViewChoices = expected.CustomerViewChoices });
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
        FakeStartupRegistrationService startup = new() { IsOnByDefault = onByDefault };
        FakeUserPreferencesStore store = new();
        await store.SaveAsync(new UserPreferences { StartsWithSystem = chosen }).ConfigureAwait(true);
        FakeTimeProvider time = new();
        SettingsViewModel settings = new(
            new LocalizationService(),
            new PreferencesKeeper(store, onByDefault),
            new FakeStorageUsageService(time),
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
        Nx.Shell.Platform.Desktop.WindowsRunEntry entry = new(keyPath, earlierFile);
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
            Nx.Shell.Platform.Desktop.DesktopStartupRegistrationService service = new("C:\\Program Files\\Nx\\Nx.exe", tempDir);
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
        FakeUserPreferencesStore prefStore = new();
        FakeStorageUsageService storage = new(time);
        FakeStartupRegistrationService startup = new();
        FakeNotificationSoundPlayer notifications = new();
        FakeScreenCaptureService screenCapture = new();
        FakeClipboardService clipboard = new();

        AppShellViewModel shell = FakeWorkspaceShell.Create(
            new FakeSynchronousUIDispatcher(),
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
            FakeWorkspaceSession session = new(time);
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

            FakeWorkspaceSession activeSession = new(time);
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
        AppShellViewModel shell = FakeWorkspaceShell.Create(
            new FakeSynchronousUIDispatcher(),
            time,
            startInWorkspace: false);

        await using (shell.ConfigureAwait(true))
        {
            FakeWorkspaceSession firstSession = new(time);
            await using (firstSession.ConfigureAwait(true))
            {
                IWorkspaceSession secondSession = new ConnectedSessionProbe("second-scope", WorkspaceConnectionState.Connected, organizationId: Guid.Parse("01930000-0000-7000-8000-000000000002"), organization: "Second Organization").Session;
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

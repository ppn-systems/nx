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
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Storage.Preferences;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.ViewModels.Settings;
using Xunit;

namespace Nx.UI.Tests.Shell;

public sealed class PreferencesKeeperTests : IDisposable
{
    private const string Scope = "0123456789abcdef";
    private const string OtherScope = "fedcba9876543210";

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"nx-keeper-{Guid.NewGuid():N}.json");

    // Every property with a value that is not its default, but for RememberLastSignIn: switched off it empties the
    // last sign-in, which has its own test.
    private static readonly Dictionary<string, object> s_everyProperty = new()
    {
        [nameof(UserPreferences.Locale)] = AppLocale.English,
        [nameof(UserPreferences.StartsWithSystem)] = true,
        [nameof(UserPreferences.QuitsOnClose)] = true,
        [nameof(UserPreferences.KnowsItKeepsRunning)] = true,
        [nameof(UserPreferences.RememberLastSignIn)] = true,
        [nameof(UserPreferences.LockOnIdle)] = true,
        [nameof(UserPreferences.SendTypingIndicator)] = false,
        [nameof(UserPreferences.AutoPreloadMediaOnSync)] = false,
        [nameof(UserPreferences.Theme)] = ThemePreference.Dark,
        [nameof(UserPreferences.IsThemeChosen)] = true,
        [nameof(UserPreferences.UseConversationTintBackground)] = true,
        [nameof(UserPreferences.EnableNotifications)] = false,
        [nameof(UserPreferences.HideMessageInNotification)] = true,
        [nameof(UserPreferences.EnableNotificationSound)] = false,
        [nameof(UserPreferences.SendOnEnter)] = false,
        [nameof(UserPreferences.AutoRestoreDrafts)] = false,
        [nameof(UserPreferences.QuickSearchCtrl)] = false,
        [nameof(UserPreferences.QuickSearchAlt)] = true,
        [nameof(UserPreferences.QuickSearchShift)] = true,
        [nameof(UserPreferences.QuickSearchKey)] = "J",
        [nameof(UserPreferences.CaptureWindowCtrl)] = false,
        [nameof(UserPreferences.CaptureWindowAlt)] = false,
        [nameof(UserPreferences.CaptureWindowShift)] = true,
        [nameof(UserPreferences.CaptureWindowKey)] = "J",
        [nameof(UserPreferences.CaptureCleanCtrl)] = false,
        [nameof(UserPreferences.CaptureCleanAlt)] = false,
        [nameof(UserPreferences.CaptureCleanShift)] = true,
        [nameof(UserPreferences.CaptureCleanKey)] = "J",
        [nameof(UserPreferences.SuggestClipboardLinks)] = true,
        [nameof(UserPreferences.EnableMentionSuggestions)] = false,
        [nameof(UserPreferences.EnableQuickReplySuggestions)] = false,
        [nameof(UserPreferences.EnableEmojiShortcuts)] = false,
        [nameof(UserPreferences.LastServerHost)] = "chat.example.com",
        [nameof(UserPreferences.LastOrganizationSlug)] = "vi-du",
        [nameof(UserPreferences.LastEmail)] = "an@example.com",
        [nameof(UserPreferences.LastShownScopeKey)] = Scope,
        [nameof(UserPreferences.CustomerViewChoices)] = new Dictionary<string, CustomerViewChoice>
        {
            [Scope] = new() { Board = false, Book = true, PipelineId = Guid.Parse("01930000-0000-7000-8000-00000000d101"), OnePipelineList = true },
        },
    };

    public void Dispose() => File.Delete(_path);

    [Theory]
    [InlineData(nameof(UserPreferences.UseConversationTintBackground))]
    [InlineData(nameof(UserPreferences.SendOnEnter))]
    public async Task ChangingOnePreference_KeepsEveryOtherOne(string changed)
    {
        PropertyInfo[] properties = typeof(UserPreferences).GetProperties(BindingFlags.Public | BindingFlags.Instance);
        Assert.Equal(properties.Select(static p => p.Name).Order(), s_everyProperty.Keys.Order());

        UserPreferences stored = new();
        foreach (PropertyInfo property in properties)
        {
            property.SetValue(stored, s_everyProperty[property.Name]);
        }

        JsonFileUserPreferencesStore store = new(_path);
        await store.SaveAsync(stored).ConfigureAwait(true);
        SettingsViewModel settings = Settings(new PreferencesKeeper(store, startsWithSystemByDefault: false), new LocalizationService());
        await settings.LoadAsync().ConfigureAwait(true);

        if (changed == nameof(UserPreferences.SendOnEnter))
        {
            settings.SendOnEnter = true;
        }
        else
        {
            settings.UseConversationTintBackground = false;
        }

        UserPreferences after = await store.LoadAsync().ConfigureAwait(true);
        foreach (PropertyInfo property in properties)
        {
            object expected = property.Name != changed
                ? s_everyProperty[property.Name]
                : !(bool)s_everyProperty[property.Name];
            if (expected is Dictionary<string, CustomerViewChoice> choices)
            {
                Assert.Equal(choices, (IReadOnlyDictionary<string, CustomerViewChoice>)property.GetValue(after)!);
            }
            else
            {
                // The name is compared too, so that a failure says which preference was lost.
                Assert.Equal((property.Name, expected), (property.Name, property.GetValue(after)));
            }
        }
    }

    [Fact]
    public async Task ChangesMadeBeforeTheFileIsLoaded_Win_AndLeaveTheRest()
    {
        JsonFileUserPreferencesStore store = new(_path);
        await store.SaveAsync(new UserPreferences
        {
            Theme = ThemePreference.Dark,
            LockOnIdle = true,
            LastShownScopeKey = OtherScope,
            CustomerViewChoices = new Dictionary<string, CustomerViewChoice> { [Scope] = new() { Board = true } },
        }).ConfigureAwait(true);
        PreferencesKeeper keeper = new(store, startsWithSystemByDefault: false);
        SettingsViewModel settings = Settings(keeper, new LocalizationService());

        settings.Theme = ThemePreference.Light;
        settings.SendOnEnter = false;
        keeper.RememberShownAccount(Scope);
        keeper.RecordLastSignIn("chat.example.com", "vi-du", "an@example.com");
        Assert.Equal(ThemePreference.Dark, (await store.LoadAsync().ConfigureAwait(true)).Theme);

        await settings.LoadAsync().ConfigureAwait(true);

        UserPreferences after = await store.LoadAsync().ConfigureAwait(true);
        Assert.Equal(ThemePreference.Light, after.Theme);
        Assert.False(after.SendOnEnter);
        Assert.Equal(Scope, after.LastShownScopeKey);
        Assert.Equal("an@example.com", after.LastEmail);
        Assert.True(after.LockOnIdle);
        Assert.True(after.CustomerViewChoices[Scope].Board);
        Assert.Equal(ThemePreference.Light, settings.Theme);
        Assert.True(settings.LockOnIdle);
    }

    // The file as the version before wrote it, with the four dictionaries of the customer views.
    [Fact]
    public async Task AFileOfTheVersionBefore_KeepsEverythingButTheCustomerViews()
    {
        await File.WriteAllTextAsync(_path, """
            {
              "Locale": 1, "StartsWithSystem": false, "QuitsOnClose": true, "KnowsItKeepsRunning": true,
              "RememberLastSignIn": true, "LockOnIdle": true, "SendTypingIndicator": false, "AutoPreloadMediaOnSync": false,
              "Theme": 2, "IsThemeChosen": true, "UseConversationTintBackground": true, "EnableNotifications": false,
              "HideMessageInNotification": true, "EnableNotificationSound": false, "SendOnEnter": false,
              "AutoRestoreDrafts": false, "QuickSearchCtrl": false, "QuickSearchAlt": true, "QuickSearchShift": true,
              "QuickSearchKey": "J", "CaptureWindowCtrl": false, "CaptureWindowAlt": false, "CaptureWindowShift": true,
              "CaptureWindowKey": "Q", "CaptureCleanCtrl": false, "CaptureCleanAlt": false, "CaptureCleanShift": true,
              "CaptureCleanKey": "W", "SuggestClipboardLinks": true, "EnableMentionSuggestions": false,
              "EnableQuickReplySuggestions": false, "EnableEmojiShortcuts": false, "LastServerHost": "chat.example.com",
              "LastOrganizationSlug": "vi-du", "LastEmail": "an@example.com", "LastShownScopeKey": "0123456789abcdef",
              "CustomerBoardChoices": { "0123456789abcdef": true }, "CustomerBookChoices": { "fedcba9876543210": true },
              "CustomerPipelineChoices": { "0123456789abcdef": "01930000-0000-7000-8000-00000000d101" },
              "CustomerListOnePipelineChoices": { "0123456789abcdef": true }
            }
            """).ConfigureAwait(true);
        JsonFileUserPreferencesStore store = new(_path);
        PreferencesKeeper keeper = new(store, startsWithSystemByDefault: true);
        SettingsViewModel settings = Settings(keeper, new LocalizationService());

        await settings.LoadAsync().ConfigureAwait(true);
        keeper.RememberCustomerView(Scope, board: true);

        UserPreferences after = await store.LoadAsync().ConfigureAwait(true);
        Assert.Equal(AppLocale.English, after.Locale);
        Assert.Equal((ThemePreference)2, after.Theme);
        Assert.False(after.StartsWithSystem);
        Assert.True(after.LockOnIdle);
        Assert.False(after.EnableNotifications);
        Assert.True(after.HideMessageInNotification);
        Assert.False(after.EnableNotificationSound);
        Assert.Equal((false, true, true, "J"), (after.QuickSearchCtrl, after.QuickSearchAlt, after.QuickSearchShift, after.QuickSearchKey));
        Assert.Equal((false, false, true, "Q"), (after.CaptureWindowCtrl, after.CaptureWindowAlt, after.CaptureWindowShift, after.CaptureWindowKey));
        Assert.Equal((false, false, true, "W"), (after.CaptureCleanCtrl, after.CaptureCleanAlt, after.CaptureCleanShift, after.CaptureCleanKey));
        Assert.Equal(("chat.example.com", "vi-du", "an@example.com"), (after.LastServerHost, after.LastOrganizationSlug, after.LastEmail));
        Assert.Equal(Scope, after.LastShownScopeKey);
        Assert.Equal([Scope], after.CustomerViewChoices.Keys);
        Assert.Equal(new CustomerViewChoice { Board = true }, after.CustomerViewChoices[Scope]);
    }

    [Fact]
    public async Task AFileThatSaysNotToRemember_GivesNoLastSignIn_AndASignInRecordsNone()
    {
        JsonFileUserPreferencesStore store = new(_path);
        await store.SaveAsync(new UserPreferences { RememberLastSignIn = false, LastEmail = "an@example.com" }).ConfigureAwait(true);
        PreferencesKeeper keeper = new(store, startsWithSystemByDefault: false);
        await keeper.LoadAsync().ConfigureAwait(true);
        Assert.Empty(keeper.Current.LastEmail);

        keeper.RecordLastSignIn("chat.example.com", "vi-du", "an@example.com");

        UserPreferences after = await store.LoadAsync().ConfigureAwait(true);
        Assert.Equal((string.Empty, string.Empty, string.Empty), (after.LastServerHost, after.LastOrganizationSlug, after.LastEmail));
    }

    // What a restored session does as the app starts, before the file has answered or after.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhatTheFileHoldsAlready_IsNotWrittenAgain(bool beforeTheLoad)
    {
        JsonFileUserPreferencesStore store = new(_path);
        await store.SaveAsync(new UserPreferences
        {
            LastShownScopeKey = Scope,
            LastServerHost = "chat.example.com",
            LastOrganizationSlug = "vi-du",
            LastEmail = "an@example.com",
            CustomerViewChoices = new Dictionary<string, CustomerViewChoice> { [Scope] = new() { Board = true } },
        }).ConfigureAwait(true);
        CountingStore counting = new(store);
        PreferencesKeeper keeper = new(counting, startsWithSystemByDefault: false);
        if (!beforeTheLoad)
        {
            await keeper.LoadAsync().ConfigureAwait(true);
        }

        keeper.RememberShownAccount(Scope);
        keeper.RecordLastSignIn("chat.example.com", "vi-du", "an@example.com");
        keeper.RememberCustomerView(Scope, board: true);
        keeper.ForgetShownAccount(OtherScope);
        keeper.ForgetCustomerView(OtherScope);
        if (beforeTheLoad)
        {
            await keeper.LoadAsync().ConfigureAwait(true);
        }

        Assert.Equal(0, counting.Saves);

        keeper.RememberCustomerView(Scope, board: false);
        Assert.Equal(1, counting.Saves);
    }

    [Fact]
    public async Task BeforeTheLoad_NobodyIsToldTheDefaults()
    {
        PreferencesKeeper keeper = new(new FakeUserPreferencesStore(), startsWithSystemByDefault: false);
        int told = 0;
        keeper.Changed += _ => told++;

        keeper.RecordLastSignIn("chat.example.com", "vi-du", "an@example.com");
        keeper.RememberCustomerView(Scope, board: true);
        keeper.ForgetCustomerView(Scope);
        Assert.Equal(0, told);

        await keeper.LoadAsync().ConfigureAwait(true);
        keeper.RememberCustomerView(Scope, board: true);
        Assert.Equal(1, told);
    }

    [Fact]
    public async Task ALanguageChosenOutsideSettings_IsWrittenWithTheNextChange()
    {
        FakeUserPreferencesStore store = new();
        LocalizationService localization = new();
        PreferencesKeeper keeper = new(store, startsWithSystemByDefault: false);
        SettingsViewModel settings = Settings(keeper, localization);
        await settings.LoadAsync().ConfigureAwait(true);

        localization.Locale = AppLocale.English;
        Assert.Equal(AppLocale.Vietnamese, (await store.LoadAsync().ConfigureAwait(true)).Locale);

        // A sign-in that changes nothing of its own takes the language along.
        keeper.RecordLastSignIn(string.Empty, string.Empty, string.Empty);
        Assert.Equal(AppLocale.English, (await store.LoadAsync().ConfigureAwait(true)).Locale);
    }

    [Theory]
    [InlineData("{ \"LockOnIdle\": true, ")]
    [InlineData("{ \"LockOnIdle\": \"yes\" }")]
    [InlineData("null")]
    [InlineData("")]
    public async Task AFileThatCannotBeParsed_LocksWhenIdle_AndKeepsMessageTextOutOfNotifications(string content)
    {
        await File.WriteAllTextAsync(_path, content).ConfigureAwait(true);

        UserPreferences loaded = await new JsonFileUserPreferencesStore(_path).LoadAsync().ConfigureAwait(true);

        AssertClosed(loaded);
    }

    [Fact]
    public async Task AFileThatCannotBeRead_LocksWhenIdle_AndKeepsMessageTextOutOfNotifications()
    {
        await new JsonFileUserPreferencesStore(_path).SaveAsync(new UserPreferences()).ConfigureAwait(true);
        FileStream held = new(_path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        await using (held.ConfigureAwait(true))
        {
            AssertClosed(await new JsonFileUserPreferencesStore(_path).LoadAsync().ConfigureAwait(true));
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("{}")]
    public async Task AMissingFile_OrAnAbsentField_LocksNothing_AndShowsTheText(string? content)
    {
        if (content is not null)
        {
            await File.WriteAllTextAsync(_path, content).ConfigureAwait(true);
        }

        UserPreferences loaded = await new JsonFileUserPreferencesStore(_path).LoadAsync().ConfigureAwait(true);

        Assert.False(loaded.LockOnIdle);
        Assert.False(loaded.HideMessageInNotification);
    }

    // The rest is as on a first start.
    private static void AssertClosed(UserPreferences loaded)
    {
        Assert.True(loaded.LockOnIdle);
        Assert.True(loaded.HideMessageInNotification);
        Assert.True(loaded.EnableNotifications);
        Assert.True(loaded.SendOnEnter);
        Assert.Equal("K", loaded.QuickSearchKey);
    }

    private sealed class CountingStore(IUserPreferencesStore inner) : IUserPreferencesStore
    {
        public int Saves { get; private set; }

        public Task<UserPreferences> LoadAsync(CancellationToken ct = default) => inner.LoadAsync(ct);

        public Task SaveAsync(UserPreferences preferences, CancellationToken ct = default)
        {
            this.Saves++;
            return inner.SaveAsync(preferences, ct);
        }
    }

    private static SettingsViewModel Settings(PreferencesKeeper keeper, LocalizationService localization)
    {
        FakeTimeProvider time = new();
        return new SettingsViewModel(
            localization,
            keeper,
            new FakeStorageUsageService(time),
            time,
            static () => Task.CompletedTask,
            new FakeStartupRegistrationService());
    }
}

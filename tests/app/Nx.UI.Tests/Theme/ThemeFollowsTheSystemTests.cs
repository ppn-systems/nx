// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Platform;
using Avalonia.Styling;
using NSubstitute;
using Nx.Shell;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Storage.Preferences;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Xunit;

namespace Nx.UI.Tests.Theme;

/// <summary>The app follows the system's light or dark setting unless the member chose one.</summary>
[Collection("Headless")]
public sealed class ThemeFollowsTheSystemTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), "nx-theme-" + Guid.NewGuid().ToString("N") + ".json");

    public void Dispose() => File.Delete(_path);

    [Fact]
    public async Task WithNoFile_TheThemeIsTheSystems()
    {
        JsonFileUserPreferencesStore store = new(_path);

        Assert.Equal(ThemePreference.System, store.ReadTheme());
        Assert.Equal(ThemePreference.System, (await store.LoadAsync().ConfigureAwait(true)).Theme);
    }

    [Fact]
    public Task BeforeAnythingIsLoaded_TheShellAndSettingsSayTheSystem()
        => RunAsync(async () =>
        {
            AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), startInWorkspace: false);
            await using (shell.ConfigureAwait(true))
            {
                Assert.Equal(ThemePreference.System, shell.ThemePreference);
                Assert.Equal(ThemePreference.System, shell.Settings.Theme);
            }
        });

    [Fact]
    public async Task AnOldFileWithDark_GivesTheSystem_AndKeepsEveryOtherSetting()
    {
        await this.WriteOldFileAsync(ThemePreference.Dark).ConfigureAwait(true);
        JsonFileUserPreferencesStore store = new(_path);

        UserPreferences loaded = await store.LoadAsync().ConfigureAwait(true);

        Assert.Equal(ThemePreference.System, store.ReadTheme());
        Assert.Equal(ThemePreference.System, loaded.Theme);
        Assert.True(loaded.LockOnIdle);
        Assert.False(loaded.SendOnEnter);
        Assert.Equal("chat.example.com", loaded.LastServerHost);
        Assert.Equal("an@example.com", loaded.LastEmail);
    }

    [Theory]
    [InlineData(ThemePreference.Light)]
    [InlineData(ThemePreference.System)]
    public async Task AnOldFileWithAnotherTheme_KeepsIt(ThemePreference theme)
    {
        await this.WriteOldFileAsync(theme).ConfigureAwait(true);
        JsonFileUserPreferencesStore store = new(_path);

        Assert.Equal(theme, store.ReadTheme());
        Assert.Equal(theme, (await store.LoadAsync().ConfigureAwait(true)).Theme);
    }

    [Fact]
    public Task DarkChosenNow_SurvivesARestart_AnotherSetting_AndASignIn()
        => RunAsync(async () =>
        {
            await this.WriteOldFileAsync(ThemePreference.Dark).ConfigureAwait(true);

            await this.WithLoadedShellAsync(shell =>
            {
                Assert.Equal(ThemePreference.System, shell.Settings.Theme);
                shell.Settings.SelectDarkThemeCommand.Execute(null);
            }).ConfigureAwait(true);
            await this.WithLoadedShellAsync(shell =>
            {
                Assert.Equal(ThemePreference.Dark, shell.ThemePreference);
                shell.Settings.LockOnIdle = false;
            }).ConfigureAwait(true);
            await this.WithLoadedShellAsync(shell =>
            {
                Assert.Equal(ThemePreference.Dark, shell.ThemePreference);
                shell.Keeper.RecordLastSignIn("chat.example.com", "vi-du", "binh@example.com");
            }).ConfigureAwait(true);

            await this.WithLoadedShellAsync(shell => Assert.Equal(ThemePreference.Dark, shell.ThemePreference)).ConfigureAwait(true);
            Assert.Equal(ThemePreference.Dark, new JsonFileUserPreferencesStore(_path).ReadTheme());
        });

    [Theory]
    [InlineData("{ \"Theme\": 1, ")]
    [InlineData("{ \"Theme\": \"dark\" }")]
    [InlineData("null")]
    public async Task ADamagedFile_GivesTheSystem(string content)
    {
        await File.WriteAllTextAsync(_path, content).ConfigureAwait(true);
        JsonFileUserPreferencesStore store = new(_path);

        Assert.Equal(ThemePreference.System, store.ReadTheme());
        Assert.Equal(ThemePreference.System, (await store.LoadAsync().ConfigureAwait(true)).Theme);
    }

    [Fact]
    public async Task ALockedFile_GivesTheSystem()
    {
        await new JsonFileUserPreferencesStore(_path).SaveAsync(new UserPreferences { Theme = ThemePreference.Light }).ConfigureAwait(true);
        FileStream held = new(_path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        await using (held.ConfigureAwait(true))
        {
            Assert.Equal(ThemePreference.System, new JsonFileUserPreferencesStore(_path).ReadTheme());
        }
    }

    [Theory]
    [InlineData(ThemePreference.Light)]
    [InlineData(ThemePreference.Dark)]
    public Task TheChosenTheme_IsThereBeforeTheFirstFrame_AndStaysWhileThePreferencesLoad(ThemePreference chosen)
        => RunAsync(async () =>
        {
            await new JsonFileUserPreferencesStore(_path).SaveAsync(new UserPreferences { Theme = chosen }).ConfigureAwait(true);
            ShellApplication application = new() { PreferencesFilePath = _path };

            application.Initialize();
            using IDisposable? boundary = application.FaultBoundary;
            ThemeVariant expected = chosen == ThemePreference.Dark ? ThemeVariant.Dark : ThemeVariant.Light;
            Assert.Equal(expected, application.RequestedThemeVariant);

            // A load that has not answered yet: the shell still holds its default, which must not reach the screen.
            HeldPreferencesStore held = new();
            AppShellViewModel shell = FakeWorkspaceShell.Create(
                new FakeSynchronousUIDispatcher(), startInWorkspace: false, preferencesStore: held);
            await using (shell.ConfigureAwait(true))
            {
                application.FollowShell(shell);
                Assert.Equal(expected, application.RequestedThemeVariant);

                held.Answer(new UserPreferences { Theme = chosen });
                Assert.Equal(expected, application.RequestedThemeVariant);
            }
        });

    [Fact]
    public Task AChangeOfTheSystem_IsFollowedWithSystem_AndIgnoredWithAChoice()
        => RunAsync(async () =>
        {
            ShellApplication application = new() { PreferencesFilePath = _path };
            application.Initialize();
            using IDisposable? boundary = application.FaultBoundary;
            AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), startInWorkspace: false);
            await using (shell.ConfigureAwait(true))
            {
                application.FollowShell(shell);

                SystemBecomes(application, PlatformThemeVariant.Dark);
                Assert.Equal(ThemeVariant.Dark, application.ActualThemeVariant);
                SystemBecomes(application, PlatformThemeVariant.Light);
                Assert.Equal(ThemeVariant.Light, application.ActualThemeVariant);

                shell.ThemePreference = ThemePreference.Light;
                SystemBecomes(application, PlatformThemeVariant.Dark);
                Assert.Equal(ThemeVariant.Light, application.ActualThemeVariant);

                shell.ThemePreference = ThemePreference.Dark;
                SystemBecomes(application, PlatformThemeVariant.Light);
                Assert.Equal(ThemeVariant.Dark, application.ActualThemeVariant);
            }
        });

    // What a platform does: it answers the new colours from then on and reports them. Avalonia reads the answer of the
    // registered settings, and only a started application hears the report, so the handler is called for this one.
    private static void SystemBecomes(Application application, PlatformThemeVariant theme)
    {
        PlatformColorValues values = new() { ThemeVariant = theme };
        IPlatformSettings settings = Substitute.For<IPlatformSettings>();
        _ = settings.GetColorValues().Returns(values);

        // Avalonia has no public way to stand in for the platform's colours: the registry and the handler are reached by
        // name, and an upgrade that renames either fails here. The headless session drops the registration with the dispatch.
        Type registry = typeof(AvaloniaObject).Assembly.GetType("Avalonia.AvaloniaLocator", throwOnError: true)!;
        object current = registry.GetProperty("CurrentMutable")!.GetValue(null)!;
        object registration = registry.GetMethod("Bind")!.MakeGenericMethod(typeof(IPlatformSettings)).Invoke(current, null)!;
        MethodInfo toConstant = registration.GetType().GetMethod("ToConstant")!.MakeGenericMethod(typeof(IPlatformSettings));
        _ = toConstant.Invoke(registration, [settings]);

        MethodInfo changed = typeof(Application).GetMethod("OnColorValuesChanged", BindingFlags.Instance | BindingFlags.NonPublic)!;
        _ = changed.Invoke(application, [settings, values]);
    }

    private static Task RunAsync(Func<Task> test)
        => SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                await test().ConfigureAwait(true);
                return true;
            },
            CancellationToken.None);

    // A file as an app from before this change wrote it: every value, and nothing that says the theme was chosen.
    private Task WriteOldFileAsync(ThemePreference theme)
        => File.WriteAllTextAsync(
            _path,
            $$"""
            { "Theme": {{(int)theme}}, "LockOnIdle": true, "SendOnEnter": false, "LastServerHost": "chat.example.com", "LastEmail": "an@example.com" }
            """);

    // One run of the app over the same file.
    private async Task WithLoadedShellAsync(Action<AppShellViewModel> act)
    {
        JsonFileUserPreferencesStore store = new(_path);
        AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), startInWorkspace: false, preferencesStore: store);
        await using (shell.ConfigureAwait(true))
        {
            await shell.Settings.LoadAsync().ConfigureAwait(true);
            act(shell);

            // Waits for the saves queued before it: the store does one thing at a time.
            _ = await store.LoadAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public Task AnAccountRememberedBeforeTheLoad_IsKept_AndReplacesNothingElse()
        => RunAsync(async () =>
        {
            await this.SaveStoredAsync().ConfigureAwait(true);
            JsonFileUserPreferencesStore store = new(_path);
            AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), startInWorkspace: false, preferencesStore: store);
            await using (shell.ConfigureAwait(true))
            {
                // What a restored session does when it signs in before the file has answered.
                shell.Keeper.RememberShownAccount("0123456789abcdef");
                Assert.Equal("fedcba9876543210", (await store.LoadAsync().ConfigureAwait(true)).LastShownScopeKey);

                await shell.Settings.LoadAsync().ConfigureAwait(true);

                UserPreferences after = await store.LoadAsync().ConfigureAwait(true);
                Assert.Equal("0123456789abcdef", after.LastShownScopeKey);
                AssertStoredSurvived(after);
                Assert.Equal(ThemePreference.Dark, shell.ThemePreference);
            }
        });

    [Fact]
    public Task WhatIsChangedBeforeTheLoad_WinsOverTheFile_AndTheRestSurvives()
        => RunAsync(async () =>
        {
            await this.SaveStoredAsync().ConfigureAwait(true);
            JsonFileUserPreferencesStore store = new(_path);
            AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), startInWorkspace: false, preferencesStore: store);
            await using (shell.ConfigureAwait(true))
            {
                shell.Settings.SelectLightThemeCommand.Execute(null);
                shell.Settings.SendTypingIndicator = false;
                // Twice, to end on a language the file does not hold.
                shell.L.ToggleLocale();
                shell.L.ToggleLocale();
                shell.Keeper.RecordLastSignIn("moi.example.com", "vi-du", "binh@example.com");
                shell.Keeper.ForgetShownAccount("fedcba9876543210");

                await shell.Settings.LoadAsync().ConfigureAwait(true);

                UserPreferences after = await store.LoadAsync().ConfigureAwait(true);
                Assert.Equal(ThemePreference.Light, after.Theme);
                Assert.False(after.SendTypingIndicator);
                Assert.Equal(AppLocale.Vietnamese, after.Locale);
                Assert.Equal("moi.example.com", after.LastServerHost);
                Assert.Equal("binh@example.com", after.LastEmail);
                Assert.Equal(string.Empty, after.LastShownScopeKey);
                Assert.Equal(2, after.CustomerViewChoices.Count);
                Assert.True(after.LockOnIdle);
                Assert.False(after.SendOnEnter);
            }
        });

    [Theory]
    [InlineData(null)]
    [InlineData("{ damaged")]
    public Task AMissingOrDamagedFile_IsAnAnswer_AfterWhichChangesAreSaved(string? content)
        => RunAsync(async () =>
        {
            if (content is not null)
            {
                await File.WriteAllTextAsync(_path, content).ConfigureAwait(true);
            }

            await this.WithLoadedShellAsync(shell => shell.Settings.LockOnIdle = true).ConfigureAwait(true);

            Assert.True((await new JsonFileUserPreferencesStore(_path).LoadAsync().ConfigureAwait(true)).LockOnIdle);
        });

    [Fact]
    public Task ALoadThatChangesTheLanguage_SavesNothing()
        => RunAsync(async () =>
        {
            CountingPreferencesStore store = new(new UserPreferences { Locale = AppLocale.English, LockOnIdle = true });
            AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), startInWorkspace: false, preferencesStore: store);
            await using (shell.ConfigureAwait(true))
            {
                await shell.Settings.LoadAsync().ConfigureAwait(true);

                Assert.Equal(0, store.Saves);
            }
        });

    private Task SaveStoredAsync()
        => new JsonFileUserPreferencesStore(_path).SaveAsync(new UserPreferences
        {
            Theme = ThemePreference.Dark,
            Locale = AppLocale.English,
            LockOnIdle = true,
            SendOnEnter = false,
            LastServerHost = "chat.example.com",
            LastEmail = "an@example.com",
            LastShownScopeKey = "fedcba9876543210",
            CustomerViewChoices = new Dictionary<string, CustomerViewChoice>
            {
                ["0000000000000001"] = new() { Board = true },
                ["0000000000000002"] = new() { Board = true },
            },
        });

    private static void AssertStoredSurvived(UserPreferences after)
    {
        Assert.Equal(ThemePreference.Dark, after.Theme);
        Assert.Equal(AppLocale.English, after.Locale);
        Assert.True(after.LockOnIdle);
        Assert.False(after.SendOnEnter);
        Assert.Equal("chat.example.com", after.LastServerHost);
        Assert.Equal("an@example.com", after.LastEmail);
        Assert.Equal(2, after.CustomerViewChoices.Count);
    }

    private sealed class CountingPreferencesStore(UserPreferences stored) : IUserPreferencesStore
    {
        public int Saves { get; private set; }

        public Task<UserPreferences> LoadAsync(CancellationToken ct = default) => Task.FromResult(stored);

        public Task SaveAsync(UserPreferences preferences, CancellationToken ct = default)
        {
            this.Saves++;
            return Task.CompletedTask;
        }
    }

    private sealed class HeldPreferencesStore : IUserPreferencesStore
    {
        private readonly TaskCompletionSource<UserPreferences> _load = new();

        public Task<UserPreferences> LoadAsync(CancellationToken ct = default) => _load.Task;

        public Task SaveAsync(UserPreferences preferences, CancellationToken ct = default) => Task.CompletedTask;

        public void Answer(UserPreferences preferences) => _load.SetResult(preferences);
    }
}

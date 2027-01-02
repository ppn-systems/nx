// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NSubstitute;
using Nx.UI.Components.Views.Settings;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Storage;
using Nx.UI.Core.Storage.Abstractions;
using Nx.UI.Core.Text;
using Nx.UI.Storage;
using Nx.UI.Storage.LocalStore.ScopeKeys;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.ViewModels.Settings;
using Xunit;

namespace Nx.UI.Tests.Storage;

/// <summary>The storage screen shows what is on the disk, and clearing removes only what can be downloaded again.</summary>
[Collection("Headless")]
public sealed class StorageUsageTests : IDisposable
{
    private const string First = "0123456789abcdef";
    private const string Second = "fedcba9876543210";

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("nx-usage-");

    public void Dispose() => _root.Delete(true);

    [Fact]
    public async Task AnEmptyInstallation_MeasuresNothing()
    {
        LocalStorageUsageSnapshot measured = await new LocalStorageUsageService(rootDirectory: _root.FullName).MeasureAsync().ConfigureAwait(true);

        Assert.Equal((0L, 0L, 0L), (measured.AppTotalBytes, measured.MediaBytes, measured.SystemDataBytes));
    }

    [Fact]
    public async Task TheFigures_AreTheFiles_AndClearingKeepsEverythingThatCannotBeDownloadedAgain()
    {
        MediaDiskCache first = new(First, this.Under("media"), new EphemeralScopeKeyStore());
        MediaDiskCache second = new(Second, this.Under("media"), new EphemeralScopeKeyStore());
        Guid object1 = Guid.CreateVersion7();
        await first.WriteAsync(object1, RandomNumberGenerator.GetBytes(10_000)).ConfigureAwait(true);
        await second.WriteAsync(Guid.CreateVersion7(), RandomNumberGenerator.GetBytes(20_000)).ConfigureAwait(true);
        await first.WhenStartupSweepCompletedAsync().ConfigureAwait(true);
        await second.WhenStartupSweepCompletedAsync().ConfigureAwait(true);
        string running = this.Write(Path.Combine("media", First, "a.tmp"), 100);
        string stale = this.Write(Path.Combine("media", First, "b.tmp"), 200);
        File.SetLastWriteTimeUtc(stale, DateTime.UtcNow.AddHours(-1));
        string database = this.Write(Path.Combine("scopes", First, "store-1"), 3_000);
        string capture = this.Write(Path.Combine("captures", "shot.png"), 4_000);
        Assert.True(first.Contains(object1));
        long media = Bytes(this.Under("media"));
        LocalStorageUsageService usage = new(rootDirectory: _root.FullName);

        LocalStorageUsageSnapshot before = await usage.MeasureAsync().ConfigureAwait(true);
        LocalStorageUsageSnapshot after = await usage.ClearCacheAsync().ConfigureAwait(true);

        Assert.Equal((media, media + 7_000, 7_000L), (before.MediaBytes, before.AppTotalBytes, before.SystemDataBytes));
        Assert.Equal((100L, 7_100L, 7_000L), (after.MediaBytes, after.AppTotalBytes, after.SystemDataBytes));
        Assert.True(File.Exists(running) && File.Exists(database) && File.Exists(capture));
        Assert.False(File.Exists(stale));
        Assert.False(first.Contains(object1));
        await first.WriteAsync(object1, [1, 2, 3]).ConfigureAwait(true);
        Assert.Equal([1, 2, 3], await first.TryReadAsync(object1).ConfigureAwait(true));
    }

    [Theory]
    [InlineData(AppLocale.Vietnamese, "mọi tài khoản")]
    [InlineData(AppLocale.English, "every account")]
    public void TheMediaRow_SaysItCoversEveryAccount(AppLocale locale, string words)
    {
        LocalizationService localization = new() { Locale = locale };

        Assert.Contains(words, localization.SettingsStorageMediaDesc, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheClearButton_OfTheView_EmptiesTheMediaCache()
    {
        string file = this.Write(Path.Combine("media", First, "0123456789abcdef0123456789abcdef"), 5_000);
        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                SettingsViewModel settings = Settings(new LocalStorageUsageService(rootDirectory: _root.FullName));
                await settings.Storage.RefreshAsync().ConfigureAwait(true);
                (Window window, StorageSettingsView view) = Show(settings);
                try
                {
                    Button clear = view.FindControl<Button>("ClearMediaButton")!;
                    Assert.True(clear.IsEffectivelyEnabled);
                    Assert.Contains(StorageSizeFormatter.FormatBytes(5_000), Texts(view));

                    _ = clear.Focus();
                    window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
                    window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
                    await (settings.Storage.ClearCacheCommand.ExecutionTask ?? Task.CompletedTask).ConfigureAwait(true);
                    Dispatcher.UIThread.RunJobs();

                    Assert.False(File.Exists(file));
                    Assert.False(clear.IsEffectivelyEnabled);
                    Assert.Equal("0 B", settings.Storage.MediaSizeFormatted);
                }
                finally
                {
                    window.Close();
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(0L, false)]
    [InlineData(1_000_000L, true)]
    public async Task TheDriveFigures_AreShownOnlyWhenTheyCouldBeRead(long capacity, bool shown)
    {
        IStorageUsageService service = Substitute.For<IStorageUsageService>();
        _ = service.MeasureAsync(Arg.Any<CancellationToken>()).Returns(new LocalStorageUsageSnapshot
        {
            DriveLabel = capacity == 0 ? string.Empty : "O dia",
            AppTotalBytes = 10,
            MediaBytes = 0,
            SystemDataBytes = 10,
            DriveCapacityBytes = capacity,
            DriveFreeBytes = capacity / 2,
            MeasuredAtUtc = DateTimeOffset.UnixEpoch,
        });
        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                SettingsViewModel settings = Settings(service);
                await settings.Storage.RefreshAsync().ConfigureAwait(true);
                (Window window, StorageSettingsView view) = Show(settings);
                try
                {
                    Assert.Equal(shown, view.GetVisualDescendants().OfType<TextBlock>()
                        .Any(t => t.IsEffectivelyVisible && t.Text == settings.L.SettingsStorageLocationLabel));
                    Assert.Equal(shown, view.GetVisualDescendants().OfType<TextBlock>()
                        .Any(t => t.IsEffectivelyVisible && t.Text == settings.Storage.DriveFreeFormatted));
                }
                finally
                {
                    window.Close();
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    private static SettingsViewModel Settings(IStorageUsageService storage)
        => new(
            new LocalizationService(),
            new PreferencesKeeper(new FakeUserPreferencesStore(), startsWithSystemByDefault: false),
            storage,
            TimeProvider.System,
            static () => Task.CompletedTask,
            new FakeStartupRegistrationService());

    private static (Window Window, StorageSettingsView View) Show(SettingsViewModel settings)
    {
        StorageSettingsView view = new() { DataContext = settings };
        Window window = HeadlessWindows.Track(new Window { Width = 600, Height = 800, Content = view });
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, view);
    }

    private static string?[] Texts(StorageSettingsView view)
        => [.. view.GetVisualDescendants().OfType<TextBlock>().Where(static t => t.IsEffectivelyVisible).Select(static t => t.Text)];

    private static long Bytes(string directory) => new DirectoryInfo(directory).GetFiles("*", SearchOption.AllDirectories).Sum(static f => f.Length);

    private string Under(string name) => Path.Combine(_root.FullName, name);

    private string Write(string relative, int bytes)
    {
        string path = this.Under(relative);
        _ = Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[bytes]);
        return path;
    }
}

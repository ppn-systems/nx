// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nx.Releases;
using Nx.Releases.Branding;
using Nx.UI.Components.Views.Shell;
using Nx.UI.Components.Views.Timeline;
using Nx.UI.Components.Views.Workspace;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Updates;
using Nx.UI.Core.Updates.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.ViewModels.Settings;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Updates;

[Collection("Headless")]
public sealed class PhoneAppUpdateTests : IDisposable
{
    private const string Newer = "99.0.0";

    private readonly Channel _channel = new();
    private readonly HttpClient _client;
    private readonly PhoneAppUpdateService _service;

    public PhoneAppUpdateTests()
    {
        _client = new HttpClient(_channel);
        _service = new PhoneAppUpdateService(_client);
    }

    public void Dispose()
    {
        _client.Dispose();
        _channel.Dispose();
    }

    // The manifest names Windows files alone unless a test adds one: a phone needs none.
    [Theory]
    [InlineData(Newer, false, AppUpdateStatus.Available)]
    [InlineData(Newer, true, AppUpdateStatus.Available)]
    [InlineData(null, false, AppUpdateStatus.UpToDate)]
    [InlineData("0.0.1", false, AppUpdateStatus.UpToDate)]
    public async Task OnlyAHigherVersion_IsAnnounced_WithOrWithoutAFileForThePhone(string? published, bool hasApk, AppUpdateStatus expected)
    {
        _channel.Publish(published ?? ClientBrand.BuildVersion, hasApk: hasApk);

        await this.CheckAsync().ConfigureAwait(true);

        Assert.Equal(expected, _service.Current.Status);
        Assert.Equal(expected == AppUpdateStatus.Available ? published : null, _service.Current.AvailableVersion);
        Assert.False(_service.Current.CanAutoInstall);
    }

    [Fact]
    public async Task PhoneHasNothingToDownloadAndNothingToApply()
    {
        _channel.Publish(Newer, hasApk: true);
        await this.CheckAsync().ConfigureAwait(true);
        AppUpdateSnapshot offered = _service.Current;

        await _service.DownloadUpdateAsync(CancellationToken.None).ConfigureAwait(true);

        Assert.False(await _service.ApplyUpdateAndRestartAsync(CancellationToken.None).ConfigureAwait(true));
        Assert.Same(offered, _service.Current);
        Assert.Equal(1, _channel.Requests);
    }

    [Fact]
    public async Task CheckAgainWithoutAnAnswer_KeepsTheMandatoryNotice()
    {
        _channel.Publish(Newer);
        await this.CheckAsync().ConfigureAwait(true);
        _service.NotifyProtocolVersionMismatch();
        List<AppUpdateStatus> seen = [];
        _service.SnapshotChanged += snapshot => seen.Add(snapshot.Status);
        _channel.ManifestJson = null;

        await this.CheckAsync().ConfigureAwait(true);

        Assert.Equal(2, _channel.Requests);
        Assert.Empty(seen);
        Assert.Equal(AppUpdateStatus.Available, _service.Current.Status);
        Assert.True(_service.Current.IsMandatory);
    }

    [Fact]
    public async Task FailedCheck_NamesNoAddress()
    {
        await this.CheckAsync().ConfigureAwait(true);
        LocalizationService loc = new();
        using AppUpdateViewModel vm = new(loc, _service);

        Assert.Equal(AppUpdateStatus.Failed, _service.Current.Status);
        Assert.Null(_service.Current.ErrorMessage);
        Assert.Equal("Không kiểm tra được cập nhật", vm.StatusMessage);
        loc.Locale = AppLocale.English;
        Assert.Equal("Could not check for updates", vm.StatusMessage);
    }

    [Fact]
    public async Task DismissedVersion_StaysDismissed_AndANewerOneComesBack()
    {
        _channel.Publish(Newer);
        await this.CheckAsync().ConfigureAwait(true);
        using AppUpdateViewModel vm = new(new LocalizationService(), _service);
        Assert.True(vm.IsBannerVisible);

        vm.DismissBannerCommand.Execute(null);
        await _service.CheckForUpdatesAsync(userInitiated: false, CancellationToken.None).ConfigureAwait(true);
        await this.CheckAsync().ConfigureAwait(true);
        Assert.False(vm.IsBannerVisible);

        _channel.Publish("99.0.1");
        await this.CheckAsync().ConfigureAwait(true);
        Assert.True(vm.IsBannerVisible);
        Assert.Equal("Đã có phiên bản 99.0.1", vm.BannerMessage);
    }

    [Theory]
    [InlineData("never checked", null, null)]
    [InlineData("up to date", null, null)]
    [InlineData("no answer", null, null)]
    [InlineData("newer", "Đã có phiên bản 99.0.0", "Version 99.0.0 is available")]
    [InlineData("below the minimum", "Đã có phiên bản 99.0.0. Cần cập nhật ứng dụng để tiếp tục kết nối máy chủ", "Version 99.0.0 is available. Update the app to stay compatible with the server")]
    [InlineData("refused by the server", "Đã có phiên bản 99.0.0. Cần cập nhật ứng dụng để tiếp tục kết nối máy chủ", "Version 99.0.0 is available. Update the app to stay compatible with the server")]
    public async Task OnAPhone_InEveryState_OnlyCheckAndCloseAreButtons(string state, string? vietnamese, string? english)
    {
        if (state != "no answer")
        {
            _channel.Publish(
                state == "up to date" ? ClientBrand.BuildVersion : Newer,
                minimum: state == "below the minimum" ? Newer : null);
        }

        if (state != "never checked")
        {
            await this.CheckAsync().ConfigureAwait(true);
        }

        if (state == "refused by the server")
        {
            _service.NotifyProtocolVersionMismatch();
        }

        bool mandatory = state is "below the minimum" or "refused by the server";
        await this.ShowAsync(_service, (shell, window, view) =>
        {
            foreach ((AppLocale locale, string? message) in ((AppLocale, string?)[])[(AppLocale.Vietnamese, vietnamese), (AppLocale.English, english)])
            {
                shell.L.Locale = locale;
                shell.Settings.IsOpen = false;
                Pump();
                Border banner = Named<Border>(view, "UpdateBanner");
                Assert.Equal(message is not null, banner.IsVisible);
                if (message is not null)
                {
                    Assert.Equal([message], Texts(banner));
                    Assert.Equal(mandatory ? [] : [shell.L.CloseButton], Buttons(banner));
                    ViewPictures.Save(window, $"phone-banner-{(mandatory ? "mandatory" : "newer")}-{locale}");
                }

                shell.Settings.OpenAt(SettingsSection.General);
                Pump();
                Border card = Named<Border>(view, "UpdateCard");
                Assert.Equal([shell.L.SettingsUpdateCheckButton], Buttons(card));
                Assert.Contains(shell.Settings.Updates.CurrentVersionLabel, Texts(card));
                Assert.DoesNotContain(Texts(card), static text => text.Contains("://", StringComparison.Ordinal));
                if (message is not null)
                {
                    Assert.Contains(shell.Settings.Updates.StatusMessage, Texts(card));
                    Assert.Contains(Newer, shell.Settings.Updates.StatusMessage, StringComparison.Ordinal);
                    card.BringIntoView();
                    Pump();
                    ViewPictures.Save(window, $"phone-settings-{(mandatory ? "mandatory" : "newer")}-{locale}");
                }
            }
        }).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnAPhone_TheNoticeHasItsOwnRow_AndCoversNothingOfAnOpenChat(bool mandatory)
    {
        OfferedService phone = new(AppUpdateSnapshot.Initial("1.0.0"));

        await this.ShowAsync(phone, async (shell, window, view) =>
        {
            Border banner = Named<Border>(view, "UpdateBanner");
            Control page = Named<WorkspaceView>(view, "Workspace");
            await OpenChatAsync(shell).ConfigureAwait(true);
            TextBox composer = Named<TextBox>(view, "ComposerInput");
            _ = composer.Focus();
            composer.Text = "Chiều nay họp lúc 3 giờ";
            Pump();
            Button back = Back(view);
            ScrollViewer messages = Named<MessageListView>(view, "Messages").GetVisualDescendants().OfType<ScrollViewer>().First();
            messages.Offset = new Vector(0, 40);
            Pump();
            Assert.Equal(40, messages.Offset.Y);
            Rect without = InWindow(page, window);
            Assert.False(banner.IsVisible);
            Assert.Equal(0, without.Top);

            phone.Publish(Offer(mandatory, canAutoInstall: false));
            Pump();

            Rect notice = InWindow(banner, window);
            Assert.True(banner.IsVisible);
            Assert.Equal(new Rect(0, 0, window.Width, notice.Height), notice);
            Assert.Equal(new Rect(0, notice.Bottom, without.Width, without.Height - notice.Height), InWindow(page, window));
            AssertHit(window, back);
            AssertKept(view, composer, back);
            Assert.Equal(40, messages.Offset.Y);
            ViewPictures.Save(window, $"phone-chat-{(mandatory ? "mandatory" : "newer")}");

            phone.Publish(AppUpdateSnapshot.Initial("1.0.0"));
            Pump();

            Assert.Equal(without, InWindow(page, window));
            AssertKept(view, composer, back);
            Assert.Equal(40, messages.Offset.Y);
        }).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnAComputer_TheNoticeFloatsOverThePage(bool mandatory)
    {
        OfferedService windows = new(AppUpdateSnapshot.Initial("1.0.0"));

        await this.ShowAsync(
            windows,
            async (shell, window, view) =>
            {
                await OpenChatAsync(shell).ConfigureAwait(true);
                Control page = Named<WorkspaceView>(view, "Workspace");
                Rect without = InWindow(page, window);

                windows.Publish(Offer(mandatory, canAutoInstall: true));
                Pump();

                Border banner = Named<Border>(view, "UpdateBanner");
                Rect notice = InWindow(banner, window);
                Assert.Equal(without, InWindow(page, window));
                Assert.Equal(14, notice.Top);
                Assert.True(notice.Width <= 520);
                Assert.Equal(window.Width / 2, notice.Center.X, 1.0);
                ViewPictures.Save(window, $"desktop-chat-{(mandatory ? "mandatory" : "newer")}");
            },
            phone: false,
            width: 1100).ConfigureAwait(true);
    }

    private static AppUpdateSnapshot Offer(bool mandatory, bool canAutoInstall)
        => new(AppUpdateStatus.Available, "1.0.0", Newer, ReleaseNotesUrl: null, 0d, mandatory, canAutoInstall, ErrorMessage: null);

    private static async Task OpenChatAsync(AppShellViewModel shell)
    {
        Pump();
        WorkspaceViewModel workspace = shell.ActiveWorkspace!;
        await workspace.SelectRoomAsync(workspace.ConversationList.Conversations[0].RoomId).ConfigureAwait(true);
        Pump();
    }

    private static Button Back(AppShellView view)
        => view.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible
            && ReferenceEquals(b.Command, ((AppShellViewModel)view.DataContext!).ActiveWorkspace!.BackToConversationListCommand));

    private static Rect InWindow(Control control, Window window)
        => new(control.TranslatePoint(default, window)!.Value, control.Bounds.Size);

    // A finger in the middle of the button, where it is drawn, reaches that button.
    private static void AssertHit(Window window, Button button)
    {
        // The hit test reads the last drawn frame.
        for (int i = 0; i < 8; i++)
        {
            Pump();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        }

        Visual? hit = window.InputHitTest(InWindow(button, window).Center) as Visual;
        Assert.Same(button, hit?.FindAncestorOfType<Button>(includeSelf: true));
    }

    // The same controls with the same words and the same focus: the page was neither built again nor reset.
    private static void AssertKept(AppShellView view, TextBox composer, Button back)
    {
        Assert.Same(composer, Named<TextBox>(view, "ComposerInput"));
        Assert.Same(back, Back(view));
        Assert.Equal("Chiều nay họp lúc 3 giờ", composer.Text);
        Assert.True(composer.IsFocused);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnWindows_TheBannerAndSettingsKeepTheirButtons(bool mandatory)
    {
        OfferedService windows = new(new AppUpdateSnapshot(
            AppUpdateStatus.Available, "1.0.0", Newer, "https://example.test/notes", 0d, mandatory, CanAutoInstall: true, ErrorMessage: null));

        await this.ShowAsync(windows, (shell, _, view) =>
        {
            Border banner = Named<Border>(view, "UpdateBanner");
            Assert.Equal(
                mandatory ? [shell.L.SettingsUpdateDownloadButton] : [shell.L.SettingsUpdateDownloadButton, shell.L.CloseButton],
                Buttons(banner));
            Assert.Equal([mandatory ? shell.L.UpdateBannerMandatory : "Đã có phiên bản 99.0.0 mới"], Texts(banner).Take(1));

            shell.Settings.OpenAt(SettingsSection.General);
            Pump();
            Assert.Equal(
                [shell.L.SettingsUpdateDownloadButton, shell.L.SettingsUpdateReleaseNotes],
                Buttons(Named<Border>(view, "UpdateCard")));
        }).ConfigureAwait(true);
    }

    private static void Pump() => Dispatcher.UIThread.RunJobs();

    private static T Named<T>(Control root, string name)
        where T : Control
        => root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    private static string[] Buttons(Control root)
        => [.. root.GetVisualDescendants().OfType<Button>().Where(static b => b.IsEffectivelyVisible).Select(static b => (string)b.Content!)];

    // The words of the notice itself, not those on its buttons.
    private static string[] Texts(Control root)
        => [.. root.GetVisualDescendants().OfType<TextBlock>()
            .Where(static t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text) && t.FindAncestorOfType<Button>() is null)
            .Select(static t => t.Text!)];

    // The whole app at the width of a phone; the service already holds the state to show.
    private Task ShowAsync(IAppUpdateService service, Action<AppShellViewModel, Window, AppShellView> assert)
        => this.ShowAsync(
            service,
            (shell, window, view) =>
            {
                assert(shell, window, view);
                return Task.CompletedTask;
            });

    private async Task ShowAsync(
        IAppUpdateService service,
        Func<AppShellViewModel, Window, AppShellView, Task> assert,
        bool phone = true,
        int width = 390)
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                AppShellViewModel shell = FakeWorkspaceShell.Create(new ImmediateDispatcher(), appUpdateService: service);
                shell.Settings.IsPhone = phone;
                AppShellView view = new() { DataContext = shell };
                Window window = HeadlessWindows.Track(new Window { Width = width, Height = 844, Content = view }).Themed();
                Uri styles = new("avares://Nx.UI.Components/Themes/ControlStyles.axaml");
                window.Styles.Add(new StyleInclude(styles) { Source = styles });
                try
                {
                    window.Show();
                    Pump();
                    await assert(shell, window, view).ConfigureAwait(true);
                }
                finally
                {
                    window.Close();
                    await shell.DisposeAsync().ConfigureAwait(true);
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);

    private Task CheckAsync() => _service.CheckForUpdatesAsync(userInitiated: true, CancellationToken.None);

    private sealed class ImmediateDispatcher : IUIDispatcher
    {
        public void Post(Action action) => action();
    }

    private sealed class OfferedService(AppUpdateSnapshot current) : IAppUpdateService
    {
        public AppUpdateSnapshot Current { get; private set; } = current;

        public event Action<AppUpdateSnapshot>? SnapshotChanged;

        public void Publish(AppUpdateSnapshot snapshot)
        {
            this.Current = snapshot;
            this.SnapshotChanged?.Invoke(snapshot);
        }

        public Task CheckForUpdatesAsync(bool userInitiated, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task DownloadUpdateAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<bool> ApplyUpdateAndRestartAsync(CancellationToken cancellationToken) => Task.FromResult(false);

        public void NotifyProtocolVersionMismatch()
        {
        }
    }

    private sealed class Channel : HttpMessageHandler
    {
        public string? ManifestJson { get; set; }

        public int Requests { get; private set; }

        public void Publish(string version, bool hasApk = false, string? minimum = null)
        {
            ReleaseArtifactEntry artifact = new()
            {
                Url = "https://releases.example.com/app.bin",
                Sha256 = new string('a', 64),
                SizeBytes = 1,
                FileName = "app.bin",
            };
            ReleaseChannelManifest manifest = new()
            {
                SchemaVersion = 1,
                Brand = ClientBrand.Slug,
                Version = version,
                MinimumSupportedVersion = minimum ?? string.Empty,
                ReleaseNotesUrl = "https://releases.example.com/notes",
            };
            manifest.Artifacts["win-x64"] = artifact;
            if (hasApk)
            {
                manifest.Artifacts["android-apk"] = artifact;
            }

            this.ManifestJson = JsonSerializer.Serialize(manifest, ReleaseChannelManifestJsonContext.Default.ReleaseChannelManifest);
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            this.Requests++;
            return Task.FromResult(this.ManifestJson is null
                ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(this.ManifestJson) });
        }
    }
}

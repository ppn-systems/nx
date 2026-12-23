// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Nx.Contracts.Common;
using Nx.UI.Components.Views;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Shell;

[Collection("Headless")]
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "Every session is owned by the shell or workspace the test disposes.")]
public sealed class AnnouncementTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 23, 8, 0, 0, TimeSpan.Zero);
    private readonly FakeTimeProvider _time = new(s_now);

    private static AnnouncementItem Item(string title, bool important = false, int startedHoursAgo = 1, int endsInHours = 24, string body = "Nội dung")
        => new(Guid.CreateVersion7(), title, body, important, s_now.AddHours(-startedHoursAgo), s_now.AddHours(endsInHours), false);

    [Fact]
    public async Task TheBanner_ShowsImportantOnesFirst_AndClosingIsRememberedByTheAccount()
    {
        ShowcaseWorkspaceSession session = new(_time);
        session.SetAnnouncements(Item("Thường"), Item("Gấp", important: true, startedHoursAgo: 5));
        WorkspaceViewModel workspace = new(session, new SynchronousUIDispatcher(), new LocalizationService(), new InMemoryFilePickerService(), _time);
        await using (workspace.ConfigureAwait(true))
        {
            AnnouncementsViewModel announcements = workspace.Announcements;
            Assert.Equal("Gấp", announcements.Current!.Title);
            Assert.True(announcements.Current.IsImportant);
            Assert.NotEqual(string.Empty, announcements.WaitingText);

            await announcements.DismissCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal("Thường", announcements.Current!.Title);
            Assert.Equal(string.Empty, announcements.WaitingText);
            await announcements.DismissCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.False(announcements.HasBanner);
            Assert.Equal(2, announcements.Items.Count);

            // The next start of the app asks the server, which remembers it.
            WorkspaceViewModel again = new(session, new SynchronousUIDispatcher(), new LocalizationService(), new InMemoryFilePickerService(), _time);
            await using (again.ConfigureAwait(true))
            {
                Assert.False(again.Announcements.HasBanner);
                Assert.Equal(2, again.Announcements.Items.Count);
            }
        }
    }

    [Fact]
    public async Task AnAnnouncement_ArrivesEndsAndIsWithdrawn_WhileTheAppIsOpen()
    {
        ShowcaseWorkspaceSession session = new(_time);
        WorkspaceViewModel workspace = new(session, new SynchronousUIDispatcher(), new LocalizationService(), new InMemoryFilePickerService(), _time);
        await using (workspace.ConfigureAwait(true))
        {
            AnnouncementsViewModel announcements = workspace.Announcements;
            Assert.False(announcements.HasBanner);
            Assert.True(announcements.IsEmpty);

            AnnouncementItem lasting = Item("Cả tuần", endsInHours: 100);
            session.SetAnnouncements(Item("Một giờ", important: true, endsInHours: 1), lasting);
            await this.LetTheReloadRunAsync(() => announcements.HasBanner).ConfigureAwait(true);
            Assert.Equal("Một giờ", announcements.Current!.Title);

            _time.Advance(TimeSpan.FromHours(1));
            for (int i = 0; i < 500 && announcements.Items.Count != 1; i++)
            {
                await Task.Delay(10).ConfigureAwait(true);
            }

            Assert.Equal("Cả tuần", announcements.Current!.Title);
            _ = Assert.Single(announcements.Items);

            session.SetAnnouncements();
            await this.LetTheReloadRunAsync(() => !announcements.HasBanner).ConfigureAwait(true);
            Assert.False(announcements.HasBanner);
            Assert.True(announcements.IsEmpty);
        }
    }

    [Fact]
    public async Task WithoutAnAnswer_ALoadShowsItsError_AndAClosingSaysItWasNotSaved()
    {
        ShowcaseWorkspaceSession session = new(_time) { AnnouncementFailure = OpStatus.Unavailable };
        WorkspaceViewModel workspace = new(session, new SynchronousUIDispatcher(), new LocalizationService(), new InMemoryFilePickerService(), _time);
        await using (workspace.ConfigureAwait(true))
        {
            AnnouncementsViewModel announcements = workspace.Announcements;
            Assert.True(announcements.HasLoadError);
            Assert.False(announcements.IsEmpty);

            session.AnnouncementFailure = null;
            session.SetAnnouncements(Item("Gấp", important: true));
            await this.LetTheReloadRunAsync(() => !announcements.HasLoadError).ConfigureAwait(true);
            Assert.False(announcements.HasLoadError);
            session.AnnouncementFailure = OpStatus.Unavailable;

            await announcements.DismissCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.True(announcements.HasDismissError);
            Assert.True(announcements.HasBanner);
        }
    }

    [Theory]
    [InlineData("Phong 2*3*4, ma __init__")]
    [InlineData("~~x~~ va **dam** va *nghieng*")]
    [InlineData("Lenh `dotnet test` cho @name va @all")]
    [InlineData("__init__ @name https://vi.du/a_b__c__ xong")]
    public async Task TheText_IsShownExactlyAsWritten(string body)
    {
        ShowcaseWorkspaceSession session = new(_time);
        session.SetAnnouncements(Item("Lịch", body: body));
        WorkspaceViewModel workspace = new(session, new SynchronousUIDispatcher(), new LocalizationService(), new InMemoryFilePickerService(), _time);
        await using (workspace.ConfigureAwait(true))
        {
            IReadOnlyList<MessageTextSpan> spans = workspace.Announcements.Current!.Spans;

            Assert.Equal(body, string.Concat(spans.Select(static s => s.Text)));
            Assert.All(spans, static s => Assert.Equal(MessageTextStyle.None, s.Style));
            Assert.DoesNotContain(spans, static s => s.Kind == MessageTextSpanKind.Mention);
        }
    }

    [Fact]
    public async Task ALinkInTheText_IsMarkedButNotOpened()
    {
        ShowcaseWorkspaceSession session = new(_time);
        session.SetAnnouncements(Item("Lịch", body: "Xem tại https://vi.du/lich nhé"));
        WorkspaceViewModel workspace = new(session, new SynchronousUIDispatcher(), new LocalizationService(), new InMemoryFilePickerService(), _time);
        await using (workspace.ConfigureAwait(true))
        {
            int opened = 0;
            workspace.OpenExternalUriRequested += _ => opened++;

            MessageTextSpan link = Assert.Single(workspace.Announcements.Current!.Spans, static s => s.Kind == MessageTextSpanKind.Link);

            Assert.Equal("https://vi.du/lich", link.Text);
            Assert.Equal(0, opened);
        }
    }

    [Theory]
    [InlineData(1280, false)]
    [InlineData(1280, true)]
    [InlineData(400, false)]
    [InlineData(400, true)]
    public async Task TheBannerAndTheSettingsList_AreRendered(int width, bool dark)
    {
        HeadlessUnitTestSession headless = SharedHeadlessSession.Instance;
        _ = await headless.Dispatch(
            async () =>
            {
                AppShellViewModel shell = ShowcaseShellFactory.Create(new SynchronousUIDispatcher(), _time, startInWorkspace: false, localization: new LocalizationService());
                await using (shell.ConfigureAwait(true))
                {
                    ShowcaseWorkspaceSession session = new(_time);
                    session.SetAnnouncements(
                        Item("Nghỉ Tết Nguyên đán", important: true, body: "Trường nghỉ từ ngày 28.\nLịch học: https://vi.du/lich"),
                        Item("Họp phụ huynh"));
                    await shell.AttachSessionAsync(session).ConfigureAwait(true);

                    AppShellView view = new() { DataContext = shell };
                    Window window = HeadlessWindows.Track(new Window
                    {
                        Width = width,
                        Height = 840,
                        Content = view,
                        RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light,
                    });
                    try
                    {
                        window.Show();
                        Pump();

                        AnnouncementBannerView banner = view.GetVisualDescendants().OfType<AnnouncementBannerView>().Single();
                        Assert.True(banner.IsEffectivelyVisible);
                        Assert.True(banner.Bounds.Width <= width);
                        Assert.True(banner.FindControl<Button>("AnnouncementReadButton")!.IsEffectivelyVisible);
                        Assert.False(banner.FindControl<Button>("AnnouncementCloseButton")!.IsEffectivelyVisible);
                        Save(window, $"app-banner-{(dark ? "dark" : "light")}-{width}.png");

                        shell.Settings.OpenAt(SettingsSection.Announcements);
                        Pump();
                        Assert.Equal(2, shell.Settings.Announcements!.Items.Count);
                        Save(window, $"app-settings-{(dark ? "dark" : "light")}-{width}.png");
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            default).ConfigureAwait(true);
    }

    // A change heard from the server is read within ten seconds.
    private async Task LetTheReloadRunAsync(Func<bool> read)
    {
        _time.Advance(TimeSpan.FromSeconds(10));
        for (int i = 0; i < 500 && !read(); i++)
        {
            await Task.Delay(10).ConfigureAwait(true);
        }
    }

    private static void Pump()
    {
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    }

    private static void Save(Window window, string fileName)
    {
        using WriteableBitmap? frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        if (Environment.GetEnvironmentVariable("NX_UI_SCREENSHOT_DIR") is { Length: > 0 } directory)
        {
            _ = Directory.CreateDirectory(directory);
            frame.Save(Path.Combine(directory, fileName), new PngBitmapEncoderOptions());
        }
    }
}

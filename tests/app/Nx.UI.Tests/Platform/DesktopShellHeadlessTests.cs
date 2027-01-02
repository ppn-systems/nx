// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Shell.Platform.Desktop;
using Nx.UI.Components.Views.Settings;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.SignIn.Abstractions;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Storage.Preferences;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Scenes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Xunit;

namespace Nx.UI.Tests.Platform;

[Collection("Headless")]
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class DesktopShellHeadlessTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero));
    private readonly DesktopAccount _account = new("scope-tray", Guid.Parse("01930000-0000-7000-8000-000000000001"));

    [Theory]
    [InlineData(WindowCloseReason.WindowClosing, false, true, true, true)]
    [InlineData(WindowCloseReason.WindowClosing, false, false, true, false)]
    [InlineData(WindowCloseReason.WindowClosing, false, true, false, false)]
    [InlineData(WindowCloseReason.WindowClosing, true, true, true, false)]
    [InlineData(WindowCloseReason.OwnerWindowClosing, false, true, true, false)]
    [InlineData(WindowCloseReason.ApplicationShutdown, false, true, true, false)]
    [InlineData(WindowCloseReason.OSShutdown, false, true, true, false)]
    public void OnlyAMembersClose_Hides(WindowCloseReason reason, bool programmatic, bool preference, bool tray, bool hides)
        => Assert.Equal(hides, DesktopShell.HidesOnClose(reason, programmatic, preference, tray));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheEndOfTheApp_WaitsForTheDraftToBeStored(bool storeAnswers)
        => _ = await SharedHeadlessSession.Instance.Dispatch<bool>(
            async () =>
            {
                ConversationRoomItem room = _account.AddRoom("Nhóm");
                ConcurrentDictionary<Guid, string> disk = new();

                // As the local store: one write at a time, in the order of the calls.
                Task tail = Task.CompletedTask;
                async Task StoreAfterAsync(Task previous, Guid roomId, string text)
                {
                    await previous.ConfigureAwait(false);
                    await Task.Delay(TimeSpan.FromMilliseconds(400)).ConfigureAwait(false);
                    disk[roomId] = text;
                }

                _ = _account.Session.SaveDraftAsync(Arg.Any<Guid>(), Arg.Any<RoomDraftState?>(), Arg.Any<CancellationToken>())
                    .Returns(call =>
                    {
                        Guid roomId = call.ArgAt<Guid>(0);
                        string text = call.ArgAt<RoomDraftState?>(1)?.Text ?? string.Empty;

                        // A slow disk, or one that never answers.
                        return storeAnswers
                            ? tail = StoreAfterAsync(tail, roomId, text)
                            : new TaskCompletionSource().Task;
                    });
                AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), _time, startInWorkspace: false);
                await using (shell.ConfigureAwait(true))
                {
                    await shell.AttachSessionAsync(_account.Session).ConfigureAwait(true);
                    await shell.ActiveWorkspace!.SelectRoomAsync(room.RoomId).ConfigureAwait(true);
                    shell.ActiveWorkspace.MessageComposer.ComposerText = "đang viết dở";
                    Window window = Open();
                    IClassicDesktopStyleApplicationLifetime lifetime = Substitute.For<IClassicDesktopStyleApplicationLifetime>();
                    using DesktopShell desktop = DesktopShell.Attach(Application.Current!, window, shell, lifetime, hasTray: true, activatable: null, instance: null);

                    Stopwatch waited = Stopwatch.StartNew();
                    lifetime.Exit += Raise.EventWith(new ControlledApplicationLifetimeExitEventArgs(0));
                    waited.Stop();

                    if (storeAnswers)
                    {
                        Assert.Equal("đang viết dở", disk[room.RoomId]);
                    }
                    else
                    {
                        Assert.InRange(waited.Elapsed, TimeSpan.FromSeconds(1.9), TimeSpan.FromSeconds(30));
                    }

                    Assert.Empty(TrayIcon.GetIcons(Application.Current!)!);
                    window.Close();
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);

    [Fact]
    public Task TheTray_ShowsUnread_AndFollowsReadingSignOutAndLanguage()
        => RunAsync(async () =>
        {
            ConversationRoomItem room = _account.AddRoom("một");
            AppShellViewModel shell = this.CreateShell();
            await using (shell.ConfigureAwait(true))
            {
                await shell.AttachSessionAsync(_account.Session).ConfigureAwait(true);
                shell.SetAppInFront(false);
                Window window = Open();
                using DesktopShell desktop = DesktopShell.Attach(Application.Current!, window, shell, Substitute.For<IClassicDesktopStyleApplicationLifetime>(), hasTray: true, activatable: null, instance: null);
                TrayIcon tray = desktop.Tray!;
                Assert.Same(tray, Assert.Single(TrayIcon.GetIcons(Application.Current!)!));
                Assert.True(shell.Settings.HasTray);
                Assert.NotSame(desktop.IdleIcon, desktop.UnreadIcon);
                Assert.Same(desktop.IdleIcon, tray.Icon);
                Assert.Equal("Nx", tray.ToolTipText);

                _account.Receive(room, _time.GetUtcNow());

                Assert.Same(desktop.UnreadIcon, tray.Icon);
                Assert.Equal("Nx — có tin chưa đọc", tray.ToolTipText);
                Assert.Equal(["Mở Nx", "Thoát"], Headers(tray));

                shell.ToggleLocaleCommand.Execute(null);

                Assert.Equal(["Open Nx", shell.L.MenuQuitLabel], Headers(tray));
                Assert.Equal("Nx — you have unread messages", tray.ToolTipText);

                _account.Session.RoomPreferences.RoomReadStateUpdated += Raise.Event<Action<Guid, long, int>>(room.RoomId, 6L, 0);

                Assert.Same(desktop.IdleIcon, tray.Icon);
                Assert.Equal("Nx", tray.ToolTipText);

                _account.Receive(room, _time.GetUtcNow(), seq: 7);
                Assert.Same(desktop.UnreadIcon, tray.Icon);
                await shell.SignOutActiveScopeCommand.ExecuteAsync(null).ConfigureAwait(true);

                Assert.Same(desktop.IdleIcon, tray.Icon);

                int quits = 0;
                shell.QuitRequested = () => quits++;
                Raise_(tray.Menu!.Items.OfType<NativeMenuItem>().Last(), "Click");
                Assert.Equal(1, quits);
                window.Close();
            }
        });

    [Fact]
    public Task TheUnreadIcon_IsTheLogoWithADotOfTheBadgeColour()
        => RunAsync(() =>
        {
            using Stream stream = AssetLoader.Open(new Uri("avares://Nx.UI.Components/Assets/logo.ico"));
            using Bitmap logo = new(stream);
            using RenderTargetBitmap unread = DesktopShell.DrawUnread(logo);
            byte[] pixel = new byte[4];
            nint buffer = Marshal.AllocHGlobal(pixel.Length);
            try
            {
                unread.CopyPixels(new PixelRect(46, 18, 1, 1), buffer, pixel.Length, pixel.Length);
                Marshal.Copy(buffer, pixel, 0, pixel.Length);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }

            // Nx.UnreadBadge, #D34247, in either channel order.
            Assert.Equal(0x42, pixel[1]);
            Assert.Equal(0xD3, Math.Max(pixel[0], pixel[2]));
            return Task.CompletedTask;
        });

    [Fact]
    public Task ClosingByTheMember_HidesWithoutTheViewer_AndEveryOtherCloseEnds()
        => RunAsync(async () =>
        {
            AppShellViewModel shell = this.CreateShell();
            await using (shell.ConfigureAwait(true))
            {
                await shell.AttachSessionAsync(_account.Session).ConfigureAwait(true);
                Window window = Open();
                bool closed = false;
                window.Closed += (_, _) => closed = true;
                using DesktopShell desktop = DesktopShell.Attach(Application.Current!, window, shell, Substitute.For<IClassicDesktopStyleApplicationLifetime>(), hasTray: true, activatable: null, instance: null);
                shell.Settings.CloseToTray = true;
                shell.ActiveWorkspace!.MessageTimeline.PhotoViewer.IsOpen = true;

                Assert.True(CloseAsTheSystemDoes(window, WindowCloseReason.WindowClosing));

                Assert.False(closed);
                Assert.False(window.IsVisible);
                Assert.False(shell.ActiveWorkspace.MessageTimeline.PhotoViewer.IsOpen);

                window.Show();
                window.Close();

                Assert.True(closed);
            }
        });

    [Fact]
    public Task TheFirstHide_SaysThatTheAppKeepsRunning_OnceEver_AndAClickBringsItBack()
        => RunAsync(async () =>
        {
            FakeUserPreferencesStore store = new();
            FakeDesktopNotifier notifier = new();
            AppShellViewModel shell = this.CreateShell(notifier, store);
            await using (shell.ConfigureAwait(true))
            {
                // As the app does at a start: nothing is saved before the stored preferences are loaded.
                await shell.Settings.LoadAsync().ConfigureAwait(true);
                Window window = Open();
                using DesktopShell desktop = DesktopShell.Attach(Application.Current!, window, shell, Substitute.For<IClassicDesktopStyleApplicationLifetime>(), hasTray: true, activatable: null, instance: null);

                Assert.True(CloseAsTheSystemDoes(window, WindowCloseReason.WindowClosing));

                FakeDesktopNotification note = Assert.Single(notifier.Created);
                Assert.Equal("Nx vẫn đang chạy", Assert.Single(note.Shown).Title);
                notifier.Click(note);
                Assert.True(window.IsVisible);

                Assert.True(CloseAsTheSystemDoes(window, WindowCloseReason.WindowClosing));
                _ = Assert.Single(note.Shown);
                window.Close();
            }

            FakeDesktopNotifier next = new();
            AppShellViewModel again = this.CreateShell(next, store);
            await using (again.ConfigureAwait(true))
            {
                await again.Settings.LoadAsync().ConfigureAwait(true);
                again.NoteHiddenToTray();
                Assert.Empty(next.Created);
            }
        });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task AStartWithTheSystem_LeavesTheWindowHidden_AndMessagesReachTheNotifications(bool startsInTray)
        => RunAsync(async () =>
        {
            FakeDesktopNotifier notifier = new();
            ConversationRoomItem room = _account.AddRoom("một");
            AppShellViewModel shell = this.CreateShell(notifier);
            await using (shell.ConfigureAwait(true))
            {
                await shell.AttachSessionAsync(_account.Session).ConfigureAwait(true);
                Window window = HeadlessWindows.Track(new Window { Width = 400, Height = 300 });
                IClassicDesktopStyleApplicationLifetime lifetime = Substitute.For<IClassicDesktopStyleApplicationLifetime>();
                lifetime.MainWindow = null;
                using DesktopShell desktop = DesktopShell.Attach(Application.Current!, window, shell, lifetime, hasTray: true, activatable: null, instance: null);

                DesktopShell.Place(lifetime, window, shell, startsInTray);

                // The lifetime shows its main window at this point of a start.
                lifetime.MainWindow?.Show();
                Assert.Equal(!startsInTray, window.IsVisible);
                Dispatcher.UIThread.RunJobs();
                Assert.Same(window, lifetime.MainWindow);
                Assert.Equal(!startsInTray, window.IsVisible);

                _account.Receive(room, _time.GetUtcNow());
                Assert.Equal(startsInTray ? 1 : 0, notifier.Created.Count);

                Raise_(desktop.Tray!, "Clicked");
                Assert.True(window.IsVisible);
                window.Close();
            }
        });

    [Theory]
    [InlineData(WindowCloseReason.WindowClosing, false, true)]
    [InlineData(WindowCloseReason.WindowClosing, true, false)]
    [InlineData(WindowCloseReason.OSShutdown, true, true)]
    public Task TheWindow_ClosesOrHides_ByThePreferenceAndTheReason(WindowCloseReason reason, bool preference, bool closes)
        => RunAsync(async () =>
        {
            AppShellViewModel shell = this.CreateShell();
            await using (shell.ConfigureAwait(true))
            {
                Window window = Open();
                using DesktopShell desktop = DesktopShell.Attach(Application.Current!, window, shell, Substitute.For<IClassicDesktopStyleApplicationLifetime>(), hasTray: true, activatable: null, instance: null);
                shell.Settings.CloseToTray = preference;

                Assert.Equal(!closes, CloseAsTheSystemDoes(window, reason));
                window.Close();
            }
        });

    [Theory]
    [InlineData("menu")]
    [InlineData("tray")]
    [InlineData("dock")]
    [InlineData("second start")]
    [InlineData("notification")]
    public Task EveryWayBack_ShowsRestoresAndLocksWhenItsTimeHasCome(string way)
        => RunAsync(async () =>
        {
            string directory = Path.Combine(Path.GetTempPath(), "nx-front-" + Guid.NewGuid().ToString("N"));
            Assert.True(SingleInstance.TryStart(directory, out SingleInstance? instance));
            FakeDesktopNotifier notifier = new();
            IActivatableLifetime activatable = Substitute.For<IActivatableLifetime>();
            ConversationRoomItem room = _account.AddRoom("một");
            AppShellViewModel shell = this.CreateShell(notifier);
            await using (shell.ConfigureAwait(true))
            {
                using (instance)
                {
                    await shell.AttachSessionAsync(_account.Session).ConfigureAwait(true);
                    Window window = Open();
                    using DesktopShell desktop = DesktopShell.Attach(Application.Current!, window, shell, Substitute.For<IClassicDesktopStyleApplicationLifetime>(), hasTray: true, activatable, instance);
                    shell.SetAppInFront(false);
                    _account.Receive(room, _time.GetUtcNow());
                    window.WindowState = WindowState.Maximized;
                    window.WindowState = WindowState.Minimized;
                    window.Hide();
                    shell.Settings.LockOnIdle = true;
                    _time.Advance(TimeSpan.FromMinutes(6));

                    switch (way)
                    {
                        case "menu":
                            Raise_(desktop.Tray!.Menu!.Items.OfType<NativeMenuItem>().First(), "Click");
                            break;
                        case "tray":
                            Raise_(desktop.Tray!, "Clicked");
                            break;
                        case "dock":
                            activatable.Activated += Raise.EventWith(new ActivatedEventArgs(ActivationKind.Reopen));
                            break;
                        case "second start":
                            Assert.False(SingleInstance.TryStart(directory, out _));
                            Dispatcher.UIThread.RunJobs();
                            break;
                        default:
                            notifier.Click(notifier.Created[0]);
                            break;
                    }

                    Assert.True(window.IsVisible);
                    Assert.Equal(WindowState.Maximized, window.WindowState);
                    Assert.True(shell.IsWorkspaceLocked);
                    window.Close();
                }
            }

            Directory.Delete(directory, recursive: true);
        });

    [Fact]
    public Task WithoutATray_ThereIsNoIconNoSwitchAndNoHiding()
        => RunAsync(async () =>
        {
            AppShellViewModel shell = this.CreateShell();
            await using (shell.ConfigureAwait(true))
            {
                Window window = Open();
                using DesktopShell desktop = DesktopShell.Attach(Application.Current!, window, shell, Substitute.For<IClassicDesktopStyleApplicationLifetime>(), hasTray: false, activatable: null, instance: null);
                shell.Settings.CloseToTray = true;

                Assert.Null(desktop.Tray);
                Assert.False(shell.Settings.HasTray);
                Assert.False(CloseAsTheSystemDoes(window, WindowCloseReason.WindowClosing));
                window.Close();
            }
        });

    [Fact]
    public Task TheSwitch_IsKept_AndShownOnlyWithATray()
        => RunAsync(async () =>
        {
            string path = Path.Combine(Path.GetTempPath(), "nx-prefs-" + Guid.NewGuid().ToString("N") + ".json");
            JsonFileUserPreferencesStore store = new(path);
            AppShellViewModel shell = this.CreateShell(preferences: store);
            await using (shell.ConfigureAwait(true))
            {
                await shell.Settings.LoadAsync().ConfigureAwait(true);
                GeneralSettingsView view = new() { DataContext = shell.Settings };
                Window window = HeadlessWindows.Track(new Window { Width = 600, Height = 600, Content = view });
                window.Show();
                Dispatcher.UIThread.RunJobs();
                ToggleSwitch toggle = view.GetVisualDescendants().OfType<ToggleSwitch>()
                    .Single(candidate => AutomationProperties.GetName(candidate) == shell.L.SettingsCloseToTrayLabel);
                Assert.False(toggle.IsEffectivelyVisible);

                shell.Settings.HasTray = true;
                Dispatcher.UIThread.RunJobs();
                Assert.True(toggle.IsEffectivelyVisible);
                Assert.True(shell.Settings.CloseToTray);

                toggle.IsChecked = false;

                Assert.True((await store.LoadAsync().ConfigureAwait(true)).QuitsOnClose);
                AppShellViewModel again = this.CreateShell(preferences: store);
                await using (again.ConfigureAwait(true))
                {
                    await again.Settings.LoadAsync().ConfigureAwait(true);
                    Assert.False(again.Settings.CloseToTray);
                }

                window.Close();
            }

            File.Delete(path);
        });

    private static Task RunAsync(Func<Task> test)
        => SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                await test().ConfigureAwait(true);
                return true;
            },
            CancellationToken.None);

    private static Window Open()
    {
        Window window = HeadlessWindows.Track(new Window { Width = 400, Height = 300 });
        window.Show();
        return window;
    }

    private static string[] Headers(TrayIcon tray)
        => [.. tray.Menu!.Items.OfType<NativeMenuItem>().Select(static item => item.Header!)];

    // What the platform calls when the member, or the system, closes the window; true when the close was refused.
    private static bool CloseAsTheSystemDoes(Window window, WindowCloseReason reason)
    {
        object impl = typeof(TopLevel).GetProperty("PlatformImpl", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(window)!;
        Delegate closing = (Delegate)impl.GetType().GetProperty("Closing")!.GetValue(impl)!;
        bool refused = (bool)closing.DynamicInvoke(reason)!;
        if (!refused)
        {
            window.Close();
        }

        return refused;
    }

    // Raises an event that only the platform raises.
    private static void Raise_(object source, string name)
    {
        Delegate? handlers = (Delegate?)source.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(source);
        Assert.NotNull(handlers);
        _ = handlers.DynamicInvoke(source, EventArgs.Empty);
    }

    private AppShellViewModel CreateShell(IDesktopNotifier? notifier = null, IUserPreferencesStore? preferences = null)
        => new(
            new FakeSynchronousUIDispatcher(),
            Substitute.For<IServerConnectionGateway>(),
            new LocalizationService(),
            preferences ?? new FakeUserPreferencesStore(),
            new FakeStorageUsageService(_time),
            new FakeStartupRegistrationService(),
            new FakeNotificationSoundPlayer(),
            new FakeScreenCaptureService(),
            new FakeClipboardService(),
            new FakeFilePickerService(),
            _time,
            desktopNotifier: notifier);
}

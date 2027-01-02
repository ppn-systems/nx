// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Controls;
using Nx.UI.Components.Views.Shell;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Xunit;

namespace Nx.UI.Tests.Workspace.Notices;

/// <summary>A save that fails after its dialog was closed is said in the banner over the workspace.</summary>
[Collection("Headless")]
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class LateFailureBannerHeadlessTests
{
    private const string NotSaved = "Chưa lưu được. Vui lòng thử lại.";
    private const string GroupMayExist = "Máy chủ không phản hồi. Nhóm có thể đã được tạo, hãy kiểm tra danh sách trước khi thử lại.";

    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000f8a1");

    public enum Dialog
    {
        GroupRefused,
        GroupUnanswered,
        GroupProfile,
        DisappearingTimer,
    }

    [Theory]
    [InlineData(Dialog.GroupRefused, NotSaved)]
    [InlineData(Dialog.GroupUnanswered, GroupMayExist)]
    [InlineData(Dialog.GroupProfile, NotSaved)]
    [InlineData(Dialog.DisappearingTimer, NotSaved)]
    public Task AFailureAfterItsDialogWasClosed_IsReadInTheBanner(Dialog dialog, string sentence)
        => RunAsync(async scene =>
        {
            Assert.Empty(scene.Shown());

            await scene.FailLateAsync(dialog).ConfigureAwait(true);

            Assert.Equal([("ActionNotDoneBanner", sentence)], scene.Shown());
        });

    [Fact]
    public Task OfTwoFailures_BothAreRead_AndTheKeyboardClosesThem()
        => RunAsync(async scene =>
        {
            await scene.FailLateAsync(Dialog.GroupUnanswered).ConfigureAwait(true);
            ViewPictures.Save(scene.Window, "late-failure-banner-desktop");
            await scene.FailLateAsync(Dialog.DisappearingTimer).ConfigureAwait(true);
            Assert.Equal([("ActionNotDoneBanner", GroupMayExist + "\n" + NotSaved)], scene.Shown());
            ViewPictures.Save(scene.Window, "late-failure-banner-two");

            // The same sentence from a second dialog is not said twice.
            await scene.FailLateAsync(Dialog.GroupProfile).ConfigureAwait(true);
            Assert.Equal([("ActionNotDoneBanner", GroupMayExist + "\n" + NotSaved)], scene.Shown());

            Button close = scene.CloseButton("ActionNotDoneBanner");
            Assert.Equal(scene.Shell.L.CloseButton, AutomationProperties.GetName(close));
            Assert.True(close.Focus(NavigationMethod.Tab));
            scene.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            scene.Window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            HeadlessPump.Frames(2);

            Assert.Empty(scene.Shown());
        });

    [Fact]
    public Task OnAPhone_EveryBannerIsClosedByATapOnAFingersRoom()
        => RunAsync(async scene =>
        {
            scene.Window.Width = 360;
            scene.Window.Height = 740;
            scene.Shell.SetCompactLayout(true);
            await scene.FailLateAsync(Dialog.GroupUnanswered).ConfigureAwait(true);
            ViewPictures.Save(scene.Window, "late-failure-banner-phone");

            // The two notices that are not late failures of a dialog are drawn by the same control.
            scene.Shell.ActiveWorkspace!.CreateGroupDialog.IsAvatarNotSetNoticeVisible = true;
            scene.Shell.Profile.LateNotice.Text = NotSaved;
            HeadlessPump.Frames(2);
            Assert.Equal(
                [
                    ("GroupAvatarNotSetBanner", "Đã tạo nhóm nhưng chưa đặt được ảnh đại diện."),
                    ("ActionNotDoneBanner", GroupMayExist),
                    ("ProfileActionNotDoneBanner", NotSaved),
                ],
                scene.Shown());

            foreach ((string name, _) in scene.Shown())
            {
                Button close = scene.CloseButton(name);
                Assert.True(close.Bounds.Width >= 44 && close.Bounds.Height >= 44, $"{name}: {close.Bounds.Size}");

                // A corner of the area, outside the 24 the desktop draws.
                Point corner = close.TranslatePoint(new Point(4, 4), scene.Window)!.Value;
                scene.Window.CaptureRenderedFrame()?.Dispose();
                scene.Window.MouseDown(corner, MouseButton.Left);
                scene.Window.MouseUp(corner, MouseButton.Left);
                HeadlessPump.Frames(2);
                Assert.DoesNotContain(scene.Shown(), banner => banner.Name == name);
            }
        });

    private static async Task RunAsync(Func<Scene, Task> test)
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                Scene scene = new();
                await using (scene.Shell.ConfigureAwait(true))
                {
                    await scene.OpenAsync().ConfigureAwait(true);
                    try
                    {
                        await test(scene).ConfigureAwait(true);
                    }
                    finally
                    {
                        scene.Window.Close();
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    private sealed class Scene
    {
        private readonly AppShellView _view = new();
        private readonly IWorkspaceSession _session = LateFailureSession.Create(s_room);

        public Scene()
        {
            this.Shell = FakeWorkspaceShell.Create(
                new FakeSynchronousUIDispatcher(),
                new FakeTimeProvider(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero)),
                startInWorkspace: false);
            this.Window = HeadlessWindows.Track(new Window { Width = 1320, Height = 840 }).Themed();
            Uri styles = new("avares://Nx.UI.Components/Themes/ControlStyles.axaml");
            this.Window.Styles.Add(new StyleInclude(styles) { Source = styles });
        }

        public AppShellViewModel Shell { get; }

        public Window Window { get; }

        public async Task OpenAsync()
        {
            await this.Shell.AttachSessionAsync(_session).ConfigureAwait(true);
            await this.Shell.ActiveWorkspace!.SelectRoomAsync(s_room).ConfigureAwait(true);
            _view.DataContext = this.Shell;
            this.Window.Content = _view;
            this.Window.Show();
            HeadlessPump.Frames(3);
        }

        public async Task FailLateAsync(Dialog dialog)
        {
            await LateFailureSession.FailLateAsync(_session, this.Shell.ActiveWorkspace!, dialog).ConfigureAwait(true);
            HeadlessPump.Frames(2);
        }

        /// <summary>The notices on screen, top to bottom, each with the sentence a person reads.</summary>
        public IReadOnlyList<(string Name, string Text)> Shown()
            => [.. _view.GetVisualDescendants().OfType<NoticeBanner>()
                .Where(static banner => banner.IsEffectivelyVisible)
                .Select(static banner => (banner.Name!, banner.GetVisualDescendants().OfType<TextBlock>().Single().Text!))];

        public Button CloseButton(string banner)
            => _view.GetVisualDescendants().OfType<NoticeBanner>().Single(b => b.Name == banner)
                .GetVisualDescendants().OfType<Button>().Single();
    }
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Time.Testing;
using Nx.Shell.Platform;
using Nx.UI.Components.Controls;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;
using Ellipse = Avalonia.Controls.Shapes.Ellipse;

namespace Nx.UI.Tests.Timeline;

/// <summary>One click on a file attachment performs exactly one action: row opens, folder button reveals.</summary>
[Collection("Headless")]
public sealed class AttachmentSingleActionTests
{
    [Fact]
    public async Task PdfRow_SinglePointerClick_RunsPrimaryActionOnce()
    {
        HeadlessUnitTestSession session = SharedHeadlessSession.Instance;
        _ = await session.Dispatch(
            () =>
            {
                InMemoryFilePickerService picker = new();
                MessageEntryViewModel entry = CreatePdf(picker, preloaded: true);
                AttachmentPreviewControl control = new() { DataContext = entry };
                Window window = HeadlessWindows.Track(new Window { Width = 500, Height = 400, Content = control });
                window.Show();
                try
                {
                    Pump();
                    Button target = FindOpenTarget(control);
                    Click(target);
                    AssertAfterRowClick(picker);
                }
                finally
                {
                    window.Close();
                }

                return Task.FromResult(true);
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    [Fact]
    public async Task FolderButton_SinglePointerClick_RevealsOnce()
    {
        HeadlessUnitTestSession session = SharedHeadlessSession.Instance;
        _ = await session.Dispatch(
            () =>
            {
                InMemoryFilePickerService picker = new();
                MessageEntryViewModel entry = CreatePdf(picker, preloaded: true);
                AttachmentPreviewControl control = new() { DataContext = entry };
                Window window = HeadlessWindows.Track(new Window { Width = 500, Height = 400, Content = control });
                window.Show();
                try
                {
                    Pump();
                    Button folder = control.GetVisualDescendants().OfType<Button>()
                        .First(b => Avalonia.Automation.AutomationProperties.GetName(b) == entry.OpenFolderTooltip);
                    Click(folder);
                    _ = Assert.Single(picker.RevealedFiles);
                    AssertNoOpen(picker);
                }
                finally
                {
                    window.Close();
                }

                return Task.FromResult(true);
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    [Fact]
    public async Task PdfWithoutThumbnail_RendersNoPlaceholderOrPreviewArea()
    {
        HeadlessUnitTestSession session = SharedHeadlessSession.Instance;
        _ = await session.Dispatch(
            () =>
            {
                InMemoryFilePickerService picker = new();
                MessageEntryViewModel entry = CreatePdf(picker, preloaded: true);
                AttachmentPreviewControl control = new() { DataContext = entry };
                Window window = HeadlessWindows.Track(new Window { Width = 500, Height = 400, Content = control });
                window.Show();
                try
                {
                    Pump();
                    Assert.False(entry.ShowAttachmentPreviewArea);
                    Assert.DoesNotContain(control.GetVisualDescendants(), v => v is Ellipse);
                    Assert.DoesNotContain(
                        control.GetVisualDescendants().OfType<Control>(),
                        v => v.IsEffectivelyVisible && v.Height == 172);
                    _ = control.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "AttachmentOpenRow");
                    Border preview = control.GetVisualDescendants().OfType<Border>().First(b => b.CornerRadius.TopLeft == 8 && b.ClipToBounds);
                    Assert.False(preview.IsVisible);
                    Assert.Contains(
                        control.GetVisualDescendants().OfType<Button>(),
                        b => Avalonia.Automation.AutomationProperties.GetName(b) == entry.OpenFolderTooltip);
                }
                finally
                {
                    window.Close();
                }

                return Task.FromResult(true);
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    [Fact]
    public async Task PrimaryAction_OnPdf_NeverExecutesFolderCommand_WhenPreviewNotLoaded()
    {
        InMemoryFilePickerService picker = new();
        MessageEntryViewModel entry = CreatePdf(picker, preloaded: false);

        await entry.PrimaryAttachmentCardActionCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = Assert.Single(picker.OpenedFiles);
        Assert.Empty(picker.RevealedFiles);
        Assert.False(entry.IsAttachmentPreviewLoaded);
    }

    [Fact]
    public async Task PrimaryAction_OnUnloadedImage_StillLoadsPreviewOnly()
    {
        InMemoryFilePickerService picker = new();
        ChatAttachmentPreview image = ChatAttachmentPreview.Create(Guid.NewGuid(), "a.png", "image/png", 2048);
        MessageEntryViewModel entry = CreateEntry(image, picker, preloaded: false);

        await entry.PrimaryAttachmentCardActionCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.True(entry.IsAttachmentPreviewLoaded);
        Assert.Empty(picker.OpenedFiles);
        Assert.Empty(picker.RevealedFiles);
    }

    [Fact]
    public async Task DesktopFilePickerService_Reveal_StartsExactlyOneProcess_WithoutShellExecute()
    {
        string path = Path.Combine(Path.GetTempPath(), "nx-249-" + Guid.NewGuid().ToString("N") + ".pdf");
        await File.WriteAllBytesAsync(path, [1]).ConfigureAwait(true);
        try
        {
            int started = 0;
            DesktopFilePickerService service = new(() => null, null, null, startInfo =>
            {
                _ = Interlocked.Increment(ref started);
                _ = startInfo;
                return true;
            });

            string? result = await service.SaveToDownloadsAndRevealAsync("x.pdf", [1], path).ConfigureAwait(true);

            Assert.Equal(path, result);
            Assert.Equal(1, started);
            ProcessStartInfo info = DesktopFilePickerService.BuildRevealStartInfo(path, FileManagerPlatform.Windows)!;
            Assert.Equal("explorer.exe", info.FileName);
            Assert.Equal("/select,\"" + path + "\"", info.Arguments);
            Assert.False(info.UseShellExecute);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task DesktopFilePickerService_ConcurrentReveal_SecondCallIsDropped()
    {
        string path = Path.Combine(Path.GetTempPath(), "nx-249-" + Guid.NewGuid().ToString("N") + ".pdf");
        await File.WriteAllBytesAsync(path, [1]).ConfigureAwait(true);
        try
        {
            int started = 0;
            using ManualResetEventSlim entered = new(false);
            using ManualResetEventSlim release = new(false);
            DesktopFilePickerService service = new(() => null, null, null, startInfo =>
            {
                _ = Interlocked.Increment(ref started);
                _ = startInfo;
                entered.Set();
                release.Wait();
                return true;
            });

            Task<string?> first = Task.Run(() => service.SaveToDownloadsAndRevealAsync("x.pdf", [1], path));
            entered.Wait();
            string? second = await service.SaveToDownloadsAndRevealAsync("x.pdf", [1], path).ConfigureAwait(true);
            release.Set();
            _ = await first.ConfigureAwait(true);

            Assert.Equal(path, second);
            Assert.Equal(1, started);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task DesktopFilePickerService_OpenInDefaultApp_StartsOneProcess_ForExistingFileOnly()
    {
        string path = Path.Combine(Path.GetTempPath(), "nx-249-" + Guid.NewGuid().ToString("N") + ".pdf");
        await File.WriteAllBytesAsync(path, [1]).ConfigureAwait(true);
        try
        {
            int started = 0;
            DesktopFilePickerService service = new(() => null, null, null, startInfo =>
            {
                _ = Interlocked.Increment(ref started);
                _ = startInfo;
                return true;
            });

            Assert.True(await service.OpenInDefaultAppAsync(path).ConfigureAwait(true));
            Assert.Equal(1, started);
            Assert.False(await service.OpenInDefaultAppAsync(path + ".missing").ConfigureAwait(true));
            Assert.False(await service.OpenInDefaultAppAsync(" ").ConfigureAwait(true));
            Assert.Equal(1, started);

            ProcessStartInfo info = DesktopFilePickerService.BuildOpenStartInfo(path, FileManagerPlatform.Windows)!;
            Assert.True(info.UseShellExecute);
            Assert.Equal(path, info.FileName);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("setup.exe", true)]
    [InlineData("SETUP.EXE", true)]
    [InlineData("run.Ps1", true)]
    [InlineData("a.bat", true)]
    [InlineData("a.msi", true)]
    [InlineData("a.js", true)]
    [InlineData("a.lnk", true)]
    [InlineData("a.sh", true)]
    [InlineData("a.apk", true)]
    [InlineData("a.appref-ms", true)]
    [InlineData("setup.exe.", true)]
    [InlineData("setup.exe ", true)]
    [InlineData("SETUP.EXE . ", true)]
    [InlineData("a.pdf", false)]
    [InlineData("a.DOCX", false)]
    [InlineData("a.png", false)]
    [InlineData("noext", false)]
    public void IsExecutableExtension_DecisionTable(string name, bool blocked)
        => Assert.Equal(blocked, DesktopFilePickerService.IsExecutableExtension(name));

    [Fact]
    public async Task DesktopFilePickerService_OpenInDefaultApp_ExecutableIsRevealedNotLaunched()
    {
        string path = Path.Combine(Path.GetTempPath(), "nx-249-" + Guid.NewGuid().ToString("N") + ".EXE");
        await File.WriteAllBytesAsync(path, [1]).ConfigureAwait(true);
        try
        {
            System.Collections.Generic.List<ProcessStartInfo> launched = [];
            DesktopFilePickerService service = new(() => null, null, null, startInfo =>
            {
                launched.Add(startInfo);
                return true;
            });

            Assert.True(await service.OpenInDefaultAppAsync(path).ConfigureAwait(true));

            ProcessStartInfo only = Assert.Single(launched);
            Assert.NotEqual(path, only.FileName);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Workspace_PdfPrimaryAction_OpensOnce_RevealsNever_FolderButtonRevealsOnce()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 13, 15, 0, TimeSpan.Zero));
        LocalizationService loc = new();
        InMemoryFilePickerService picker = new();
        ShowcaseWorkspaceSession session = new(time);
        await using (session.ConfigureAwait(true))
        {
            WorkspaceViewModel ws = new(session, new SynchronousUIDispatcher(), loc, picker, time);
            await using (ws.ConfigureAwait(true))
            {
                await ws.InitializeAsync().ConfigureAwait(true);
                picker.NextFiles.Add(new PickedMediaFile { FileName = "Hop_Dong.pdf", ContentType = "application/pdf", Data = [0x25, 0x50, 0x44, 0x46, 0x2D] });
                await ws.MessageComposer.PickAndSendFileCommand.ExecuteAsync(null).ConfigureAwait(true);
                await ws.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);

                MessageEntryViewModel pdf = ws.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Last();
                await pdf.PrimaryAttachmentCardActionCommand.ExecuteAsync(null).ConfigureAwait(true);

                _ = Assert.Single(picker.OpenedFiles);
                Assert.Empty(picker.RevealedFiles);
                _ = Assert.Single(picker.SavedToDownloads);

                await ((IAsyncRelayCommand)pdf.OpenAttachmentFolderCommand!).ExecuteAsync(null).ConfigureAwait(true);

                _ = Assert.Single(picker.RevealedFiles);
                _ = Assert.Single(picker.OpenedFiles);
            }
        }
    }

    private static MessageEntryViewModel CreatePdf(InMemoryFilePickerService picker, bool preloaded)
        => CreateEntry(ChatAttachmentPreview.Create(Guid.NewGuid(), "Ke_Hoach.pdf", "application/pdf", 655360), picker, preloaded);

    private static MessageEntryViewModel CreateEntry(ChatAttachmentPreview attachment, InMemoryFilePickerService picker, bool preloaded)
    {
        IRelayCommand folder = new AsyncRelayCommand(async () => { _ = await picker.SaveToDownloadsAndRevealAsync("Ke_Hoach.pdf", [1]).ConfigureAwait(true); });
        return new MessageEntryViewModel(
            Guid.NewGuid(), false, false, true, true, false, false,
            "An", "A", 1, string.Empty, false, string.Empty, false, string.Empty, string.Empty,
            [], "10:00", false, string.Empty, string.Empty, false, string.Empty, string.Empty, string.Empty, string.Empty,
            new RelayCommand(() => { }),
            new RelayCommand(() => { }),
            new RelayCommand<string>(_ => { }),
            attachment: attachment,
            isAttachmentPreviewLoaded: preloaded,
            openAttachmentFolderCommand: folder,
            openFolderTooltip: "Open folder")
        {
            OpenAttachmentCommand = new AsyncRelayCommand(async () => { _ = await picker.OpenInDefaultAppAsync("memory://downloads/" + attachment.FileName).ConfigureAwait(true); }),
        };
    }

    private static Button FindOpenTarget(AttachmentPreviewControl control)
        => control.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "AttachmentOpenRow");

    private static void AssertAfterRowClick(InMemoryFilePickerService picker)
    {
        _ = Assert.Single(picker.OpenedFiles);
        Assert.Empty(picker.RevealedFiles);
    }

    private static void AssertNoOpen(InMemoryFilePickerService picker) => Assert.Empty(picker.OpenedFiles);

    private static void Click(Control control)
    {
        Window window = Assert.IsType<Window>(TopLevel.GetTopLevel(control));
        Point center = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseDown(center, MouseButton.Left);
        window.MouseUp(center, MouseButton.Left);
        Pump();
    }

    private static void Pump()
    {
        for (int i = 0; i < 12; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        }
    }
}

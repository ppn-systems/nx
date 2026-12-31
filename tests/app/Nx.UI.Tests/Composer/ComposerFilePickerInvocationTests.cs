// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Views;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Composer;

/// <summary>Each composer pick click must open exactly one OS picker (cancel must not open a second).</summary>
public sealed class ComposerFilePickerInvocationTests
{
    private static PickedMediaFile Img(string name) => new()
    {
        FileName = name,
        ContentType = "image/jpeg",
        Data = [0x89, 0x50, 0x4E, 0x47],
        ImageWidth = 10,
        ImageHeight = 10,
    };

    private static async Task WithWorkspaceAsync(InMemoryFilePickerService picker, Func<WorkspaceViewModel, Task> body)
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 13, 15, 0, TimeSpan.Zero));
        ShowcaseWorkspaceSession session = new(time);
        await using (session.ConfigureAwait(true))
        {
            WorkspaceViewModel ws = new(session, new SynchronousUIDispatcher(), new LocalizationService(), picker, time);
            await using (ws.ConfigureAwait(true))
            {
                await ws.InitializeAsync().ConfigureAwait(true);
                await body(ws).ConfigureAwait(true);
            }
        }
    }

    [Fact]
    public async Task PickImage_WithFiles_OpensOnePickerAndStagesAll()
    {
        InMemoryFilePickerService picker = new();
        picker.NextImages.Add(Img("a.jpg"));
        picker.NextImages.Add(Img("b.jpg"));
        await WithWorkspaceAsync(picker, async ws =>
        {
            await ws.MessageComposer.Attachments.PickAndSendImageCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.Equal(1, picker.PickImagesCalls);
            Assert.Equal(0, picker.PickImageCalls);
            Assert.Equal(2, ws.MessageComposer.Attachments.PendingAttachments.Count);
        }).ConfigureAwait(true);
    }

    [Theory]
    [InlineData("image")]
    [InlineData("file")]
    [InlineData("folder")]
    public async Task Pick_Cancelled_OpensOnePickerAndStagesNothing(string kind)
    {
        InMemoryFilePickerService picker = new();
        await WithWorkspaceAsync(picker, async ws =>
        {
            await (kind switch
            {
                "image" => ws.MessageComposer.Attachments.PickAndSendImageCommand,
                "file" => ws.MessageComposer.Attachments.PickAndSendFileCommand,
                _ => ws.MessageComposer.Attachments.PickAndSendFolderCommand,
            }).ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal(kind == "image" ? 1 : 0, picker.PickImagesCalls);
            Assert.Equal(0, picker.PickImageCalls);
            Assert.Equal(kind == "file" ? 1 : 0, picker.PickAttachmentFilesCalls);
            Assert.Equal(kind == "folder" ? 1 : 0, picker.PickFolderCalls);
            Assert.Empty(ws.MessageComposer.Attachments.PendingAttachments);
        }).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Pick_WhilePickerOpen_SecondExecuteDoesNotOpenAnother(bool image)
    {
        InMemoryFilePickerService picker = new() { Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) };
        await WithWorkspaceAsync(picker, async ws =>
        {
            IAsyncRelayCommand pick = image
                ? ws.MessageComposer.Attachments.PickAndSendImageCommand
                : ws.MessageComposer.Attachments.PickAndSendFileCommand;
            int Opened() => image ? picker.PickImagesCalls : picker.PickAttachmentFilesCalls;

            Task first = pick.ExecuteAsync(null);
            Assert.Equal(1, Opened());
            Assert.False(pick.CanExecute(null));

            Task second = pick.ExecuteAsync(null);
            Assert.Equal(1, Opened());

            picker.Gate.SetResult();
            await first.ConfigureAwait(true);
            await second.ConfigureAwait(true);
            Assert.True(pick.CanExecute(null));

            picker.Gate = null;
            await pick.ExecuteAsync(null).ConfigureAwait(true);
            Assert.Equal(2, Opened());
        }).ConfigureAwait(true);
    }
}

/// <summary>Headless view check: one click on the image button = one picker, across detach/re-attach and DataContext swaps.</summary>
[Collection("Headless")]
public sealed class ComposerFilePickerViewTests
{
    [Fact]
    public async Task ImageButton_OneClickOnePicker_AcrossReattachAndDataContextSwap()
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 13, 30, 0, TimeSpan.Zero));
                InMemoryFilePickerService picker = new();
                LocalizationService loc = new();
                AppShellView view = new();
                AppShellViewModel shell = ShowcaseShellFactory.Create(
                    new SynchronousUIDispatcher(), time, startInWorkspace: false, filePickerService: picker);
                await using (shell.ConfigureAwait(true))
                {
                    view.DataContext = shell;
                    Window window = HeadlessWindows.Track(new Window { Width = 1320, Height = 840, Content = view });
                    window.Show();
                    try
                    {
                        Pump(2);
                        shell.ChooseServer.EnterShowcaseCommand.Execute(null);
                        Pump(3);

                        ConversationListView list = view.GetVisualDescendants().OfType<ConversationListView>().First();
                        ListBox convListBox = list.GetVisualDescendants().OfType<ListBox>().First();
                        convListBox.SelectedIndex = 0;
                        Pump(2);

                        int Click()
                        {
                            Button button = view.GetVisualDescendants().OfType<Button>().First(b =>
                                b.IsVisible
                                && b.Command is IAsyncRelayCommand
                                && string.Equals(AutomationProperties_Name(b), loc.ComposerAttachImageTooltip, StringComparison.Ordinal));
                            button.Command!.Execute(null);
                            Pump(2);
                            return picker.PickImagesCalls;
                        }

                        Assert.Equal(1, Click());

                        window.Content = null;
                        Pump(2);
                        window.Content = view;
                        Pump(2);
                        Assert.Equal(2, Click());

                        view.DataContext = null;
                        Pump(2);
                        view.DataContext = shell;
                        Pump(2);
                        Assert.Equal(3, Click());
                        Assert.Equal(0, picker.PickImageCalls);
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            System.Threading.CancellationToken.None).ConfigureAwait(true);
    }

    private static string? AutomationProperties_Name(Control c) => Avalonia.Automation.AutomationProperties.GetName(c);

    // A render tick alone does not run the posted layout and binding jobs.
    private static void Pump(int frames)
    {
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(frames);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    }
}

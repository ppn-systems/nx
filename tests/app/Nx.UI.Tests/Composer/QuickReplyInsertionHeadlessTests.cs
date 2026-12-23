// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Views.Composer;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Composer;
using Xunit;

namespace Nx.UI.Tests.Composer;

/// <summary>A quick reply goes in where the agent is in the text box: at the caret or over the selection, and Undo takes it out.</summary>
[Collection("Headless")]
public sealed class QuickReplyInsertionHeadlessTests
{
    private static readonly QuickReplyTemplate s_reply = new("/xinchao", "Chào khách", "Chào {{contact.first_name}}, em là {{agent.name}}. ");

    [Theory]
    [InlineData(4, 4)]
    [InlineData(4, 8)]
    public Task AReply_GoesInAtTheCaretOrOverTheSelection_AndUndoTakesItOut(int start, int end)
        => RunAsync(host =>
        {
            TextBox input = Type(host, "Dạ, abcd xong", start, end);
            QuickReplyEntryViewModel entry = Show(host);
            FocusElsewhere(host);

            entry.InsertCommand.Execute(null);
            host.Pump();

            string inserted = "Chào Kiệt, em là " + host.Workspace.Account.DisplayName + ". ";
            string expected = "Dạ, abcd xong"[..start] + inserted + "Dạ, abcd xong"[end..];
            Assert.Equal(expected, input.Text);
            Assert.Equal(expected, host.Workspace.MessageComposer.ComposerText);
            Assert.Equal(start + inserted.Length, input.CaretIndex);
            Assert.True(input.IsFocused);

            input.Undo();
            host.Pump();
            Assert.Equal("Dạ, abcd xong", input.Text);
            return Task.CompletedTask;
        });

    [Fact]
    public Task AWordBeingComposed_IsNeitherLostNorDoubled()
        => RunAsync(host =>
        {
            TextBox input = Type(host, "xin ", 4, 4);
            input.FindDescendantOfType<TextPresenter>()!.PreeditText = "chào";
            host.Pump();

            Show(host, new QuickReplyTemplate("/a", "A", "!")).InsertCommand.Execute(null);
            host.Pump();

            Assert.Equal("xin chào!", input.Text);
            Assert.Equal(string.Empty, host.Workspace.MessageComposer.ComposerPreeditText);
            return Task.CompletedTask;
        });

    [Fact]
    public Task ATypedShortcut_IsWhatGetsReplaced()
        => RunAsync(host =>
        {
            TextBox input = Type(host, "/xin", 4, 4);

            Show(host, new QuickReplyTemplate("/xinchao", "Chào", "Chào bạn")).InsertCommand.Execute(null);
            host.Pump();

            Assert.Equal("Chào bạn", input.Text);
            Assert.Equal(8, input.CaretIndex);
            return Task.CompletedTask;
        });

    [Theory]
    [InlineData(0, 8)]
    [InlineData(30, 30)]
    public Task ACaretLeftInAnotherConversation_DoesNotTouchTheRestoredDraft(int start, int end)
        => RunAsync(async host =>
        {
            const string Draft = "Bản nháp của khách B đang viết dở";
            WorkspaceViewModel ws = host.Workspace;
            Guid a = ws.Room.ActiveRoomId;
            Guid b = ws.ConversationList.Conversations.First(c => c.RoomId != a).RoomId;
            await ws.SelectRoomAsync(b).ConfigureAwait(true);
            _ = Type(host, Draft, 0, 0);
            await ws.SelectRoomAsync(a).ConfigureAwait(true);
            host.Pump();
            _ = Type(host, "Em gửi anh bảng giá của tuần này ạ", start, end);
            FocusElsewhere(host);

            await ws.SelectRoomAsync(b).ConfigureAwait(true);
            host.Pump();
            Show(host, new QuickReplyTemplate("/a", "A", "[TRA LOI]")).InsertCommand.Execute(null);
            host.Pump();

            Assert.Equal(Draft + "[TRA LOI]", host.Find<TextBox>("ComposerInput").Text);
        });

    [Fact]
    public Task ASelectionLeftInOneReply_DoesNotTouchTheNextOneEdited()
        => RunAsync(host =>
        {
            QuickReplyLibraryViewModel library = host.Workspace.MessageComposer.QuickReplyLibrary;
            library.Rebuild([new QuickReplyTemplate("/a", "A", "Câu trả lời thứ nhất"), new QuickReplyTemplate("/b", "B", "Câu trả lời thứ hai, dài hơn")]);
            QuickReplyFlyoutView view = new() { DataContext = host.Workspace };
            Window window = HeadlessWindows.Track(new Window { Width = 400, Height = 700, Content = view });
            window.Show();
            try
            {
                library.QuickReplyEntries[0].EditCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                TextBox box = view.GetVisualDescendants().OfType<TextBox>().First(static b => b.Name == "QuickReplyContentBox");
                _ = box.Focus();
                box.CaretIndex = 8;
                box.SelectionStart = 0;
                box.SelectionEnd = 8;

                library.QuickReplyEntries[1].EditCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                view.GetVisualDescendants().OfType<Button>().First(static b => b.Tag is string)
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();

                Assert.Equal("Câu trả lời thứ hai, dài hơn{{contact.name}}", library.QuickReplyContentInput);
            }
            finally
            {
                window.Close();
            }

            return Task.CompletedTask;
        });

    [Fact]
    public Task TheEditor_InsertsAPlaceholderAtItsCaret()
        => RunAsync(host =>
        {
            QuickReplyLibraryViewModel library = host.Workspace.MessageComposer.QuickReplyLibrary;
            library.OpenNewQuickReplyEditorCommand.Execute(null);
            library.QuickReplyContentInput = "Chào !";
            QuickReplyFlyoutView view = new() { DataContext = host.Workspace };
            Window window = HeadlessWindows.Track(new Window { Width = 400, Height = 700, Content = view });
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                TextBox box = view.GetVisualDescendants().OfType<TextBox>().First(static b => b.Name == "QuickReplyContentBox");
                _ = box.Focus();
                box.CaretIndex = 5;
                box.SelectionStart = 5;
                box.SelectionEnd = 5;
                Button[] buttons = [.. view.GetVisualDescendants().OfType<Button>().Where(static b => b.Tag is string)];
                Assert.Equal(Nx.UI.Core.Text.QuickReplyPlaceholders.All, buttons.Select(static b => (string)b.Tag!));

                buttons[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();

                Assert.Equal("Chào {{contact.name}}!", library.QuickReplyContentInput);
                Assert.Equal(21, box.CaretIndex);
            }
            finally
            {
                window.Close();
            }

            return Task.CompletedTask;
        });

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task Pictures_ShowTheListTheEditorAndTheStoppedSend(bool phone, bool dark)
        => RunAsync(
            async host =>
            {
                string name = (phone ? "phone" : "desktop") + (dark ? "-dark" : "-light");
                WorkspaceViewModel ws = host.Workspace;
                ws.Navigation.IsCompactLayout = phone;
                ws.MessageComposer.ComposerText = "Chào {{contact.name}}, em gửi bảng giá ạ.";
                await ws.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);
                Assert.True(ws.MessageComposer.HasPlaceholderNotice);
                ws.MessageComposer.QuickReplyLibrary.Rebuild([s_reply, new QuickReplyTemplate("/gio", "Giờ làm việc", "{{account.name}} làm việc từ 8 giờ ạ.")]);
                Save(host.Window, dark, "stopped-" + name);

                if (phone)
                {
                    ws.MessageComposer.Panels.IsMobileQuickRepliesOpen = true;
                    Save(host.Window, dark, "drawer-" + name);
                }

                foreach ((string picture, bool editor) in new[] { ("list-", false), ("editor-", true) })
                {
                    if (editor)
                    {
                        ws.MessageComposer.QuickReplyLibrary.OpenNewQuickReplyEditorCommand.Execute(null);
                    }

                    Window window = HeadlessWindows.Track(new Window { Width = phone ? 390 : 420, Height = editor ? 640 : 340, Content = new QuickReplyFlyoutView { DataContext = ws } });
                    window.Show();
                    Save(window, dark, picture + name);
                    window.Close();
                }
            },
            width: phone ? 390 : 900);

    private static QuickReplyEntryViewModel Show(ConversationViewHost host, QuickReplyTemplate? reply = null)
    {
        host.Workspace.MessageComposer.QuickReplyLibrary.Rebuild([reply ?? s_reply]);
        return Assert.Single(host.Workspace.MessageComposer.QuickReplyLibrary.QuickReplyEntries);
    }

    private static TextBox Type(ConversationViewHost host, string text, int start, int end)
    {
        TextBox input = host.Find<TextBox>("ComposerInput");
        _ = input.Focus();
        input.Text = text;
        host.Pump();
        input.CaretIndex = end;
        input.SelectionStart = start;
        input.SelectionEnd = end;
        host.Pump();
        return input;
    }

    // As a click on a reply does: the text box loses focus and must keep its caret and selection.
    private static void FocusElsewhere(ConversationViewHost host)
    {
        Button button = host.View.GetVisualDescendants().OfType<Button>().First(static b => b.IsEffectivelyVisible && b.IsEffectivelyEnabled && b.Focusable);
        _ = button.Focus();
        host.Pump();
        Assert.False(host.Find<TextBox>("ComposerInput").IsFocused);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Reliability",
        "CA2000:Dispose objects before losing scope",
        Justification = "The host disposes the view model, which owns the session.")]
    private static async Task RunAsync(Func<ConversationViewHost, Task> body, int width = 900)
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));
        ShowcaseWorkspaceSession session = new(time);
        WorkspaceViewModel ws = new(session, new SynchronousUIDispatcher(), new LocalizationService(), new InMemoryFilePickerService(), time);
        await ws.InitializeAsync().ConfigureAwait(true);
        await ws.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
        await ws.SelectRoomAsync(ws.ConversationList.Conversations.First(static c => c.ChannelBadgeText == "M").RoomId).ConfigureAwait(true);
        await ConversationViewHost.RunAsync(ws, body, width).ConfigureAwait(true);
    }

    // Writes the frame for the pull request's pictures when a folder is named; a normal run writes nothing.
    private static void Save(Window window, bool dark, string name)
    {
        string? folder = Environment.GetEnvironmentVariable("NX_TEST_PICTURES");
        if (string.IsNullOrEmpty(folder))
        {
            return;
        }

        if (window.Resources.MergedDictionaries.Count == 0)
        {
            foreach (string dictionary in (string[])["ThemeResources", "Icons"])
            {
                Uri source = new($"avares://Nx.UI.Components/Themes/{dictionary}.axaml");
                window.Resources.MergedDictionaries.Add(new ResourceInclude(source) { Source = source });
            }

            // The app merges these before any view is built; build this one again so it is drawn as there.
            window.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
            object? content = window.Content;
            window.Content = null;
            Dispatcher.UIThread.RunJobs();
            window.Content = content;
        }

        window.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
        for (int i = 0; i < 8; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        }

        using WriteableBitmap? frame = window.CaptureRenderedFrame();
        frame?.Save(Path.Combine(folder, name + ".png"), new PngBitmapEncoderOptions());
    }
}

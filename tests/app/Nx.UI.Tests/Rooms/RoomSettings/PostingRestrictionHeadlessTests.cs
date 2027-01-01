// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Nx.UI.Components.Views.Composer;
using Nx.UI.Core.Platform;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Scenes;
using Xunit;

namespace Nx.UI.Tests.Rooms.RoomSettings;

/// <summary>The line shown in the composer's place, on the conversation view in both widths.</summary>
[Collection("Headless")]
public sealed class PostingRestrictionHeadlessTests
{
    [Theory]
    [InlineData(AppLocale.Vietnamese, 900, false, "Chỉ quản trị viên của nhóm mới gửi được tin nhắn.")]
    [InlineData(AppLocale.Vietnamese, 390, true, "Chỉ quản trị viên của nhóm mới gửi được tin nhắn.")]
    [InlineData(AppLocale.English, 900, false, "Only the group's administrators can send messages.")]
    [InlineData(AppLocale.English, 390, true, "Only the group's administrators can send messages.")]
    public async Task RestrictedRoom_ShowsTheLineInTheComposersPlace(AppLocale locale, int width, bool compact, string line)
    {
        PostingRestrictionScene scene = await PostingRestrictionScene.CreateAsync(maySend: false, locale).ConfigureAwait(true);
        scene.Vm.Navigation.IsCompactLayout = compact;

        await ConversationViewHost.RunAsync(
            scene.Vm,
            host =>
            {
                Border notice = host.Find<Border>("PostingRestrictedNotice");
                TextBlock text = Assert.IsType<TextBlock>(notice.Child);
                Assert.True(text.IsEffectivelyVisible);
                Assert.Equal(line, text.Text);
                Assert.Equal(line, AutomationProperties.GetName(text));
                Assert.InRange(notice.Bounds.Width, 1, width);
                Assert.DoesNotContain(
                    host.View.GetVisualDescendants().OfType<TextBox>(),
                    static box => box.Name == "ComposerInput" && box.IsEffectivelyVisible);
                Save(host, $"posting-{locale}-{width}.png");

                scene.Push(PostingRestrictionScene.Room(PostingRestrictionScene.RoomId, maySend: true));
                host.Pump();

                Assert.False(notice.IsEffectivelyVisible);
                Assert.True(host.Find<TextBox>("ComposerInput").IsEffectivelyVisible);
                return Task.CompletedTask;
            },
            width).ConfigureAwait(true);
    }

    [Fact]
    public async Task ReplyButton_GoesAndComesBack()
    {
        PostingRestrictionScene scene = await PostingRestrictionScene.CreateAsync().ConfigureAwait(true);

        await ConversationViewHost.RunAsync(scene.Vm, host =>
        {
            Button Reply()
            {
                RowPointer.OverEveryRow(host.Window, host.View);
                return host.View.GetVisualDescendants().OfType<Button>()
                    .Single(b => ReferenceEquals(b.Command, scene.Row().ReplyCommand));
            }

            Assert.True(Reply().IsVisible);

            scene.Push(PostingRestrictionScene.Room(PostingRestrictionScene.RoomId, maySend: false));
            host.Pump();
            Assert.False(Reply().IsVisible);

            scene.Push(PostingRestrictionScene.Room(PostingRestrictionScene.RoomId, maySend: true));
            host.Pump();
            Assert.True(Reply().IsVisible);
            return Task.CompletedTask;
        }).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ToolbarFlyouts_Close_WhenTheComposerGoes(bool byOpeningARestrictedRoom)
    {
        PostingRestrictionScene scene = await PostingRestrictionScene.CreateAsync().ConfigureAwait(true);

        await ConversationViewHost.RunAsync(scene.Vm, async host =>
        {
            Button[] owners = [.. host.View.GetVisualDescendants().OfType<ComposerToolbarView>().Single()
                .GetLogicalDescendants().OfType<Button>().Where(static b => b.Flyout is not null)];
            Assert.Equal(5, owners.Length);
            foreach (Button owner in owners)
            {
                owner.Flyout!.ShowAt(owner);
                host.Pump();
                Assert.True(owner.Flyout.IsOpen);

                if (byOpeningARestrictedRoom)
                {
                    scene.Push(PostingRestrictionScene.Room(PostingRestrictionScene.OtherRoomId, maySend: false));
                    await scene.Vm.SelectRoomAsync(PostingRestrictionScene.OtherRoomId).ConfigureAwait(true);
                }
                else
                {
                    scene.Push(PostingRestrictionScene.Room(PostingRestrictionScene.RoomId, maySend: false));
                }

                host.Pump();
                Assert.False(owner.Flyout.IsOpen);

                scene.Push(PostingRestrictionScene.Room(PostingRestrictionScene.RoomId, maySend: true));
                await scene.Vm.SelectRoomAsync(PostingRestrictionScene.RoomId).ConfigureAwait(true);
                host.Pump();
            }
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task WordBeingComposedInTheEditDialog_IsKept()
    {
        PostingRestrictionScene scene = await PostingRestrictionScene.CreateAsync().ConfigureAwait(true);

        await ConversationViewHost.RunAsync(scene.Vm, host =>
        {
            scene.Row().EditMessageCommand!.Execute(null);
            host.Pump();
            TextBox input = host.Find<TextBox>("EditDraftInput");
            _ = input.Focus();
            input.Text = "xin ";
            input.CaretIndex = 4;
            input.FindDescendantOfType<TextPresenter>()!.PreeditText = "chào";
            host.Pump();

            scene.Push(PostingRestrictionScene.Room(PostingRestrictionScene.RoomId, maySend: false));
            host.Pump();
            scene.Push(PostingRestrictionScene.Room(PostingRestrictionScene.RoomId, maySend: true));
            scene.Row().EditMessageCommand!.Execute(null);

            Assert.Equal("xin chào", scene.Vm.MessageTimeline.MessageActions.EditDraft);
            return Task.CompletedTask;
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task WordBeingComposed_IsKept_WhenTheRightIsTakenAway()
    {
        PostingRestrictionScene scene = await PostingRestrictionScene.CreateAsync().ConfigureAwait(true);

        await ConversationViewHost.RunAsync(scene.Vm, host =>
        {
            TextBox input = host.Find<TextBox>("ComposerInput");
            _ = input.Focus();
            input.Text = "xin ";
            input.CaretIndex = 4;
            input.FindDescendantOfType<TextPresenter>()!.PreeditText = "chào";
            host.Pump();

            scene.Push(PostingRestrictionScene.Room(PostingRestrictionScene.RoomId, maySend: false));
            host.Pump();

            Assert.Equal("xin chào", scene.Vm.MessageComposer.ComposerText);
            Assert.Equal(string.Empty, scene.Vm.MessageComposer.ComposerPreeditText);
            Assert.False(input.IsEffectivelyVisible);
            return Task.CompletedTask;
        }).ConfigureAwait(true);
    }

    // Writes the frame for the pull request's pictures when a folder is named; a normal run writes nothing.
    private static void Save(ConversationViewHost host, string fileName)
    {
        string? folder = Environment.GetEnvironmentVariable("NX_TEST_PICTURES");
        if (string.IsNullOrEmpty(folder))
        {
            return;
        }

        // The app merges these on its top-level view, which the bare conversation view does not have.
        foreach (string name in (string[])["ThemeResources", "Icons"])
        {
            Uri source = new($"avares://Nx.UI.Components/Themes/{name}.axaml");
            host.Window.Resources.MergedDictionaries.Add(new ResourceInclude(source) { Source = source });
        }

        host.Pump();
        using WriteableBitmap? frame = host.Window.CaptureRenderedFrame();
        frame?.Save(Path.Combine(folder, fileName), new PngBitmapEncoderOptions());
    }
}

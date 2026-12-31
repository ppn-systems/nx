// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Nx.UI.Components.Views.Timeline.Rows;
using Nx.UI.Core.Messages;
using Nx.UI.Tests.Fixtures.Scenes;
using Xunit;

namespace Nx.UI.Tests.Timeline.Attachments;

/// <summary>Pictures and files in a conversation on a phone, and the same ones on a desktop.</summary>
[Collection("Headless")]
public sealed class PhonePhotoHeadlessTests
{
    /// <summary>How the picture of a message ends up.</summary>
    public enum Arrival
    {
        /// <summary>Its bytes are a picture.</summary>
        Shown,

        /// <summary>The download brings nothing.</summary>
        Failed,

        /// <summary>The bytes are not a picture.</summary>
        Undecodable,
    }

    [Theory]
    [InlineData(320)]
    [InlineData(360)]
    [InlineData(390)]
    public async Task OnAPhone_AShownPicture_HasTheTimeOnIt_AndNoFileCard(int width)
    {
        await ConversationViewHost.RunAsync(() => OpenAsync(Arrival.Shown, compact: true), host =>
        {
            PhoneRoom.AddTheme(host.Window);
            host.Pump();
            Control[] rows = Rows(host);
            Assert.Equal(2, rows.Length);
            foreach (Control row in rows)
            {
                Assert.False(InfoRow(row).IsEffectivelyVisible);
                Border time = TimeLine(row);
                TextBlock text = time.GetVisualDescendants().OfType<TextBlock>().Last(static t => t.IsEffectivelyVisible);
                Assert.True(text.FontSize >= 12, $"The time is {text.FontSize}");
                Assert.NotNull(time.Background);
                Button picture = row.GetVisualDescendants().OfType<Button>()
                    .Single(static b => b.IsEffectivelyVisible && b.GetVisualDescendants().Any(static v => v.GetType().Name == "ThumbnailImage"));
                Rect on = new(picture.TranslatePoint(default, row)!.Value, picture.Bounds.Size);
                Rect pill = new(time.TranslatePoint(default, row)!.Value, time.Bounds.Size);
                Assert.True(on.Contains(pill), $"The time {pill} is not on the picture {on}");
            }

            return Task.CompletedTask;
        }, width).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(Arrival.Failed)]
    [InlineData(Arrival.Undecodable)]
    public async Task OnAPhone_APictureThatDoesNotShow_KeepsItsFileCard(Arrival arrival)
    {
        await ConversationViewHost.RunAsync(() => OpenAsync(arrival, compact: true), async host =>
        {
            PhoneRoom.AddTheme(host.Window);
            // A picture that is not one is found out where it is decoded, off this thread.
            for (int i = 0; i < 200 && !Rows(host).All(static r => InfoRow(r).IsEffectivelyVisible); i++)
            {
                await Task.Delay(10).ConfigureAwait(true);
                host.Pump();
            }

            Assert.All(Rows(host), static row =>
            {
                Assert.True(InfoRow(row).IsEffectivelyVisible);
                Assert.Null(TimeLine(row).Background);
            });
        }, width: 360).ConfigureAwait(true);
    }

    [Theory]
    [InlineData("prose")]
    [InlineData("file")]
    [InlineData("failed picture")]
    public async Task OnAPhone_WhatIsNotAShownPicture_KeepsRoomForTheTime(string kind)
    {
        await ConversationViewHost.RunAsync(
            () => kind == "failed picture" ? OpenAsync(Arrival.Failed, compact: true) : PhoneRoom.OpenAsync(PhoneRoom.Messages(kind)),
            host =>
            {
                PhoneRoom.AddTheme(host.Window);
                host.Pump();
                Assert.All(Rows(host), row =>
                {
                    Border time = TimeLine(row);
                    BubblePanel panel = (BubblePanel)time.GetVisualParent()!;
                    Assert.False(BubblePanel.GetOnPicture(time));
                    Assert.True(time.Bounds.Bottom <= panel.Bounds.Height + 0.5, $"The time ends at {time.Bounds.Bottom} of {panel.Bounds.Height}");
                    // A text may share its last line with the time; a card never does.
                    if (kind != "prose")
                    {
                        Control card = panel.Children.Last(c => c.IsVisible && c != time);
                        Assert.True(time.Bounds.Top >= card.Bounds.Bottom, $"The time {time.Bounds} lies on {card.Bounds}");
                    }
                });
                return Task.CompletedTask;
            },
            width: 360).ConfigureAwait(true);
    }

    [Fact]
    public async Task OnADesktop_AShownPicture_KeepsItsFileCard_AndTheTimeBelow()
    {
        await ConversationViewHost.RunAsync(() => OpenAsync(Arrival.Shown, compact: false), host =>
        {
            PhoneRoom.AddTheme(host.Window);
            host.Pump();
            Assert.All(Rows(host), static row =>
            {
                Assert.True(InfoRow(row).IsEffectivelyVisible);
                Border time = TimeLine(row);
                Assert.Null(time.Background);
                Assert.True(
                    time.TranslatePoint(default, row)!.Value.Y >= InfoRow(row).TranslatePoint(new Point(0, InfoRow(row).Bounds.Height), row)!.Value.Y);
                Assert.Equal(10.5, time.GetVisualDescendants().OfType<TextBlock>().Last().FontSize);
            });
            return Task.CompletedTask;
        }, width: 1366).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(320, true)]
    [InlineData(390, true)]
    [InlineData(1366, false)]
    public async Task AFile_HasTargetsAndANameForAPhone_AndStaysAsItWasOnADesktop(int width, bool compact)
    {
        await ConversationViewHost.RunAsync(() => PhoneRoom.OpenAsync(PhoneRoom.Messages("file"), compact: compact), host =>
        {
            PhoneRoom.AddTheme(host.Window);
            host.Pump();
            foreach (Control row in Rows(host))
            {
                TextBlock name = row.GetVisualDescendants().OfType<TextBlock>().Single(static t => t.Name == "AttachmentFileNameText");
                Assert.Equal(compact ? 15 : 13.5, name.FontSize);
                Button[] actions = [.. row.GetVisualDescendants().OfType<Button>()
                    .Where(static b => b.Classes.Contains("attachment-action") && b.IsEffectivelyVisible)];
                Assert.NotEmpty(actions);
                Assert.All(actions, b => Assert.Equal(compact, b.Bounds.Width >= 44 && b.Bounds.Height >= 44));
                // Only the server has the file, as with every file: a phone leaves that unsaid.
                Assert.All(
                    row.GetVisualDescendants().OfType<Control>().Where(static c => c.Classes.Contains("storage-state")),
                    c => Assert.Equal(!compact, c.IsEffectivelyVisible));
            }

            return Task.CompletedTask;
        }, width).ConfigureAwait(true);
    }

    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The view host disposes the view model.")]
    private static Task<ViewModels.Workspace.WorkspaceViewModel> OpenAsync(Arrival arrival, bool compact)
    {
        // The size the server gave is what a picture is laid out by before its bytes arrive.
        List<ChatMessageItem> messages = [.. PhoneRoom.Messages("picture")
            .Select(static m => m with { Attachment = m.Attachment! with { ImageWidth = 1200, ImageHeight = 700 } })];
        return arrival switch
        {
            Arrival.Failed => PhoneRoom.OpenAsync(messages, compact, download: Task.FromResult<byte[]?>(null)),
            Arrival.Undecodable => PhoneRoom.OpenAsync(messages, compact, download: Task.FromResult<byte[]?>(Encoding.UTF8.GetBytes("not a picture"))),
            Arrival.Shown or _ => PhoneRoom.OpenAsync(messages, compact),
        };
    }

    private static Control[] Rows(ConversationViewHost host)
        => [.. host.View.GetVisualDescendants().OfType<Border>()
            .Where(static b => b is IncomingMessageRow or OutgoingMessageRow && b.DataContext is ViewModels.Workspace.Timeline.Rows.MessageEntryViewModel)];

    private static Grid InfoRow(Control row)
        => row.GetVisualDescendants().OfType<Grid>().Single(static g => g.Name == "AttachmentInfoRow");

    private static Border TimeLine(Control row)
        => row.GetVisualDescendants().OfType<Border>().Single(static b => b.Classes.Contains("msg-meta-box"));
}

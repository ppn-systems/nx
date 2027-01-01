// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NSubstitute;
using Nx.UI.Components.Controls;
using Nx.UI.Components.Media;
using Nx.UI.Components.Views.Timeline.Rows;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Scenes;
using Nx.UI.ViewModels.Workspace.Timeline;
using Nx.UI.ViewModels.Workspace.Timeline.Abstractions;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Timeline.Rows;

/// <summary>The picture beside a row of somebody else's message: built once, decoded off the UI thread.</summary>
[Collection("Headless")]
public sealed class SenderPictureHeadlessTests
{
    [Fact]
    public Task AnIncomingRow_HasOnePicture_AndFollowsItsSenderAndItsAction()
        => RunAsync(() =>
        {
            IncomingMessageRow row = new() { DataContext = Entry("An", SenderTarget.Member) };
            Window window = Show(row);

            (string Name, bool Button)[] expected = [("An", true), ("Bình", false), ("Chi", true), ("Dũng", false)];
            foreach ((string name, bool button) in expected)
            {
                row.DataContext = Entry(name, button ? SenderTarget.Member : SenderTarget.None);
                Dispatcher.UIThread.RunJobs();

                SenderAvatarView picture = Assert.Single(row.GetVisualDescendants().OfType<SenderAvatarView>());
                Assert.True(picture.IsEffectivelyVisible);
                Assert.Equal(name[..1], Badge(picture).Initials);
                Button? opener = picture.FindAncestorOfType<Button>();
                Assert.Equal(button, opener is not null);
                if (button)
                {
                    Assert.Same(((MessageEntryViewModel)row.DataContext!).OpenSenderProfileCommand, opener!.Command);
                }
                else
                {
                    Assert.Equal(name, AutomationProperties.GetName(picture));
                    Assert.DoesNotContain(
                        picture.GetSelfAndVisualDescendants().OfType<InputElement>(),
                        static element => element.Focusable);
                }
            }

            window.Close();
            return Task.CompletedTask;
        });

    [Fact]
    public Task TheSendersPicture_IsDecodedOffTheUIThread_AtTheShownSize()
        => RunAsync(async () =>
        {
            (SenderAvatarView view, AvatarBadgeControl badge) = Picture();
            ConcurrentQueue<(bool OnUI, int? Width)> decodes = new();
            Dispatcher ui = Dispatcher.UIThread;
            badge.Codec = (_, width) =>
            {
                decodes.Enqueue((ui.CheckAccess(), width));
                return Bitmap();
            };
            Window window = Show(view);

            view.DataContext = Entry("An", SenderTarget.Member, Png(200, 200));
            await PictureScene.UntilAsync(() => Pumped(badge.HasAvatarImage)).ConfigureAwait(true);

            (bool onUI, int? width) = Assert.Single(decodes);
            Assert.False(onUI);
            Assert.Equal(34, width);
            window.Close();
        });

    [Fact]
    public async Task RowsThatMissThePictureTogether_DecodeItOnce()
    {
        using ManualResetEventSlim held = new();
        await RunAsync(async () =>
        {
            (SenderAvatarView first, AvatarBadgeControl one) = Picture();
            (SenderAvatarView second, AvatarBadgeControl other) = Picture();
            int calls = 0;
            one.Codec = other.Codec = (_, _) =>
            {
                _ = Interlocked.Increment(ref calls);
                _ = held.Wait(TimeSpan.FromSeconds(30));
                return Bitmap();
            };
            Window window = Show(new StackPanel { Children = { first, second } });
            byte[] picture = Png(200, 200);

            first.DataContext = Entry("An", SenderTarget.Member, picture);
            second.DataContext = Entry("An", SenderTarget.Member, picture);
            held.Set();
            await PictureScene.UntilAsync(() => Pumped(one.HasAvatarImage && other.HasAvatarImage)).ConfigureAwait(true);

            Assert.Equal(1, calls);
            Assert.Same(one.AvatarBitmap, other.AvatarBitmap);
            window.Close();
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task ASenderChangedWhileDecoding_NeverShowsTheFormerPicture()
    {
        using ManualResetEventSlim first = new();
        using ManualResetEventSlim second = new();
        await RunAsync(async () =>
        {
            (SenderAvatarView view, AvatarBadgeControl badge) = Picture();
            WriteableBitmap[] pictures = [Bitmap(), Bitmap(), Bitmap()];
            int calls = 0;
            badge.Codec = (_, _) =>
            {
                int call = Interlocked.Increment(ref calls) - 1;
                _ = call switch { 1 => first.Wait(TimeSpan.FromSeconds(30)), 2 => second.Wait(TimeSpan.FromSeconds(30)), _ => true };
                return pictures[call];
            };
            Window window = Show(view);
            view.DataContext = Entry("An", SenderTarget.Member, Png(200, 200));
            await PictureScene.UntilAsync(() => Pumped(badge.AvatarBitmap == pictures[0])).ConfigureAwait(true);

            // Initials in the very step that changes the sender: not one frame of the former picture.
            view.DataContext = Entry("Bình", SenderTarget.Member, Png(200, 200));
            Assert.Null(badge.AvatarBitmap);
            await PictureScene.UntilAsync(() => Volatile.Read(ref calls) == 2).ConfigureAwait(true);
            view.DataContext = Entry("Chi", SenderTarget.Member, Png(200, 200));
            await PictureScene.UntilAsync(() => Volatile.Read(ref calls) == 3).ConfigureAwait(true);

            // The decode of somebody who has gone ends late.
            first.Set();
            await Task.Delay(200).ConfigureAwait(true);
            Dispatcher.UIThread.RunJobs();
            Assert.Null(badge.AvatarBitmap);

            second.Set();
            await PictureScene.UntilAsync(() => Pumped(badge.AvatarBitmap == pictures[2])).ConfigureAwait(true);
            window.Close();
        }).ConfigureAwait(true);
    }

    private static bool Pumped(bool condition)
    {
        Dispatcher.UIThread.RunJobs();
        return condition;
    }

    private static Task RunAsync(Func<Task> body)
        => SharedHeadlessSession.Instance.Dispatch(async () =>
        {
            ThumbnailCache.Shared.Clear();
            await body().ConfigureAwait(true);
            return true;
        }, CancellationToken.None);

    private static (SenderAvatarView View, AvatarBadgeControl Badge) Picture()
    {
        SenderAvatarView view = new();
        return (view, Badge(view));
    }

    private static AvatarBadgeControl Badge(SenderAvatarView picture) => Assert.IsType<AvatarBadgeControl>(picture.Content);

    private static Window Show(Control content)
    {
        Window window = HeadlessWindows.Track(new Window { Width = 600, Height = 400, Content = content });
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static MessageEntryViewModel Entry(string name, SenderTarget target, byte[]? picture = null)
    {
        ChatMessageItem message = new()
        {
            MessageId = Guid.CreateVersion7(),
            RoomId = Guid.CreateVersion7(),
            RoomSeq = 1,
            SenderId = Guid.CreateVersion7(),
            SenderName = name,
            Body = "xin chào",
        };
        MessageRowModel model = new(
            message,
            new MessageHeader(name[..1], ShowSenderHeader: true, ShowAvatar: true, ShowAvatarSpacer: false, ShowAdminKeyBadge: false, picture, Target: target),
            Quote: null,
            new MessageDelivery(DeliveryTickKind.None, string.Empty, HasBottomPill: false, string.Empty),
            new MessageContent(message.Body, IsPlaceholder: false, [], IsStarred: false, ShowTimestamp: true),
            new MessageRowRights(message.RoomId, false, false, false, false, false, false, null, true),
            TimelineLabels.Create(new LocalizationService()));
        IMessageRowActions actions = Substitute.For<IMessageRowActions>();
        _ = actions.CanOpenSenderProfile.Returns(true);
        return new MessageEntryViewModel(model, null, actions);
    }

    private static WriteableBitmap Bitmap()
        => new(new PixelSize(2, 2), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);

    private static byte[] Png(int width, int height)
    {
        using WriteableBitmap bitmap = new(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using MemoryStream stream = new();
        bitmap.Save(stream, new PngBitmapEncoderOptions());
        return stream.ToArray();
    }
}

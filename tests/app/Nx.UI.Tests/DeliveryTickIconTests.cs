// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NSubstitute;
using Nx.UI.Components.Controls;
using Nx.UI.Components.Views;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Timeline;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests;

/// <summary>Pins the vector delivery ticks: shared check geometry, state mapping, and the shared tick control.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources; the view model is disposed by the caller.")]
[Collection("Headless")]
public sealed class DeliveryTickIconTests
{
    [Fact]
    public async Task DeliveredAndSentIcons_ShareCheckGeometry()
    {
        string icons = await File.ReadAllTextAsync(Path.Combine(FindRepositoryRoot(), "ui", "Nx.UI.Components", "Themes", "Icons.axaml")).ConfigureAwait(true);
        string sentData = IconData(icons, "Nx.Icon.DeliverySent");
        string doubleData = IconData(icons, "Nx.Icon.DeliveryDouble");
        Assert.Equal(1, CountFigures(sentData));
        Assert.Equal(2, CountFigures(doubleData));
        string[] figures = [.. doubleData.Split('M', StringSplitOptions.RemoveEmptyEntries).Select(f => "M" + f)];
        Assert.Equal(2, figures.Length);

        HeadlessUnitTestSession headless = SharedHeadlessSession.Instance;
        _ = await headless.Dispatch(
            () =>
            {
                Rect sent = Geometry.Parse(sentData).Bounds;
                Rect doubled = Geometry.Parse(doubleData).Bounds;
                Assert.Equal(sent.Height, doubled.Height, 3);
                Assert.True(doubled.Width > sent.Width);
                foreach (string figure in figures)
                {
                    Rect single = Geometry.Parse(figure).Bounds;
                    Assert.Equal(sent.Width, single.Width, 3);
                    Assert.Equal(sent.Height, single.Height, 3);
                }

                return Task.CompletedTask;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    [Fact]
    public async Task Projector_MapsStatesToTickKinds()
    {
        await WithEntriesAsync(
            [Message(1, true, MessageDeliveryState.Seen)],
            entries =>
            {
                MessageEntryViewModel seen = Assert.Single(entries);
                Assert.Equal(DeliveryTickKind.Delivered, seen.DeliveryTick);
                Assert.Equal(DeliveryTickKind.Delivered, seen.BottomDeliveryTick);
                Assert.True(seen.HasBottomDeliveryPill);
                Assert.Equal(new LocalizationService().DeliveryPillSeenLabel, seen.BottomDeliveryPillText);
            }).ConfigureAwait(true);

        await WithEntriesAsync(
            [Message(1, true, MessageDeliveryState.Sent)],
            entries =>
            {
                MessageEntryViewModel sent = Assert.Single(entries);
                Assert.Equal(DeliveryTickKind.Sent, sent.DeliveryTick);
                Assert.DoesNotContain('\u2713', sent.BottomDeliveryPillText);
            }).ConfigureAwait(true);

        await WithEntriesAsync(
            [Message(1, true, MessageDeliveryState.Failed)],
            entries =>
            {
                MessageEntryViewModel failed = Assert.Single(entries);
                Assert.Equal(DeliveryTickKind.Alert, failed.DeliveryTick);
                Assert.False(failed.BottomDeliveryPillText.StartsWith('!'));
            }).ConfigureAwait(true);

        await WithEntriesAsync(
            [Message(1, false, MessageDeliveryState.Sent)],
            entries =>
            {
                MessageEntryViewModel other = Assert.Single(entries);
                Assert.Equal(DeliveryTickKind.None, other.DeliveryTick);
                Assert.Equal(DeliveryTickKind.None, other.BottomDeliveryTick);
            }).ConfigureAwait(true);
    }

    [Fact]
    public async Task TimelineView_UsesSharedTickControlForPillAndFooter()
    {
        HeadlessUnitTestSession headless = SharedHeadlessSession.Instance;
        (int Ticks, int GlyphBlocks) = await headless.Dispatch(
            async () =>
            {
                IWorkspaceSession session = Session([Message(1, true, MessageDeliveryState.Seen)]);
                WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
                await using (vm.ConfigureAwait(true))
                {
                    ConversationTimelineView view = new() { DataContext = vm };
                    Window window = HeadlessWindows.Track(new Window
                    {
                        Width = 900,
                        Height = 700,
                        Content = view,
                        RequestedThemeVariant = ThemeVariant.Light,
                    });
                    window.Show();
                    Dispatcher.UIThread.RunJobs();
                    int ticks = view.GetVisualDescendants().OfType<DeliveryTickIconControl>().Count(c => c.Kind == DeliveryTickKind.Delivered);
                    int glyphs = view.GetVisualDescendants().OfType<TextBlock>().Count(t => t.Text is "\u2713" or "\u2713\u2713");
                    return (ticks, glyphs);
                }
            },
            CancellationToken.None).ConfigureAwait(true);

        Assert.True(Ticks >= 2, "Both the footer and the delivery pill render the shared tick control.");
        Assert.Equal(0, GlyphBlocks);
    }

    private static string IconData(string icons, string key)
    {
        string open = "x:Key=\"" + key + "\">";
        int start = icons.IndexOf(open, StringComparison.Ordinal);
        Assert.True(start >= 0, key + " must be defined.");
        start += open.Length;
        return icons[start..icons.IndexOf("</StreamGeometry>", start, StringComparison.Ordinal)];
    }

    private static int CountFigures(string data) => data.Count(c => c is 'z' or 'Z');

    private static string FindRepositoryRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Nx.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    private static ChatMessageItem Message(int seq, bool mine, MessageDeliveryState state)
        => new()
        {
            MessageId = Guid.Parse("01930000-0000-7000-8000-00000000e5" + seq.ToString("00", System.Globalization.CultureInfo.InvariantCulture)),
            RoomId = ChannelVmFixture.Room,
            RoomSeq = seq,
            SenderId = mine ? ChannelSessionFixture.Me : ChannelVmFixture.Contact,
            SenderName = mine ? "Tôi" : "Lan",
            IsMine = mine,
            Body = "xin chào",
            DeliveryState = state,
            CreatedAtUtc = new DateTimeOffset(2026, 12, 18, 13, 0, 0, TimeSpan.Zero),
        };

    private static IWorkspaceSession Session(IReadOnlyList<ChatMessageItem> messages)
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.Create(OmnichannelPermissions.Handle));
        _ = session.LoadCachedMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(messages));
        _ = session.LoadMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(messages));
        return session;
    }

    private static async Task WithEntriesAsync(IReadOnlyList<ChatMessageItem> messages, Action<List<MessageEntryViewModel>> assert)
    {
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(Session(messages), new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            assert([.. vm.TimelineEntries.OfType<MessageEntryViewModel>()]);
        }
    }
}

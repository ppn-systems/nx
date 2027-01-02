// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Nx.Contracts.Chat.Messages;
using Nx.UI.Components.Views.Timeline;
using Nx.UI.Components.Views.Timeline.Rows;
using Nx.UI.Core.Messages;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Timeline;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Performance;

/// <summary>
/// What a message row costs: one new row, the first fill of a room of 500 mixed messages and a scroll through all of
/// it. A measurement tool and not a test: it asserts nothing, so no change of the product can make it fail. It does its
/// work only when NX_TEST_MEASURE names a file, and appends its numbers to that file.
/// </summary>
[Collection("Headless")]
public sealed class MessageRowTimingTests
{
    private const int Messages = 500;
    private const double Step = 120;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MessageRows(bool compact)
    {
        string? file = Environment.GetEnvironmentVariable("NX_TEST_MEASURE");
        if (string.IsNullOrEmpty(file))
        {
            return;
        }

        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                WorkspaceViewModel workspace = await PhoneRoom.OpenAsync(Room(), compact).ConfigureAwait(true);
                await using (workspace.ConfigureAwait(true))
                {
                    string width = compact ? "phone" : "desktop";

                    // What is made once for the process is not the cost of a row.
                    _ = Build(workspace);
                    _ = FillAndScroll(workspace, compact);

                    List<string> lines = [];
                    for (int pass = 0; pass < 3; pass++)
                    {
                        (double buildUs, double buildKb) = Build(workspace);
                        (double fillMs, double fillMb, double keptMb, double scrollMs, double scrollMb, int rows) = FillAndScroll(workspace, compact);
                        lines.Add(string.Create(
                            CultureInfo.InvariantCulture,
                            $"{width};{buildUs:F1};{buildKb:F1};{fillMs:F1};{fillMb:F2};{keptMb:F2};{scrollMs:F1};{scrollMb:F1};{rows}"));
                    }

                    await File.AppendAllLinesAsync(file, lines).ConfigureAwait(true);
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    // Every kind a row can hold, in both directions, over and over.
    private static ChatMessageItem[] Room()
    {
        List<ChatMessageItem> all = [];
        while (all.Count < Messages)
        {
            IReadOnlyList<ChatMessageItem> set = PhoneRoom.Messages();
            all.AddRange(set);
            ChatMessageItem[] words = [.. PhoneRoom.Messages("prose")];
            all.AddRange(words.Select(static m => m with { IsEdited = true, IsPinned = true }));
            all.AddRange(words.Select(static m => m with { Body = string.Empty, IsRecalled = true }));
            all.AddRange(words.Select(static m => m with { RemovedFile = RemovedFileKind.Picture }));
        }

        return [.. all.Take(Messages).Select(static (m, i) => m with { RoomSeq = i + 1 })];
    }

    // One new row of every message, laid out in a window of its own: microseconds and kilobytes for each.
    private static (double Microseconds, double Kilobytes) Build(WorkspaceViewModel workspace)
    {
        MessageEntryViewModel[] entries = [.. workspace.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>()];
        Window window = HeadlessWindows.Track(new Window { Width = 700, Height = 700 }).Themed();
        window.Show();
        try
        {
            Collect();
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            Stopwatch watch = Stopwatch.StartNew();
            foreach (MessageEntryViewModel entry in entries)
            {
                Border row = entry.IsOutgoing ? new OutgoingMessageRow() : new IncomingMessageRow();
                row.DataContext = entry;
                window.Content = row;
                window.UpdateLayout();
                window.Content = null;
            }

            watch.Stop();
            return (watch.Elapsed.TotalMicroseconds / entries.Length, (GC.GetAllocatedBytesForCurrentThread() - bytes) / 1024.0 / entries.Length);
        }
        finally
        {
            window.Close();
        }
    }

    private static (double FillMs, double FillMb, double KeptMb, double ScrollMs, double ScrollMb, int Rows) FillAndScroll(
        WorkspaceViewModel workspace, bool compact)
    {
        Window window = HeadlessWindows.Track(new Window { Width = compact ? 390 : 900, Height = compact ? 844 : 700 }).Themed();
        window.Show();
        try
        {
            RowCostScene.Pump();
            Collect();
            long held = GC.GetTotalMemory(forceFullCollection: true);
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            Stopwatch watch = Stopwatch.StartNew();
            ConversationTimelineView view = new() { DataContext = workspace };
            window.Content = view;
            RowCostScene.Pump();
            double fillMs = watch.Elapsed.TotalMilliseconds;
            double fillMb = (GC.GetAllocatedBytesForCurrentThread() - bytes) / 1048576.0;
            double keptMb = (GC.GetTotalMemory(forceFullCollection: true) - held) / 1048576.0;

            ListBox list = view.GetVisualDescendants().OfType<ListBox>().First(static l => l.Name == "TimelineListBox");
            ScrollViewer scroll = list.GetVisualDescendants().OfType<ScrollViewer>().First();
            // From the first message down to the newest, as the room is read.
            scroll.Offset = default;
            RowCostScene.Pump();
            HashSet<object> seen = [];
            Collect();
            bytes = GC.GetAllocatedBytesForCurrentThread();
            watch.Restart();
            double before;
            do
            {
                before = scroll.Offset.Y;
                scroll.Offset = scroll.Offset.WithY(before + Step);
                RowCostScene.Pump(1);
                foreach (Control container in list.GetRealizedContainers())
                {
                    if (container.DataContext is MessageEntryViewModel entry)
                    {
                        _ = seen.Add(entry);
                    }
                }
            }
            while (scroll.Offset.Y > before);

            double scrollMs = watch.Elapsed.TotalMilliseconds;
            double scrollMb = (GC.GetAllocatedBytesForCurrentThread() - bytes) / 1048576.0;
            window.Content = null;
            RowCostScene.Pump();
            return (fillMs, fillMb, keptMb, scrollMs, scrollMb, seen.Count);
        }
        finally
        {
            window.Close();
        }
    }

    private static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }
}

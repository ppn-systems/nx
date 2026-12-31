// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nx.UI.Components.Views.Timeline.Rows;

namespace Nx.UI.Tests.Fixtures;

/// <summary>Moves the mouse over messages, which is what makes a row create its buttons.</summary>
internal static class RowPointer
{
    /// <summary>Puts the pointer on every message under <paramref name="root"/> in turn, then off them.</summary>
    public static void OverEveryRow(Window window, Visual root)
    {
        foreach (Border row in root.GetVisualDescendants().OfType<Border>().Where(static b => b is IncomingMessageRow or OutgoingMessageRow).ToArray())
        {
            Over(window, row);
        }

        window.MouseMove(new Point(0, 0));
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Puts the pointer on the middle of <paramref name="row"/> and leaves it there.</summary>
    public static void Over(Window window, Control row)
    {
        row.BringIntoView();
        Dispatcher.UIThread.RunJobs();
        window.MouseMove(row.TranslatePoint(new Point(row.Bounds.Width / 2, row.Bounds.Height / 2), window)!.Value);
        Dispatcher.UIThread.RunJobs();
    }
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;

namespace Nx.UI.Components.Controls.Lists;

/// <summary>
/// A list whose rows are built once, one kind of row for one kind of item, and change only their data context after
/// that; for a <see cref="RowStackPanel"/>. A row that is given back holds nothing of the item it showed: not its text
/// or picture, not a selection, an open menu or a finger that is still down.
/// </summary>
public sealed class RowListBox : ListBox
{
    private static readonly object s_incoming = new();
    private static readonly object s_outgoing = new();
    private static readonly object s_note = new();

    // The pointers that are down on the list, with what they went down on.
    private readonly Dictionary<IPointer, Visual> _pressed = [];

    // Those whose row was given another item since.
    private readonly HashSet<IPointer> _stale = [];

    /// <summary>Initializes a new <see cref="RowListBox"/>.</summary>
    public RowListBox()
    {
        this.AddHandler(PointerPressedEvent, this.OnAnyPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        this.AddHandler(PointerReleasedEvent, this.OnAnyReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    /// <inheritdoc />
    protected override Type StyleKeyOverride => typeof(ListBox);

    /// <inheritdoc />
    protected override bool NeedsContainerOverride(object? item, int index, out object? recycleKey)
    {
        bool needs = base.NeedsContainerOverride(item, index, out recycleKey);
        if (needs)
        {
            recycleKey = item switch
            {
                MessageEntryViewModel { IsInternalNote: true } => s_note,
                MessageEntryViewModel { IsOutgoing: true } => s_outgoing,
                MessageEntryViewModel => s_incoming,
                null => recycleKey,
                _ => item.GetType(),
            };
        }

        return needs;
    }

    /// <inheritdoc />
    protected override void PrepareContainerForItemOverride(Control container, object? item, int index)
    {
        ArgumentNullException.ThrowIfNull(container);

        // The list marks hidden rows as not selected too; kept, that mark would deselect the item the row shows next.
        container.ClearValue(IsSelectedProperty);
        if (container is ListBoxItem { Content: null } row)
        {
            row.ContentTemplate = null;
            row.Content = (this.ItemTemplate ?? this.FindDataTemplate(item))?.Build(item);
        }

        base.PrepareContainerForItemOverride(container, item, index);
    }

    /// <inheritdoc />
    // Not the base: that drops the content, which is what is kept here.
    protected override void ClearContainerForItemOverride(Control element)
    {
        ArgumentNullException.ThrowIfNull(element);
        foreach ((IPointer pointer, Visual source) in _pressed)
        {
            // What was pressed must not be clicked, chosen or held as part of the next item.
            if (source == element || element.IsVisualAncestorOf(source))
            {
                _ = _stale.Add(pointer);
                pointer.Capture(null);
            }
        }

        foreach (Control part in element.GetVisualDescendants().OfType<Control>().ToArray())
        {
            Close(part);
        }

        // A part that has the focus must be out of the tree when it loses it, as with a row that is built anew: a part
        // that is still there takes it that the member went elsewhere.
        // Set, not cleared: a cleared one is inherited from the list.
        element.DataContext = null;
        element.ClearValue(IsSelectedProperty);
    }

    private void OnAnyPressed(object? sender, PointerPressedEventArgs e)
    {
        _ = _stale.Remove(e.Pointer);
        if (e.Source is Visual source)
        {
            _pressed[e.Pointer] = source;
        }
    }

    // A lift over the row that now shows another item would choose that one.
    private void OnAnyReleased(object? sender, PointerReleasedEventArgs e)
    {
        _ = _pressed.Remove(e.Pointer);
        e.Handled |= _stale.Remove(e.Pointer);
    }

    private static void Close(Control part)
    {
        (part as SelectableTextBlock)?.ClearSelection();
        (part as Button)?.Flyout?.Hide();
        part.ContextFlyout?.Hide();
        part.ContextMenu?.Close();
        if (ToolTip.GetIsOpen(part))
        {
            ToolTip.SetIsOpen(part, false);
        }
    }
}

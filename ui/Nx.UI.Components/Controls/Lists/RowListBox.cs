// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;

namespace Nx.UI.Components.Controls.Lists;

/// <summary>
/// A list whose rows are built once, one kind of row for one kind of item, and change only their data context after
/// that; for a <see cref="RowStackPanel"/>. A row that is given back holds nothing of the item it showed: not its text
/// or picture, not a selection, an open menu or a finger that is still down. With <see cref="IsPlain"/> the rows are
/// not chosen, and stand in the scroll area around the list.
/// </summary>
public sealed class RowListBox : ListBox
{
    /// <summary>Identifies the <see cref="IsPlain"/> property.</summary>
    public static readonly StyledProperty<bool> IsPlainProperty = AvaloniaProperty.Register<RowListBox, bool>(nameof(IsPlain));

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

    /// <summary>
    /// True for rows that only show their content, as those of a plain items control: none is chosen, marked under the
    /// pointer or read as an entry of a list, Tab walks through all of them in the order of the items, and the list has
    /// no scroll viewer of its own, so the one around it moves them.
    /// </summary>
    public bool IsPlain
    {
        get => this.GetValue(IsPlainProperty);
        set => this.SetValue(IsPlainProperty, value);
    }

    /// <inheritdoc />
    protected override Type StyleKeyOverride => typeof(ListBox);

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);
        if (change.Property == IsPlainProperty && this.IsPlain)
        {
            this.Template = new FuncControlTemplate<RowListBox>(static (list, scope) =>
            {
                ItemsPresenter presenter = new()
                {
                    Name = "PART_ItemsPresenter",
                    [!ItemsPresenter.ItemsPanelProperty] = list[!ItemsPanelProperty],
                };
                scope.Register(presenter.Name, presenter);
                return presenter;
            });
            KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Continue);
        }
    }

    /// <inheritdoc />
    protected override Control CreateContainerForItemOverride(object? item, int index, object? recycleKey)
        => this.IsPlain ? new PlainRow() : base.CreateContainerForItemOverride(item, index, recycleKey);

    /// <inheritdoc />
    // A plain list is entered by Tab at its first item and by Shift+Tab at its last, as when every row was built: the
    // framework enters at the first or the last row that is built, which may be neither.
    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnGotFocus(e);
        if (this.IsPlain && e.NavigationMethod == NavigationMethod.Tab && e.OldFocusedElement is Visual from
            && !this.IsVisualAncestorOf(from) && TopLevel.GetTopLevel(from) == TopLevel.GetTopLevel(this))
        {
            object? entered = e.Source;
            bool backwards = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
            Dispatcher.UIThread.Post(() => this.EnterAtEnd(entered, backwards));
        }
    }

    /// <inheritdoc />
    protected override void OnKeyDown(KeyEventArgs e)
    {
        // The arrows and the keys that choose are those of the buttons in the rows.
        if (!this.IsPlain)
        {
            base.OnKeyDown(e);
        }
    }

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
        if (container is ContentControl { Content: null } row)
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

    private void EnterAtEnd(object? entered, bool backwards)
    {
        // The focus may have gone on since.
        if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() != entered)
        {
            return;
        }

        // A row may have nothing to focus, as that of a colleague who is in the room already.
        int step = backwards ? -1 : 1;
        for (int index = backwards ? this.ItemCount - 1 : 0; index >= 0 && index < this.ItemCount; index += step)
        {
            this.ScrollIntoView(index);
            if (this.ContainerFromIndex(index) is not { } row)
            {
                return;
            }

            IEnumerable<InputElement> parts = row.GetVisualDescendants().OfType<InputElement>()
                .Where(static p => p.Focusable && p.IsEffectivelyVisible && p.IsEffectivelyEnabled && KeyboardNavigation.GetIsTabStop(p));
            if ((backwards ? parts.LastOrDefault() : parts.FirstOrDefault()) is { } part)
            {
                _ = part.Focus(NavigationMethod.Tab, backwards ? KeyModifiers.Shift : KeyModifiers.None);
                return;
            }
        }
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

    // A row of a plain list: it holds its content, and is neither chosen nor focused.
    private sealed class PlainRow : ContentControl
    {
        public PlainRow()
        {
            this.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            this.VerticalContentAlignment = VerticalAlignment.Stretch;
        }

        protected override Type StyleKeyOverride => typeof(ContentControl);
    }
}

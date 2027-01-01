// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

// Derived from Avalonia 12.1.6, src/Avalonia.Controls/VirtualizingStackPanel.cs.
// Copyright (c) AvaloniaUI OÜ. All Rights Reserved. The code taken from Avalonia is under the MIT License; the licence
// text is in THIRD-PARTY-NOTICES.md at the repository root.
//
// Changed, for a comparison at an upgrade:
// - A recycled container stays a child of the panel, hidden, instead of being detached; the pool of each kind is cut to
//   one screen of rows after a measure, and is emptied with the items control and with its last item.
//   A row that loses its item while it has the focus is removed, not pooled.
// - A container taken from the pool is measured again, the whole of it.
// - A row that has the keyboard focus is kept as the one of TabOnceActiveElement is.
// - The anchor of a measure is a realized row in the viewport before it is the end of the list, so that rows added at
//   the end are not a jump.
// - Only what the two lists use: vertical, containers the list creates, no snap points; the layout pass is asked for
//   with UpdateLayout.
// - In a plain list (RowListBox.IsPlain) the children are kept in the order of their items, which is the order Tab and
//   a screen reader take, and rows are built before the view reaches the last one, so that Tab finds the next.

using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Generators;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.VisualTree;

namespace Nx.UI.Components.Controls.Lists;

/// <summary>
/// A vertical virtualizing panel whose rows are built once: a row that leaves the view is hidden and shows another item
/// later. Its items control takes the content from a row it is given back (see <see cref="RowListBox"/>), so a hidden row
/// holds nothing of the item it showed.
/// </summary>
public sealed class RowStackPanel : VirtualizingPanel
{
    /// <summary>Identifies the <see cref="CacheLength"/> property.</summary>
    public static readonly StyledProperty<double> CacheLengthProperty =
        AvaloniaProperty.Register<RowStackPanel, double>(nameof(CacheLength), 0.0, validate: static v => v is >= 0 and <= 2);

    private static readonly AttachedProperty<object?> s_recycleKeyProperty =
        AvaloniaProperty.RegisterAttached<RowStackPanel, Control, object?>("RecycleKey");

    private readonly Action<Control, int> _recycleElement;
    private readonly Action<Control> _recycleElementOnItemRemoved;
    private readonly Action<Control, int, int> _updateElementIndex;
    private readonly Dictionary<object, Stack<Control>> _recyclePool = [];
    private int _scrollToIndex = -1;
    private Control? _scrollToElement;
    private bool _isInLayout;
    private bool _isWaitingForViewportUpdate;
    private double _lastEstimatedElementSizeU = 25;
    private RealizedStackElements? _measureElements;
    private RealizedStackElements? _realizedElements;
    private IScrollAnchorProvider? _scrollAnchorProvider;
    private Rect _viewport;
    private Control? _focusedElement;
    private readonly List<(int Index, Control Row)> _inOrder = [];
    private int _focusedIndex = -1;
    private Control? _realizingElement;
    private int _realizingIndex = -1;
    private bool _hasReachedStart;
    private bool _hasReachedEnd;
    private Rect _lastMeasuredExtendedViewport;
    private Rect _lastKnownExtendedViewport;
    private int _screenRows = 1;
    private double _screenHeight;

    static RowStackPanel()
        => _ = CacheLengthProperty.Changed.AddClassHandler<RowStackPanel>(static (panel, _) => panel.InvalidateMeasure());

    /// <summary>Initializes a new <see cref="RowStackPanel"/>.</summary>
    public RowStackPanel()
    {
        _recycleElement = this.RecycleElement;
        _recycleElementOnItemRemoved = this.RecycleElementOnItemRemoved;
        _updateElementIndex = this.UpdateElementIndex;
        this.EffectiveViewportChanged += this.OnEffectiveViewportChanged;
    }

    /// <summary>How much is kept above and below the viewport, as a share of its height on each side.</summary>
    public double CacheLength
    {
        get => this.GetValue(CacheLengthProperty);
        set => this.SetValue(CacheLengthProperty, value);
    }

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
    {
        IReadOnlyList<object?> items = this.Items;
        if (items.Count == 0)
        {
            this.TrimPool();
            return default;
        }

        // While an item is brought into view, layout passes wait for the new effective viewport.
        if (_isWaitingForViewportUpdate)
        {
            return this.EstimateDesiredSize(items.Count);
        }

        _isInLayout = true;
        try
        {
            this.ReleaseFocusedElement();
            _realizedElements?.ValidateStartU();
            _realizedElements ??= new();
            _measureElements ??= new();
            _ = this.EstimateElementSizeU();

            MeasureViewport viewport = this.CalculateMeasureViewport(items);
            if (viewport.ViewportIsDisjunct)
            {
                _realizedElements.RecycleAllElements(_recycleElement);
            }

            this.RealizeElements(items, availableSize, ref viewport);
            (_measureElements, _realizedElements) = (_realizedElements, _measureElements);
            _measureElements.ResetForReuse();
            _focusedElement?.Measure(availableSize);
            this.CountScreenRows();
            this.TrimPool();
            if (this.ItemsControl is RowListBox { IsPlain: true })
            {
                this.OrderChildren();
            }

            return this.CalculateDesiredSize(items.Count, viewport);
        }
        finally
        {
            _isInLayout = false;
        }
    }

    // The shown rows in the order of their items, before the hidden ones. A row that is moved stays attached, and keeps
    // the focus it has.
    private void OrderChildren()
    {
        _inOrder.Clear();
        Avalonia.Controls.Controls children = this.Children;
        for (int i = 0; i < children.Count; i++)
        {
            int index = this.IndexFromContainer(children[i]);
            if (index >= 0)
            {
                _inOrder.Add((index, children[i]));
            }
        }

        _inOrder.Sort(static (a, b) => a.Index.CompareTo(b.Index));
        for (int place = 0; place < _inOrder.Count; place++)
        {
            int at = children.IndexOf(_inOrder[place].Row);
            if (at != place)
            {
                children.Move(at, place);
            }
        }

        _inOrder.Clear();
    }

    /// <inheritdoc />
    protected override Size ArrangeOverride(Size finalSize)
    {
        if (_realizedElements is null)
        {
            return default;
        }

        _isInLayout = true;
        try
        {
            double u = _realizedElements.StartU;
            if (double.IsNaN(u))
            {
                u = this.GetOrEstimateElementU(_realizedElements.FirstIndex);
            }

            for (int i = 0; i < _realizedElements.Count; ++i)
            {
                if (_realizedElements.Elements[i] is not { } element)
                {
                    continue;
                }

                Rect rect = new(0, u, finalSize.Width, _realizedElements.SizeU[i]);
                element.Arrange(rect);
                if (element.IsVisible && _viewport.Intersects(rect))
                {
                    this.RegisterAnchor(element);
                }

                u += rect.Height;
            }

            // The focused element keeps its place, never over the realized ones.
            if (_focusedElement is not null && _focusedIndex >= 0)
            {
                double realizedEndU = u;
                double sizeU = _focusedElement.DesiredSize.Height;
                u = this.GetOrEstimateElementU(_focusedIndex);
                if (_realizedElements.Count > 0 && !double.IsNaN(_realizedElements.StartU))
                {
                    if (_focusedIndex < _realizedElements.FirstIndex)
                    {
                        u = Math.Min(u, _realizedElements.StartU - sizeU);
                    }
                    else if (_focusedIndex > _realizedElements.LastIndex)
                    {
                        u = Math.Max(u, realizedEndU);
                    }
                }

                _focusedElement.Arrange(new Rect(0, u, finalSize.Width, sizeU));
            }

            return finalSize;
        }
        finally
        {
            _isInLayout = false;
        }
    }

    /// <inheritdoc />
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _scrollAnchorProvider = this.FindAncestorOfType<IScrollAnchorProvider>();
    }

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _scrollAnchorProvider = null;
    }

    /// <inheritdoc />
    protected override void OnItemsChanged(IReadOnlyList<object?> items, NotifyCollectionChangedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        this.InvalidateMeasure();
        this.UpdateSpecialElementsOnItemsChanged(e);
        if (_realizedElements is null)
        {
            return;
        }

        switch (e.Action)
        {
            case NotifyCollectionChangedAction.Add:
                _realizedElements.ItemsInserted(e.NewStartingIndex, e.NewItems!.Count, _updateElementIndex);
                break;
            case NotifyCollectionChangedAction.Remove:
                _realizedElements.ItemsRemoved(e.OldStartingIndex, e.OldItems!.Count, _updateElementIndex, _recycleElementOnItemRemoved);
                break;
            case NotifyCollectionChangedAction.Replace:
                _realizedElements.ItemsReplaced(e.OldStartingIndex, e.OldItems!.Count, _recycleElementOnItemRemoved);
                break;
            case NotifyCollectionChangedAction.Move when e.OldStartingIndex >= 0:
                _realizedElements.ItemsRemoved(e.OldStartingIndex, e.OldItems!.Count, _updateElementIndex, _recycleElementOnItemRemoved);
                int insertIndex = e.NewStartingIndex > e.OldStartingIndex ? e.NewStartingIndex - (e.OldItems.Count - 1) : e.NewStartingIndex;
                _realizedElements.ItemsInserted(insertIndex, e.NewItems!.Count, _updateElementIndex);
                break;
            case NotifyCollectionChangedAction.Move:
            case NotifyCollectionChangedAction.Reset:
            default:
                _realizedElements.ItemsReset(_recycleElementOnItemRemoved);
                break;
        }

        // An emptied list is a room or an account that was left: it keeps no rows either.
        if (this.Items.Count == 0)
        {
            this.DropPool();
        }
    }

    /// <inheritdoc />
    protected override void OnItemsControlChanged(ItemsControl? oldValue)
    {
        base.OnItemsControlChanged(oldValue);
        oldValue?.PropertyChanged -= this.OnItemsControlPropertyChanged;
        this.ItemsControl?.PropertyChanged += this.OnItemsControlPropertyChanged;

        _realizedElements?.ResetForReuse();
        _measureElements?.ResetForReuse();
        _recyclePool.Clear();
        this.Hold(null, -1);
        _scrollToElement = null;
        _scrollToIndex = -1;
    }

    /// <inheritdoc />
    protected override IInputElement? GetControl(NavigationDirection direction, IInputElement? from, bool wrap)
    {
        int count = this.Items.Count;
        Control? fromControl = from as Control;
        if (count == 0 || (fromControl is null && direction is not NavigationDirection.First and not NavigationDirection.Last))
        {
            return null;
        }

        int fromIndex = fromControl is not null ? this.IndexFromContainer(fromControl) : -1;
        int toIndex;
        switch (direction)
        {
            case NavigationDirection.First:
                toIndex = 0;
                break;
            case NavigationDirection.Last:
                toIndex = count - 1;
                break;
            case NavigationDirection.Next:
            case NavigationDirection.Down:
                toIndex = fromIndex + 1;
                break;
            case NavigationDirection.Previous:
            case NavigationDirection.Up:
                toIndex = fromIndex - 1;
                break;
            case NavigationDirection.Left:
            case NavigationDirection.Right:
                toIndex = fromIndex;
                break;
            case NavigationDirection.PageUp:
            case NavigationDirection.PageDown:
            default:
                return null;
        }

        if (fromIndex == toIndex)
        {
            return from;
        }

        if (wrap)
        {
            toIndex = toIndex < 0 ? count - 1 : toIndex >= count ? 0 : toIndex;
        }

        return this.ScrollIntoView(toIndex);
    }

    /// <inheritdoc />
    protected override IEnumerable<Control>? GetRealizedContainers()
    {
        if (_realizedElements is null)
        {
            yield break;
        }

        foreach (Control? element in _realizedElements.Elements)
        {
            if (element is not null)
            {
                yield return element;
            }
        }
    }

    /// <inheritdoc />
    protected override Control? ContainerFromIndex(int index)
    {
        if (index < 0 || index >= this.Items.Count)
        {
            return null;
        }

        return _scrollToIndex == index ? _scrollToElement
            : _focusedIndex == index ? _focusedElement
            : _realizingIndex == index ? _realizingElement
            : _realizedElements?.GetElement(index);
    }

    /// <inheritdoc />
    protected override int IndexFromContainer(Control container)
        => container == _scrollToElement ? _scrollToIndex
            : container == _focusedElement ? _focusedIndex
            : container == _realizingElement ? _realizingIndex
            : _realizedElements?.GetIndex(container) ?? -1;

    /// <inheritdoc />
    protected override Control? ScrollIntoView(int index)
    {
        IReadOnlyList<object?> items = this.Items;
        if (_isInLayout || index < 0 || index >= items.Count || _realizedElements is null || !this.IsEffectivelyVisible)
        {
            return null;
        }

        if (_realizedElements.GetElement(index) is { } element)
        {
            element.BringIntoView();
            return element;
        }

        if (TopLevel.GetTopLevel(this) is null)
        {
            return null;
        }

        // The element is created and measured first, and the layout pass takes it over.
        Control scrollToElement = this.GetOrCreateElement(items, index);
        scrollToElement.Measure(Size.Infinity);
        Rect rect = new(0, this.GetOrEstimateElementU(index), scrollToElement.DesiredSize.Width, scrollToElement.DesiredSize.Height);
        scrollToElement.Arrange(rect);
        _scrollToElement = scrollToElement;
        _scrollToIndex = index;

        // An item added since the last pass: the scroll viewer has to learn the new extent first.
        if (!this.Bounds.Contains(rect) && !_viewport.Contains(rect))
        {
            _isWaitingForViewportUpdate = true;
            this.UpdateLayout();
            _isWaitingForViewportUpdate = false;
        }

        scrollToElement.BringIntoView();

        // Outside the viewport still: the first measure does nothing, the new viewport measures again.
        _isWaitingForViewportUpdate = !_viewport.Contains(rect);
        this.UpdateLayout();
        if (_isWaitingForViewportUpdate)
        {
            _isWaitingForViewportUpdate = false;
            this.InvalidateMeasure();
            this.UpdateLayout();
        }

        scrollToElement.BringIntoView();

        // A pass that could not take the element over must not leave it shown and without an index.
        if (ReferenceEquals(_scrollToElement, scrollToElement))
        {
            int scrollToIndex = _scrollToIndex;
            _scrollToElement = null;
            _scrollToIndex = -1;
            this.RecycleElement(scrollToElement, scrollToIndex);
            return null;
        }

        return scrollToElement;
    }

    private static void InvalidateAll(Layoutable element)
    {
        foreach (Visual child in element.GetVisualChildren())
        {
            if (child is Layoutable layoutable)
            {
                InvalidateAll(layoutable);
            }
        }

        element.InvalidateMeasure();
    }

    private void RegisterAnchor(Control element)
    {
        try
        {
            _scrollAnchorProvider?.RegisterAnchorCandidate(element);
        }
        catch (InvalidOperationException)
        {
            // Not below the scroll viewer any more.
        }
    }

    private void UpdateSpecialElementsOnItemsChanged(NotifyCollectionChangedEventArgs e)
    {
        switch (e.Action)
        {
            case NotifyCollectionChangedAction.Add:
                if (_focusedElement is not null && e.NewStartingIndex <= _focusedIndex)
                {
                    this.MoveFocusedIndex(_focusedIndex + e.NewItems!.Count);
                }

                if (_scrollToElement is not null && e.NewStartingIndex <= _scrollToIndex)
                {
                    _scrollToIndex += e.NewItems!.Count;
                }

                break;
            case NotifyCollectionChangedAction.Remove:
                if (_focusedElement is not null)
                {
                    if (e.OldStartingIndex <= _focusedIndex && _focusedIndex < e.OldStartingIndex + e.OldItems!.Count)
                    {
                        this.RecycleFocusedElement();
                    }
                    else if (e.OldStartingIndex < _focusedIndex)
                    {
                        this.MoveFocusedIndex(_focusedIndex - e.OldItems!.Count);
                    }
                }

                if (_scrollToElement is not null)
                {
                    if (e.OldStartingIndex <= _scrollToIndex && _scrollToIndex < e.OldStartingIndex + e.OldItems!.Count)
                    {
                        this.RecycleScrollToElement();
                    }
                    else if (e.OldStartingIndex < _scrollToIndex)
                    {
                        _scrollToIndex -= e.OldItems!.Count;
                    }
                }

                break;
            case NotifyCollectionChangedAction.Replace:
                if (_focusedElement is not null && e.OldStartingIndex <= _focusedIndex && _focusedIndex < e.OldStartingIndex + e.OldItems!.Count)
                {
                    this.RecycleFocusedElement();
                }

                if (_scrollToElement is not null && e.OldStartingIndex <= _scrollToIndex && _scrollToIndex < e.OldStartingIndex + e.OldItems!.Count)
                {
                    this.RecycleScrollToElement();
                }

                break;
            case NotifyCollectionChangedAction.Move when e.OldStartingIndex >= 0:
                if (_focusedElement is not null)
                {
                    this.MoveFocusedIndex(IndexAfterMove(_focusedIndex, e));
                }

                if (_scrollToElement is not null)
                {
                    _scrollToIndex = IndexAfterMove(_scrollToIndex, e);
                }

                break;
            case NotifyCollectionChangedAction.Move:
            case NotifyCollectionChangedAction.Reset:
            default:
                this.RecycleFocusedElement();
                this.RecycleScrollToElement();
                break;
        }
    }

    private static int IndexAfterMove(int index, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldStartingIndex <= index && index < e.OldStartingIndex + e.OldItems!.Count)
        {
            return e.NewStartingIndex + (index - e.OldStartingIndex);
        }

        int moved = e.OldStartingIndex < index ? index - e.OldItems!.Count : index;
        return e.NewStartingIndex <= moved ? moved + e.NewItems!.Count : moved;
    }

    private void MoveFocusedIndex(int index)
    {
        if (index != _focusedIndex)
        {
            int oldIndex = _focusedIndex;
            _focusedIndex = index;
            this.UpdateElementIndex(_focusedElement!, oldIndex, index);
        }
    }

    private MeasureViewport CalculateMeasureViewport(IReadOnlyList<object?> items)
    {
        double viewportStart = _lastMeasuredExtendedViewport.Y;
        double viewportEnd = _lastMeasuredExtendedViewport.Bottom;

        int anchorIndex;
        double anchorU;
        if (_scrollToIndex >= 0 && _scrollToElement is not null)
        {
            anchorIndex = _scrollToIndex;
            anchorU = _scrollToElement.Bounds.Top;
        }
        else
        {
            this.GetOrEstimateAnchorElementForViewport(viewportStart, viewportEnd, items.Count, out anchorIndex, out anchorU);
        }

        return new MeasureViewport
        {
            AnchorIndex = anchorIndex,
            AnchorU = anchorU,
            ViewportUStart = viewportStart,
            ViewportUEnd = viewportEnd,
            ViewportIsDisjunct = anchorIndex < _realizedElements!.FirstIndex || anchorIndex > _realizedElements.LastIndex,
        };
    }

    private Size CalculateDesiredSize(int itemCount, in MeasureViewport viewport)
    {
        double sizeU = viewport.LastIndex >= 0
            ? viewport.RealizedEndU + ((itemCount - viewport.LastIndex - 1) * _lastEstimatedElementSizeU)
            : 0;
        return new Size(viewport.MeasuredV, sizeU);
    }

    private Size EstimateDesiredSize(int itemCount)
    {
        if (_scrollToIndex >= 0 && _scrollToElement is not null)
        {
            double sizeU = _scrollToElement.Bounds.Bottom + ((itemCount - _scrollToIndex - 1) * _lastEstimatedElementSizeU);
            return new Size(this.DesiredSize.Width, sizeU);
        }

        return this.DesiredSize;
    }

    private double EstimateElementSizeU()
    {
        if (_realizedElements is null)
        {
            return _lastEstimatedElementSizeU;
        }

        double total = 0.0;
        int divisor = 0;
        foreach (Control? element in _realizedElements.Elements)
        {
            if (element is not null && element.IsMeasureValid)
            {
                total += element.DesiredSize.Height;
                ++divisor;
            }
        }

        return divisor == 0 || total <= 0 ? _lastEstimatedElementSizeU : _lastEstimatedElementSizeU = total / divisor;
    }

    private void GetOrEstimateAnchorElementForViewport(
        double viewportStartU,
        double viewportEndU,
        int itemCount,
        out int index,
        out double position)
    {
        if (itemCount <= 0 || Math.Abs(viewportStartU) < 0.0001)
        {
            index = 0;
            position = 0;
            return;
        }

        // A realized element in the viewport: rows added after them are no reason to start again.
        if (_realizedElements?.StartU is { } u && !double.IsNaN(u))
        {
            for (int i = 0; i < _realizedElements.Elements.Count; ++i)
            {
                if (_realizedElements.Elements[i] is not { } element)
                {
                    continue;
                }

                double endU = u + element.DesiredSize.Height;
                if (endU > viewportStartU && u < viewportEndU)
                {
                    index = _realizedElements.FirstIndex + i;
                    position = u;
                    return;
                }

                u = endU;
            }
        }

        double viewportEnd = _viewport.Bottom;
        if (!_hasReachedEnd && viewportEnd >= this.Bounds.Height - 0.0001)
        {
            index = itemCount - 1;
            position = viewportEnd - this.EstimateElementSizeU();
            return;
        }

        double estimatedSize = this.EstimateElementSizeU();
        index = Math.Min((int)(viewportStartU / estimatedSize), itemCount - 1);
        position = index * estimatedSize;
    }

    private double GetOrEstimateElementU(int index)
    {
        double u = _realizedElements?.GetElementU(index) ?? double.NaN;
        if (!double.IsNaN(u))
        {
            return u;
        }

        double estimatedSize = this.EstimateElementSizeU();
        if (_realizedElements is { } realized && !double.IsNaN(realized.StartU))
        {
            int first = realized.FirstIndex;
            int last = realized.LastIndex;
            if (index < first)
            {
                return realized.StartU * index / first;
            }

            if (index > last)
            {
                double realizedSpan = 0.0;
                foreach (double size in realized.SizeU)
                {
                    realizedSpan += double.IsNaN(size) ? estimatedSize : size;
                }

                return realized.StartU + realizedSpan + ((index - last - 1) * estimatedSize);
            }
        }

        return index * estimatedSize;
    }

    private void RealizeElements(IReadOnlyList<object?> items, Size availableSize, ref MeasureViewport viewport)
    {
        int index = viewport.AnchorIndex;
        double u = viewport.AnchorU;
        double viewportEnd = _viewport.Bottom;
        bool anchorAtEnd = !_hasReachedEnd && index == items.Count - 1 &&
            Math.Abs(viewport.ViewportUStart) >= 0.0001 &&
            viewportEnd >= this.Bounds.Height - 0.0001 &&
            _realizedElements!.GetElement(index) is null;

        _hasReachedStart = false;
        _hasReachedEnd = false;

        if (u <= viewport.ViewportUStart)
        {
            _realizedElements!.RecycleElementsBefore(viewport.AnchorIndex, _recycleElement);
        }

        do
        {
            _realizingIndex = index;
            Control element = this.GetOrCreateElement(items, index);
            _realizingElement = element;
            element.Measure(availableSize);

            double sizeU = element.DesiredSize.Height;
            if (anchorAtEnd && index == viewport.AnchorIndex)
            {
                u = viewportEnd - sizeU;
                viewport.AnchorU = u;
            }

            _measureElements!.Add(index, element, u, sizeU);
            viewport.MeasuredV = Math.Max(viewport.MeasuredV, element.DesiredSize.Width);
            u += sizeU;
            ++index;
            _realizingIndex = -1;
            _realizingElement = null;
        }
        while (u < viewport.ViewportUEnd && index < items.Count);

        _hasReachedEnd = index >= items.Count;
        viewport.LastIndex = index - 1;
        viewport.RealizedEndU = u;
        _realizedElements!.RecycleElementsAfter(viewport.LastIndex, _recycleElement);

        index = viewport.AnchorIndex - 1;
        u = viewport.AnchorU;
        while (u > viewport.ViewportUStart && index >= 0)
        {
            Control element = this.GetOrCreateElement(items, index);
            element.Measure(availableSize);
            double sizeU = element.DesiredSize.Height;
            u -= sizeU;
            _measureElements!.Add(index, element, u, sizeU);
            viewport.MeasuredV = Math.Max(viewport.MeasuredV, element.DesiredSize.Width);
            --index;
        }

        _hasReachedStart = index < 0;
        _realizedElements.RecycleElementsBefore(index + 1, _recycleElement);
    }

    private Control GetOrCreateElement(IReadOnlyList<object?> items, int index)
    {
        if (_realizedElements?.GetElement(index) is { } realized)
        {
            return realized;
        }

        if (_focusedIndex == index && _focusedElement is { } focused)
        {
            this.Hold(null, -1);
            return focused;
        }

        if (_scrollToIndex == index && _scrollToElement is { } scrolled)
        {
            _scrollToIndex = -1;
            _scrollToElement = null;
            return scrolled;
        }

        object? item = items[index];
        ItemContainerGenerator generator = this.ItemContainerGenerator!;
        if (!generator.NeedsContainer(item, index, out object? recycleKey) || recycleKey is null)
        {
            throw new InvalidOperationException("The rows of this panel are containers its items control creates.");
        }

        if (_recyclePool.TryGetValue(recycleKey, out Stack<Control>? pool) && pool.TryPop(out Control? recycled))
        {
            recycled.SetCurrentValue(IsVisibleProperty, true);
            generator.PrepareItemContainer(recycled, item, index);
            generator.ItemContainerPrepared(recycled, item, index);

            // What a hidden row changed about its size asked nobody to measure it: all of it is measured again.
            InvalidateAll(recycled);
            return recycled;
        }

        Control container = generator.CreateContainer(item, index, recycleKey);
        _ = container.SetValue(s_recycleKeyProperty, recycleKey);
        generator.PrepareItemContainer(container, item, index);
        this.AddInternalChild(container);
        generator.ItemContainerPrepared(container, item, index);
        return container;
    }

    private void RecycleElement(Control element, int index)
    {
        _scrollAnchorProvider?.UnregisterAnchorCandidate(element);
        bool entry = this.ItemsControl is { } items && KeyboardNavigation.GetTabOnceActiveElement(items) == element;
        if (element.IsKeyboardFocusWithin || (entry && _focusedElement is not { IsKeyboardFocusWithin: true }))
        {
            if (_focusedElement is { } former && former != element)
            {
                this.Hold(null, -1);
                this.PutAway(former);
            }

            this.Hold(element, index);
            return;
        }

        this.PutAway(element);
    }

    private void RecycleElementOnItemRemoved(Control element)
    {
        _scrollAnchorProvider?.UnregisterAnchorCandidate(element);
        this.PutAway(element);
    }

    // Hidden, and still a child. The items control takes the content; hiding takes the focus.
    private void PutAway(Control element)
    {
        object recycleKey = element.GetValue(s_recycleKeyProperty)!;
        if (this.ItemsControl is { } items && KeyboardNavigation.GetTabOnceActiveElement(items) == element)
        {
            KeyboardNavigation.SetTabOnceActiveElement(items, null);
        }

        // A row whose item went away while it has the focus leaves the tree first, as one of the stock panel: a part
        // that loses the focus while it is still in the tree takes it that the member went elsewhere.
        if (element.IsKeyboardFocusWithin)
        {
            this.RemoveInternalChild(element);
            this.ItemContainerGenerator!.ClearItemContainer(element);
            return;
        }

        this.ItemContainerGenerator!.ClearItemContainer(element);
        element.SetCurrentValue(IsVisibleProperty, false);
        if (!_recyclePool.TryGetValue(recycleKey, out Stack<Control>? pool))
        {
            pool = new Stack<Control>();
            _recyclePool.Add(recycleKey, pool);
        }

        pool.Push(element);
    }

    private void DropPool()
    {
        foreach (Stack<Control> pool in _recyclePool.Values)
        {
            while (pool.TryPop(out Control? element))
            {
                this.RemoveInternalChild(element);
            }
        }
    }

    // After a measure has taken what it needs: what one screen holds is kept of each kind.
    private void TrimPool()
    {
        foreach (Stack<Control> pool in _recyclePool.Values)
        {
            while (pool.Count > _screenRows)
            {
                this.RemoveInternalChild(pool.Pop());
            }
        }
    }

    private void Hold(Control? element, int index)
    {
        _focusedElement?.PropertyChanged -= this.OnHeldPropertyChanged;
        _focusedElement = element;
        _focusedIndex = index;
        element?.PropertyChanged += this.OnHeldPropertyChanged;
    }

    private void OnHeldPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == IsKeyboardFocusWithinProperty && !e.GetNewValue<bool>())
        {
            this.InvalidateMeasure();
        }
    }

    // Neither focused nor where Tab enters the list: it need not be kept.
    private void ReleaseFocusedElement()
    {
        if (_focusedElement is { IsKeyboardFocusWithin: false } held
            && (this.ItemsControl is not { } items || KeyboardNavigation.GetTabOnceActiveElement(items) != held))
        {
            this.Hold(null, -1);
            this.PutAway(held);
        }
    }

    private void RecycleFocusedElement()
    {
        if (_focusedElement is { } element)
        {
            // Forgotten first: what the clearing raises must not find an index for it.
            this.Hold(null, -1);
            this.RecycleElementOnItemRemoved(element);
        }
    }

    private void RecycleScrollToElement()
    {
        if (_scrollToElement is { } element)
        {
            _scrollToElement = null;
            _scrollToIndex = -1;
            this.RecycleElementOnItemRemoved(element);
        }
    }

    private void UpdateElementIndex(Control element, int oldIndex, int newIndex)
        => this.ItemContainerGenerator!.ItemContainerIndexChanged(element, oldIndex, newIndex);

    private Rect CalculateExtendedViewport(double bufferSize)
    {
        double start = Math.Max(0, _viewport.Top - bufferSize);
        double end = Math.Min(this.Bounds.Height, _viewport.Bottom + bufferSize);

        // At one end of the list what cannot be kept there is kept on the other side.
        double spaceAbove = _viewport.Top - bufferSize;
        double spaceBelow = this.Bounds.Height - (_viewport.Bottom + bufferSize);
        if (spaceAbove < 0 && spaceBelow >= 0)
        {
            end = Math.Min(this.Bounds.Height, end - spaceAbove);
        }

        if (spaceAbove >= 0 && spaceBelow < 0)
        {
            start = Math.Max(0, start + spaceBelow);
        }

        return new Rect(_viewport.X, start, _viewport.Width, end - start);
    }

    private void OnEffectiveViewportChanged(object? sender, EffectiveViewportChangedEventArgs e)
    {
        double oldViewportStart = _viewport.Top;
        double oldViewportEnd = _viewport.Bottom;
        double oldExtendedViewportStart = _lastMeasuredExtendedViewport.Top;
        double oldExtendedViewportEnd = _lastMeasuredExtendedViewport.Bottom;

        _viewport = e.EffectiveViewport.Intersect(new(this.Bounds.Size));
        _isWaitingForViewportUpdate = false;

        double bufferSize = _viewport.Height * this.CacheLength;
        Rect extended = this.CalculateExtendedViewport(bufferSize);
        double start = _viewport.Top;
        double end = _viewport.Bottom;
        bool needsMeasure = false;

        if (!Close(oldViewportStart, start) || !Close(oldViewportEnd, end))
        {
            // A plain list has no key that brings an item into view, and Tab brings only the part it focuses. So the
            // rows past the screen are built before the screen comes to the end of those measured for.
            double margin = this.ItemsControl is RowListBox { IsPlain: true } ? bufferSize / 2 : 0;
            if (start < oldExtendedViewportStart || end > oldExtendedViewportEnd
                || (margin > 0 && ((!_hasReachedStart && start < oldViewportStart && start < oldExtendedViewportStart + margin)
                    || (!_hasReachedEnd && end > oldViewportEnd && end > oldExtendedViewportEnd - margin))))
            {
                needsMeasure = true;
            }
            else if (!Close(oldExtendedViewportStart, extended.Top) || !Close(oldExtendedViewportEnd, extended.Bottom))
            {
                if (_realizedElements is null)
                {
                    needsMeasure = true;
                }
                else
                {
                    // Near an edge of what is realized, unless that edge is an end of the list.
                    if (start < oldViewportStart && start - extended.Top < bufferSize)
                    {
                        needsMeasure = !_hasReachedStart;
                    }

                    if (end > oldViewportEnd && extended.Bottom - end < bufferSize)
                    {
                        needsMeasure = !_hasReachedEnd;
                    }
                }
            }
        }

        // Growth after a shrink, which the comparison above does not see.
        needsMeasure = needsMeasure || start < _lastKnownExtendedViewport.Top || end > _lastKnownExtendedViewport.Bottom;
        _lastKnownExtendedViewport = extended;
        if (needsMeasure)
        {
            _lastMeasuredExtendedViewport = extended;
            this.InvalidateMeasure();
        }

        this.CountScreenRows();
    }

    // The most rows seen at once at this height of the viewport.
    private void CountScreenRows()
    {
        if (_viewport.Height <= 0 || _realizedElements is null)
        {
            return;
        }

        if (!Close(_screenHeight, _viewport.Height))
        {
            _screenHeight = _viewport.Height;
            _screenRows = 1;
        }

        int shown = 0;
        double u = _realizedElements.StartU;
        u = double.IsNaN(u) ? this.GetOrEstimateElementU(_realizedElements.FirstIndex) : u;
        foreach (double size in _realizedElements.SizeU)
        {
            if (u < _viewport.Bottom && u + size > _viewport.Top)
            {
                shown++;
            }

            u += double.IsNaN(size) ? 0 : size;
        }

        _screenRows = Math.Max(_screenRows, shown);
    }

    private static bool Close(double a, double b) => Math.Abs(a - b) < 0.0001;

    private void OnItemsControlPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (_focusedElement is not null
            && e.Property == KeyboardNavigation.TabOnceActiveElementProperty
            && e.GetOldValue<IInputElement?>() == _focusedElement)
        {
            this.ReleaseFocusedElement();
        }
    }

    private struct MeasureViewport
    {
        public int AnchorIndex;
        public double AnchorU;
        public double ViewportUStart;
        public double ViewportUEnd;
        public double MeasuredV;
        public double RealizedEndU;
        public int LastIndex;
        public bool ViewportIsDisjunct;
    }
}

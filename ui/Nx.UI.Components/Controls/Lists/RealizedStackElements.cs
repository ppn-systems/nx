// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

// Derived from Avalonia 12.1.6, src/Avalonia.Controls/Utils/RealizedStackElements.cs.
// Copyright (c) AvaloniaUI OÜ. All Rights Reserved. The code taken from Avalonia is under the MIT License; the licence
// text is in THIRD-PARTY-NOTICES.md at the repository root.
// Changed: vertical only; the members the panel here does not call are left out; the house style; Enumerable.Repeat in
// place of Avalonia's internal InsertMany; argument checks of the panel's own calls left out.

using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;

namespace Nx.UI.Components.Controls.Lists;

/// <summary>The realized elements of a <see cref="RowStackPanel"/>: a run of indexes with their sizes.</summary>
internal sealed class RealizedStackElements
{
    private readonly List<Control?> _elements = [];
    private readonly List<double> _sizes = [];
    private int _firstIndex;
    private double _startU;
    private bool _startUUnstable;

    /// <summary>The number of realized elements.</summary>
    public int Count => _elements.Count;

    /// <summary>The index of the first realized element, or -1.</summary>
    public int FirstIndex => _elements.Count > 0 ? _firstIndex : -1;

    /// <summary>The index of the last realized element, or -1.</summary>
    public int LastIndex => _elements.Count > 0 ? _firstIndex + _elements.Count - 1 : -1;

    /// <summary>The elements.</summary>
    public IReadOnlyList<Control?> Elements => _elements;

    /// <summary>The heights of the elements.</summary>
    public IReadOnlyList<double> SizeU => _sizes;

    /// <summary>The position of the first element, or NaN while it is unstable.</summary>
    public double StartU => _startUUnstable ? double.NaN : _startU;

    /// <summary>Adds an element before the first or after the last one.</summary>
    public void Add(int index, Control element, double u, double sizeU)
    {
        if (_elements.Count == 0)
        {
            _startU = u;
            _firstIndex = index;
        }
        else if (index == this.FirstIndex - 1)
        {
            --_firstIndex;
            _elements.Insert(0, element);
            _sizes.Insert(0, sizeU);
            _startU = u;
            return;
        }
        else if (index != this.LastIndex + 1)
        {
            throw new NotSupportedException("Can only add items to the beginning or end of realized elements.");
        }

        _elements.Add(element);
        _sizes.Add(sizeU);
    }

    /// <summary>The element at <paramref name="index"/> of the items, or null when it is not realized.</summary>
    public Control? GetElement(int index)
    {
        int i = index - this.FirstIndex;
        return i >= 0 && i < _elements.Count ? _elements[i] : null;
    }

    /// <summary>The position of the element at <paramref name="index"/>, or NaN when it is not realized.</summary>
    public double GetElementU(int index)
    {
        int end = index - this.FirstIndex;
        if (index < this.FirstIndex || end >= _sizes.Count)
        {
            return double.NaN;
        }

        double u = this.StartU;
        for (int i = 0; i < end; ++i)
        {
            u += _sizes[i];
        }

        return u;
    }

    /// <summary>The index in the items of <paramref name="element"/>, or -1.</summary>
    public int GetIndex(Control element)
    {
        int index = _elements.IndexOf(element);
        return index >= 0 ? index + this.FirstIndex : -1;
    }

    /// <summary>Follows items inserted into the source.</summary>
    public void ItemsInserted(int index, int count, Action<Control, int, int> updateElementIndex)
    {
        if (_elements.Count == 0)
        {
            return;
        }

        int first = this.FirstIndex;
        int realizedIndex = index - first;
        if (realizedIndex >= this.Count)
        {
            return;
        }

        for (int i = Math.Max(realizedIndex, 0); i < _elements.Count; ++i)
        {
            if (_elements[i] is { } element)
            {
                updateElementIndex(element, i + first, i + first + count);
            }
        }

        if (realizedIndex < 0)
        {
            _firstIndex += count;
            _startUUnstable = true;
        }
        else
        {
            _elements.InsertRange(realizedIndex, Enumerable.Repeat<Control?>(null, count));
            _sizes.InsertRange(realizedIndex, Enumerable.Repeat(double.NaN, count));
        }
    }

    /// <summary>Follows items removed from the source.</summary>
    public void ItemsRemoved(int index, int count, Action<Control, int, int> updateElementIndex, Action<Control> recycleElement)
    {
        if (_elements.Count == 0)
        {
            return;
        }

        int first = this.FirstIndex;
        int last = this.LastIndex;
        int startIndex = index - first;
        int endIndex = index + count - first;
        if (endIndex < 0)
        {
            // Before the realized elements: only their indexes move.
            _firstIndex -= count;
            _startUUnstable = true;
            this.UpdateIndexesFrom(0, _firstIndex, count, updateElementIndex);
        }
        else if (startIndex < _elements.Count)
        {
            int start = Math.Max(startIndex, 0);
            int end = Math.Min(endIndex, _elements.Count);
            for (int i = start; i < end; ++i)
            {
                if (_elements[i] is { } element)
                {
                    _elements[i] = null;
                    recycleElement(element);
                }
            }

            _elements.RemoveRange(start, end - start);
            _sizes.RemoveRange(start, end - start);

            // Removed from before into the realized elements: the position of the first is no longer known.
            if (startIndex <= 0 && end < last)
            {
                _firstIndex = first = index;
                _startUUnstable = true;
            }

            this.UpdateIndexesFrom(start, first + start, count, updateElementIndex);
        }
    }

    /// <summary>Follows items replaced in the source.</summary>
    public void ItemsReplaced(int index, int count, Action<Control> recycleElement)
    {
        int startIndex = index - this.FirstIndex;
        if (_elements.Count == 0 || startIndex < 0)
        {
            return;
        }

        for (int i = startIndex; i < Math.Min(startIndex + count, this.Count); ++i)
        {
            if (_elements[i] is { } element)
            {
                recycleElement(element);
                _elements[i] = null;
                _sizes[i] = double.NaN;
            }
        }
    }

    /// <summary>Recycles every element, for a source that was reset.</summary>
    public void ItemsReset(Action<Control> recycleElement)
    {
        for (int i = 0; i < _elements.Count; i++)
        {
            if (_elements[i] is { } element)
            {
                _elements[i] = null;
                recycleElement(element);
            }
        }

        this.ResetForReuse();
    }

    /// <summary>Recycles the elements before <paramref name="index"/>.</summary>
    public void RecycleElementsBefore(int index, Action<Control, int> recycleElement)
    {
        if (index <= this.FirstIndex || _elements.Count == 0)
        {
            return;
        }

        if (index > this.LastIndex)
        {
            this.RecycleAllElements(recycleElement);
            return;
        }

        int endIndex = index - this.FirstIndex;
        this.Recycle(0, endIndex, recycleElement);
        _firstIndex = index;
    }

    /// <summary>Recycles the elements after <paramref name="index"/>.</summary>
    public void RecycleElementsAfter(int index, Action<Control, int> recycleElement)
    {
        if (index >= this.LastIndex || _elements.Count == 0)
        {
            return;
        }

        if (index < this.FirstIndex)
        {
            this.RecycleAllElements(recycleElement);
            return;
        }

        int startIndex = index + 1 - this.FirstIndex;
        this.Recycle(startIndex, _elements.Count - startIndex, recycleElement);
    }

    /// <summary>Recycles every element.</summary>
    public void RecycleAllElements(Action<Control, int> recycleElement)
    {
        if (_elements.Count == 0)
        {
            return;
        }

        this.Recycle(0, _elements.Count, recycleElement);
        _startU = _firstIndex = 0;
    }

    /// <summary>Empties the list.</summary>
    public void ResetForReuse()
    {
        _startU = _firstIndex = 0;
        _startUUnstable = false;
        _elements.Clear();
        _sizes.Clear();
    }

    /// <summary>Marks <see cref="StartU"/> unstable when an element changed its height.</summary>
    public void ValidateStartU()
    {
        for (int i = 0; !_startUUnstable && i < _elements.Count; ++i)
        {
            if (_elements[i] is { } element && element.DesiredSize.Height != _sizes[i])
            {
                _startUUnstable = true;
            }
        }
    }

    private void Recycle(int start, int count, Action<Control, int> recycleElement)
    {
        int first = this.FirstIndex;
        for (int i = start; i < start + count; ++i)
        {
            if (_elements[i] is { } element)
            {
                _elements[i] = null;
                recycleElement(element, i + first);
            }
        }

        _elements.RemoveRange(start, count);
        _sizes.RemoveRange(start, count);
    }

    private void UpdateIndexesFrom(int start, int newIndex, int removed, Action<Control, int, int> updateElementIndex)
    {
        for (int i = start; i < _elements.Count; ++i, ++newIndex)
        {
            if (_elements[i] is { } element)
            {
                updateElementIndex(element, newIndex + removed, newIndex);
            }
        }
    }
}

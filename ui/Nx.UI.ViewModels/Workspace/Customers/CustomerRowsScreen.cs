// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using CommunityToolkit.Mvvm.ComponentModel;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Common;

namespace Nx.UI.ViewModels.Workspace.Customers;

/// <summary>
/// What stands on screen while rows are read. The rows of an older question may stay there for the placeholder's delay,
/// only to be looked at; they are no part of the state. After the delay the placeholder stands in their place.
/// </summary>
public abstract class CustomerRowsScreen : ObservableObject
{
    private readonly LoadingPlaceholder _wait;

    private protected CustomerRowsScreen(TimeProvider time, Action<Action> post)
    {
        _wait = new LoadingPlaceholder(time, post);
        _wait.PropertyChanged += (_, _) =>
        {
            if (_wait.IsShown)
            {
                this.ForgetOld();
            }

            this.Tell();
        };
    }

    /// <summary>True while the placeholder stands where the rows will; the rows are held back meanwhile.</summary>
    public bool IsSkeleton => _wait.IsShown;

    /// <summary>True while the rows on screen are those of an older question.</summary>
    public abstract bool IsOld { get; }

    internal event Action? Changed;

    // A read of a question that has no rows yet.
    internal void Begin() => _wait.Begin();

    // The answer is there.
    internal void End()
    {
        _wait.End();
        if (!_wait.IsShown && this.IsOld)
        {
            this.ForgetOld();
            this.Tell();
        }
    }

    // A failure, a lock, a view that closes: nothing old stays and nothing waits.
    internal void Stop()
    {
        bool old = this.IsOld;
        this.ForgetOld();
        _wait.Stop();
        if (old)
        {
            this.Tell();
        }
    }

    private protected abstract void ForgetOld();

    private protected void Tell()
    {
        this.OnPropertyChanged(nameof(this.IsSkeleton));
        this.OnPropertyChanged(nameof(this.IsOld));
        this.OnPropertyChanged(nameof(CustomerRowsScreen<>.Shown));
        this.Changed?.Invoke();
    }
}

/// <summary>The rows of one bucket, as state and as shown.</summary>
/// <typeparam name="T">A row.</typeparam>
public sealed class CustomerRowsScreen<T> : CustomerRowsScreen
    where T : class
{
    private ObservableRangeList<T>? _old;

    internal CustomerRowsScreen(TimeProvider time, Action<Action> post)
        : base(time, post)
    {
    }

    /// <summary>The rows of the question that is asked now.</summary>
    public ObservableRangeList<T> Items { get; private set; } = [];

    /// <summary>The rows on screen: those of the older question while they stay, or else <see cref="Items"/>.</summary>
    public ObservableRangeList<T> Shown => _old ?? this.Items;

    /// <inheritdoc />
    public override bool IsOld => _old is not null;

    // Another question. The list on screen stays the same object, so that it stands still; the state starts empty.
    internal void Age()
    {
        if (!this.IsSkeleton && _old is null && this.Items.Count > 0)
        {
            _old = this.Items;
            this.Items = [];
            this.Tell();
        }
        else
        {
            this.Items.Clear();
        }
    }

    // A column that takes the place of another keeps showing what stood there.
    internal void Adopt(CustomerRowsScreen<T> from)
    {
        if (from._old is { } old)
        {
            _old = old;
            this.Tell();
        }
    }

    internal void Drop()
    {
        this.Stop();
        this.Items.Clear();
    }

    internal void RemoveOld(Func<T, bool> gone)
    {
        for (int i = (_old?.Count ?? 0) - 1; i >= 0; i--)
        {
            if (gone(_old![i]))
            {
                _old.RemoveAt(i);
            }
        }
    }

    private protected override void ForgetOld() => _old = null;
}

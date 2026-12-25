// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.LogicalTree;
using Avalonia.Metadata;

namespace Nx.UI.Components.Controls;

/// <summary>
/// A part of a row that exists only while <see cref="IsShown"/> is set: nothing of it is created before, and it is
/// dropped when the flag goes. Without a child it takes no room.
/// </summary>
public class LazyPart : Decorator
{
    /// <summary>Identifies the <see cref="IsShown"/> styled property.</summary>
    public static readonly StyledProperty<bool> IsShownProperty = AvaloniaProperty.Register<LazyPart, bool>(nameof(IsShown));

    /// <summary>Initializes a new <see cref="LazyPart"/>.</summary>
    public LazyPart() => this.IsVisible = false;

    /// <summary>Whether the row has this part.</summary>
    public bool IsShown
    {
        get => this.GetValue(IsShownProperty);
        set => this.SetValue(IsShownProperty, value);
    }

    /// <summary>What builds the part.</summary>
    [Content]
    public IDataTemplate? Template { get; set; }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);
        if (change.Property == IsShownProperty)
        {
            this.IsVisible = this.IsShown;
            this.OnShownChanged();
        }
    }

    /// <summary>Builds the part, or drops it when the row does not have it.</summary>
    protected virtual void OnShownChanged()
    {
        if (this.IsShown && ((ILogical)this).IsAttachedToLogicalTree)
        {
            this.Build();
        }
        else if (!this.IsShown)
        {
            this.Child = null;
        }
    }

    /// <inheritdoc />
    protected override void OnAttachedToLogicalTree(LogicalTreeAttachmentEventArgs e)
    {
        base.OnAttachedToLogicalTree(e);
        if (this.IsShown)
        {
            this.OnShownChanged();
        }
    }

    /// <summary>Creates the child, once.</summary>
    protected void Build() => this.Child ??= this.Template?.Build(this.DataContext);
}

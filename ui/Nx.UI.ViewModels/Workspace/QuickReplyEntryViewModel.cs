// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Workspace;

/// <summary>
/// Interactive quick-reply template card with insert, edit, and delete actions.
/// </summary>
public sealed class QuickReplyEntryViewModel
{
    /// <summary>Initializes a new <see cref="QuickReplyEntryViewModel"/>.</summary>
    public QuickReplyEntryViewModel(
        QuickReplyTemplate template,
        Action<QuickReplyTemplate> onInsert,
        Action<QuickReplyTemplate> onEdit,
        Func<string, Task> onDelete)
    {
        ArgumentNullException.ThrowIfNull(template);
        this.Template = template;
        this.InsertCommand = new RelayCommand(() => onInsert(this.Template));
        this.EditCommand = new RelayCommand(() => onEdit(this.Template));
        this.DeleteCommand = new AsyncRelayCommand(() => onDelete(this.Template.Shortcut));
    }

    /// <summary>Underlying quick-reply template.</summary>
    public QuickReplyTemplate Template { get; }

    /// <summary>Trigger shortcut (for example <c>/chaomung</c>).</summary>
    public string Shortcut => this.Template.Shortcut;

    /// <summary>Short template title.</summary>
    public string Title => this.Template.Title;

    /// <summary>Template message body.</summary>
    public string Content => this.Template.Content;

    /// <summary>Inserts this template into the composer.</summary>
    public IRelayCommand InsertCommand { get; }

    /// <summary>Opens this template in the inline quick-reply editor.</summary>
    public IRelayCommand EditCommand { get; }

    /// <summary>Deletes this template from the workspace.</summary>
    public IAsyncRelayCommand DeleteCommand { get; }
}

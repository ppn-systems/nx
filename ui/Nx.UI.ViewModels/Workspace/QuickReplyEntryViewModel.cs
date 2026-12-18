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
        Func<Guid, Task> onDelete,
        bool canModify = true)
    {
        ArgumentNullException.ThrowIfNull(template);
        this.Template = template;
        this.InsertCommand = new RelayCommand(() => onInsert(this.Template));
        this.CanModify = canModify;
        this.EditCommand = new RelayCommand(() => onEdit(this.Template), () => this.CanModify);
        this.DeleteCommand = new AsyncRelayCommand(() => onDelete(this.Template.Id), () => this.CanModify);
    }

    /// <summary>Underlying quick-reply template.</summary>
    public QuickReplyTemplate Template { get; }

    /// <summary>
    /// Whether the signed-in member may edit or delete this reply (organization replies need the manage permission,
    /// every write needs the handle permission). The edit and delete actions are hidden and disabled otherwise.
    /// </summary>
    public bool CanModify { get; }

    /// <summary>Whether this reply is shared with the whole organization.</summary>
    public bool IsShared => this.Template.Scope == Nx.Contracts.Omnichannel.QuickReplyScope.Organization;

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

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Omnichannel;

namespace Nx.UI.ViewModels.Workspace.Composer.Panels;

/// <summary>
/// Interactive quick-reply template card with insert, edit, and delete actions.
/// </summary>
public sealed partial class QuickReplyEntryViewModel : ObservableObject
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
        this.Preview = template.Content;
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

    /// <summary>Trigger shortcut (for example <c>/chaomung</c>).</summary>
    public string Shortcut => this.Template.Shortcut;

    /// <summary>Short template title.</summary>
    public string Title => this.Template.Title;

    /// <summary>Template message body.</summary>
    public string Content => this.Template.Content;

    /// <summary>The body as it would be inserted into the open conversation.</summary>
    [ObservableProperty]
    public partial string Preview { get; set; }

    /// <summary>Inserts this template into the composer.</summary>
    public IRelayCommand InsertCommand { get; }

    /// <summary>Opens this template in the inline quick-reply editor.</summary>
    public IRelayCommand EditCommand { get; }

    /// <summary>Deletes this template from the workspace.</summary>
    public IAsyncRelayCommand DeleteCommand { get; }
}

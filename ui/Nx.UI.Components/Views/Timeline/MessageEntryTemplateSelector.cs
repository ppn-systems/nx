// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;

namespace Nx.UI.Components.Views.Timeline;

/// <summary>
/// Selects an incoming, outgoing, or internal-note <see cref="IDataTemplate"/> per message row
/// so each realized item instantiates only the visual tree for its variant.
/// </summary>
public sealed class MessageEntryTemplateSelector : IDataTemplate
{
    /// <summary>Template used for incoming peer messages.</summary>
    public IDataTemplate? IncomingTemplate { get; set; }

    /// <summary>Template used for outgoing self messages.</summary>
    public IDataTemplate? OutgoingTemplate { get; set; }

    /// <summary>Template used for omnichannel internal agent notes.</summary>
    public IDataTemplate? InternalNoteTemplate { get; set; }

    /// <inheritdoc />
    public bool Match(object? data) => data is MessageEntryViewModel;

    /// <inheritdoc />
    public Control? Build(object? param)
    {
        if (param is not MessageEntryViewModel msg)
        {
            return null;
        }

        IDataTemplate? selected = msg.IsInternalNote
            ? this.InternalNoteTemplate
            : (msg.IsOutgoing ? this.OutgoingTemplate : this.IncomingTemplate);

        return selected?.Build(param);
    }
}

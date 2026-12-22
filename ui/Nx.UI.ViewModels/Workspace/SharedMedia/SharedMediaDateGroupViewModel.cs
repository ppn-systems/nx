// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;

namespace Nx.UI.ViewModels.Workspace.SharedMedia;

/// <summary>Date-headed group of shared-media rows inside a media storage tab.</summary>
public sealed class SharedMediaDateGroupViewModel
{
    /// <summary>Initializes a new <see cref="SharedMediaDateGroupViewModel"/>.</summary>
    public SharedMediaDateGroupViewModel(string header, IReadOnlyList<SharedMediaEntryViewModel> items)
    {
        this.Header = header;
        this.Items = items;
    }

    /// <summary>Localized date header.</summary>
    public string Header { get; }

    /// <summary>Rows sent on that date, newest first.</summary>
    public IReadOnlyList<SharedMediaEntryViewModel> Items { get; }
}

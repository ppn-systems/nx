// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.UI.ViewModels.Collections;

namespace Nx.UI.ViewModels.Workspace.SharedMedia;

/// <summary>
/// Date-grouped section in the Zalo-style Photo Viewer right thumbnail filmstrip.
/// </summary>
public sealed class PhotoDateGroupViewModel
{
    /// <summary>Initializes a new <see cref="PhotoDateGroupViewModel"/>.</summary>
    public PhotoDateGroupViewModel(string dateHeader, IEnumerable<PhotoFilmstripItemViewModel> items)
    {
        this.DateHeader = dateHeader;
        this.Items = [];
        this.Items.ReplaceAll(items);
    }

    /// <summary>Localized date section header (e.g. <c>12/12</c> or <c>Yesterday</c>).</summary>
    public string DateHeader { get; }

    /// <summary>Thumbnails sent on that date.</summary>
    public ObservableRangeList<PhotoFilmstripItemViewModel> Items { get; }
}

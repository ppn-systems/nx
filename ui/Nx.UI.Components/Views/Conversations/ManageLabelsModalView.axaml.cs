// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Avalonia.Controls;
using Avalonia.Data.Converters;

namespace Nx.UI.Components.Views.Conversations;

/// <summary>
/// Zalo-style Manage / Add / Edit Conversation Labels modal dialog.
/// </summary>
public sealed partial class ManageLabelsModalView : UserControl
{
    /// <summary>Picks the name of a swatch: the palette index first, then the eight color names in palette order.</summary>
    public static IMultiValueConverter ColorName { get; } =
        new FuncMultiValueConverter<object?, object?>(static values =>
        {
            object?[] all = [.. values];
            return all is [byte index, ..] && index + 1 < all.Length ? all[index + 1] : null;
        });

    /// <summary>Initializes a new <see cref="ManageLabelsModalView"/>.</summary>
    public ManageLabelsModalView() => this.InitializeComponent();
}

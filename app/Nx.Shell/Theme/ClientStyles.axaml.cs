// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Avalonia.Markup.Xaml;
using Avalonia.Styling;

namespace Nx.Shell.Theme;

/// <summary>The Nx palette and control styles of the chat client.</summary>
internal sealed partial class ClientStyles : Styles
{
    public ClientStyles() => AvaloniaXamlLoader.Load(this);
}

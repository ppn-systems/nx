// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Nx.Contracts.Omnichannel.Routing;
using Nx.UI.ViewModels.Workspace;

namespace Nx.UI.Components.Views.Conversations;

/// <summary>
/// The row of the customer list that says the own receive status and opens its details. It also starts the feature,
/// whether or not it is shown yet: the permission can come later.
/// </summary>
public sealed partial class AgentAvailabilityRowView : UserControl
{
    /// <summary>Initializes a new <see cref="AgentAvailabilityRowView"/>.</summary>
    public AgentAvailabilityRowView() => this.InitializeComponent();

    /// <summary>Whether the list shows no typed search.</summary>
    public static IValueConverter IsNotSearching { get; } = new FuncValueConverter<string?, bool>(string.IsNullOrWhiteSpace);

    /// <summary>The word of a status, from the status and the words of Available, Away and Locked.</summary>
    public static IMultiValueConverter StatusWord { get; } = new FuncMultiValueConverter<object?, string>(static values =>
    {
        List<object?> parts = [.. values];
        return parts is [AgentAvailability status, string available, string away, string locked]
            ? status switch
            {
                AgentAvailability.Available => available,
                AgentAvailability.Away => away,
                AgentAvailability.Locked => locked,
                _ => string.Empty,
            }
            : string.Empty;
    });

    /// <summary>
    /// How many of the team are available, from the format, that number and the size of the team. Nothing without a team,
    /// which a member who may not see it never has.
    /// </summary>
    public static IMultiValueConverter TeamCount { get; } = new FuncMultiValueConverter<object?, string>(static values =>
    {
        List<object?> parts = [.. values];
        return parts is [string format, int available, int all and > 0]
            ? string.Format(CultureInfo.InvariantCulture, format, available, all)
            : string.Empty;
    });

    /// <inheritdoc />
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        // Every account the list is given: the start happens once for each, and also while the row is hidden.
        (this.DataContext as WorkspaceViewModel)?.AgentAvailability.StartCommand.Execute(null);
    }
}

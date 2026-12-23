// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Text;
using Nx.UI.ViewModels.Workspace;

namespace Nx.UI.ViewModels.Shell;

/// <summary>
/// Server/account entry on the left navigation rail.
/// </summary>
public sealed partial class ServerRailItemViewModel : ObservableObject
{
    /// <summary>Initializes a new <see cref="ServerRailItemViewModel"/>.</summary>
    public ServerRailItemViewModel(
        string scopeKey,
        string initials,
        string organizationName,
        Action<string> onSelect)
    {
        this.ScopeKey = scopeKey;
        this.Initials = initials;
        this.OrganizationName = organizationName;
        this.SelectCommand = new RelayCommand(() => onSelect(this.ScopeKey));
    }

    /// <summary>Isolated per-(server, organization, account) scope key.</summary>
    public string ScopeKey { get; }

    /// <summary>Short 2-letter initials for the rail pill.</summary>
    public string Initials { get; }

    /// <summary>Organization name.</summary>
    public string OrganizationName { get; }

    /// <summary>The scope's workspace, which holds the logo; initials are shown without it.</summary>
    public WorkspaceViewModel? Workspace { get; init; }

    /// <summary>Whether this scope is currently active.</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>Combined mention + DM unread count for the red badge.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BadgeText))]
    [NotifyPropertyChangedFor(nameof(HasBadge))]
    public partial int BadgeCount { get; set; }

    /// <summary>Formatted badge text (<c>99+</c> cap).</summary>
    public string BadgeText => BadgeTextFormatter.FormatUnread(this.BadgeCount);

    /// <summary>True when the numeric badge should be displayed.</summary>
    public bool HasBadge => this.BadgeCount > 0;

    /// <summary>Command activating this server scope.</summary>
    public IRelayCommand SelectCommand { get; }
}

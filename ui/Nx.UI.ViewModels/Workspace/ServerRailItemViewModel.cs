// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Nx.UI.ViewModels.Workspace;

/// <summary>
/// Server/account entry on the left navigation rail.
/// </summary>
public sealed partial class ServerRailItemViewModel : ObservableObject
{
    /// <summary>Initializes a new <see cref="ServerRailItemViewModel"/>.</summary>
    public ServerRailItemViewModel(
        string scopeKey,
        string initials,
        string displayName,
        string organizationName,
        bool isShowcase,
        Action<string> onSelect)
    {
        this.ScopeKey = scopeKey;
        this.Initials = initials;
        this.DisplayName = displayName;
        this.OrganizationName = organizationName;
        this.IsShowcase = isShowcase;
        this.SelectCommand = new RelayCommand(() => onSelect(this.ScopeKey));
    }

    /// <summary>Isolated per-(server, org, account) scope key.</summary>
    public string ScopeKey { get; }

    /// <summary>Short 2-letter initials for the rail pill.</summary>
    public string Initials { get; }

    /// <summary>Server display name.</summary>
    public string DisplayName { get; }

    /// <summary>Organization name.</summary>
    public string OrganizationName { get; }

    /// <summary>True for the offline showcase scope.</summary>
    public bool IsShowcase { get; }

    /// <summary>Whether this scope is currently active.</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>Whether the Nalix WebSocket session is online.</summary>
    [ObservableProperty]
    public partial bool IsOnline { get; set; } = true;

    /// <summary>Combined mention + DM unread count for the red badge.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BadgeText))]
    [NotifyPropertyChangedFor(nameof(HasBadge))]
    public partial int BadgeCount { get; set; }

    /// <summary>True when there are plain channel unreads without mentions.</summary>
    [ObservableProperty]
    public partial bool HasPlainUnreadDot { get; set; }

    /// <summary>Formatted badge text (<c>99+</c> cap).</summary>
    public string BadgeText => this.BadgeCount > 99 ? "99+" : this.BadgeCount.ToString(CultureInfo.InvariantCulture);

    /// <summary>True when the numeric badge should be displayed.</summary>
    public bool HasBadge => this.BadgeCount > 0;

    /// <summary>Command activating this server scope.</summary>
    public IRelayCommand SelectCommand { get; }
}

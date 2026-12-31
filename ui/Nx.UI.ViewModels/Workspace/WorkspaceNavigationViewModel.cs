// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Nx.UI.Core.Workspace;

namespace Nx.UI.ViewModels.Workspace;

/// <summary>Where the user is: section, compact layout, open mobile screens, details pane and bottom bar.</summary>
public sealed partial class WorkspaceNavigationViewModel : ObservableObject
{
    // Where the conversation list of each section was scrolled to when it was left.
    private readonly Dictionary<WorkspaceSection, double> _listPositions = [];

    /// <summary>
    /// Ends once the view has drawn what it shows now. The view sets it; without one there is nothing to wait for.
    /// </summary>
    public Func<Task>? NextFrame { get; set; }

    /// <summary>Asks the view to scroll the conversation list to where this section was left.</summary>
    public event Action<double>? ListPositionRequested;

    /// <summary>The view tells how far the list of the shown section is scrolled, before it leaves the section.</summary>
    public void KeepListPosition(double position) => _listPositions[this.ActiveSection] = position;

    internal void RequestListPosition() => this.ListPositionRequested?.Invoke(_listPositions.GetValueOrDefault(this.ActiveSection));

    /// <summary>True when <see cref="ActiveSection"/> is <see cref="WorkspaceSection.Contacts"/>.</summary>
    public bool IsContactsSection => this.ActiveSection == WorkspaceSection.Contacts;

    /// <summary>Current workspace section (<see cref="WorkspaceSection.InternalChat"/>, <see cref="WorkspaceSection.Omnichannel"/>, <see cref="WorkspaceSection.Contacts"/>, or <see cref="WorkspaceSection.PersonalMe"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInternalChatSection))]
    [NotifyPropertyChangedFor(nameof(IsOmnichannelSection))]
    [NotifyPropertyChangedFor(nameof(IsContactsSection))]
    [NotifyPropertyChangedFor(nameof(IsPersonalMeSection))]
    [NotifyPropertyChangedFor(nameof(IsMeTab))]
    [NotifyPropertyChangedFor(nameof(IsCrmSection))]
    [NotifyPropertyChangedFor(nameof(IsMobileBottomBarVisible))]
    public partial WorkspaceSection ActiveSection { get; set; } = WorkspaceSection.InternalChat;

    /// <summary>True while a customer's record is open in the customers section.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMobileBottomBarVisible))]
    public partial bool IsCustomerRecordOpen { get; set; }

    /// <summary>True when <see cref="ActiveSection"/> is <see cref="WorkspaceSection.Crm"/>.</summary>
    public bool IsCrmSection => this.ActiveSection == WorkspaceSection.Crm;

    /// <summary>True when the right contextual details drawer is open.</summary>
    [ObservableProperty]
    public partial bool IsDetailsPaneOpen { get; set; } = true;

    /// <summary>True when running on a narrow mobile or compact viewport.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMobileBottomBarVisible))]
    public partial bool IsCompactLayout { get; set; }

    /// <summary>True on narrow/mobile viewports when the timeline screen is pushed onto the stack.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMobileBottomBarVisible))]
    public partial bool IsMobileConversationOpen { get; set; }

    /// <summary>True on narrow/mobile viewports when the full-screen room info screen is pushed over the timeline.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMobileBottomBarVisible))]
    public partial bool IsMobileDetailsOpen { get; set; }

    /// <summary>
    /// False while nobody can see this workspace: the app is not in front, another account is shown, or the lock,
    /// Settings, the choose-server screen or the privacy gate covers it. The shell says which.
    /// </summary>
    [ObservableProperty]
    public partial bool IsInView { get; set; } = true;

    /// <summary>True when <see cref="ActiveSection"/> is <see cref="WorkspaceSection.InternalChat"/>.</summary>
    public bool IsInternalChatSection => this.ActiveSection == WorkspaceSection.InternalChat;

    /// <summary>True when <see cref="ActiveSection"/> is <see cref="WorkspaceSection.Omnichannel"/>.</summary>
    public bool IsOmnichannelSection => this.ActiveSection == WorkspaceSection.Omnichannel;

    /// <summary>True when <see cref="ActiveSection"/> is <see cref="WorkspaceSection.PersonalMe"/>.</summary>
    public bool IsPersonalMeSection => this.ActiveSection == WorkspaceSection.PersonalMe;

    /// <summary>True on the Me page and on what it opens: the contacts have no tab of their own.</summary>
    public bool IsMeTab => this.IsPersonalMeSection || this.IsContactsSection;

    /// <summary>Where Back of the contacts leads: Me, or the chats when the menu of their list opened them.</summary>
    public WorkspaceSection ContactsOrigin { get; internal set; } = WorkspaceSection.PersonalMe;

    /// <summary>True when the mobile bottom tab bar should be visible.</summary>
    public bool IsMobileBottomBarVisible
        => this.IsCompactLayout
           && (!this.IsMobileConversationOpen || this.IsContactsSection || this.IsPersonalMeSection || this.IsCrmSection)
           && !this.IsMobileDetailsOpen
           && !(this.IsCrmSection && this.IsCustomerRecordOpen);
}

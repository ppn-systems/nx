// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Nx.Web.Components.StaffRecords.RecordFiles;
using Nx.Web.ViewModels.Screens.StaffRecords;

namespace Nx.Web.Components.StaffRecords;

/// <summary>The tabs of the page of a staff record: one component each, listed here and nowhere else.</summary>
public static class StaffRecordTabs
{
    /// <summary>One tab.</summary>
    /// <param name="Key">The part of the address, empty for the first tab.</param>
    /// <param name="Id">The part of the element id.</param>
    /// <param name="LabelKey">The localization key of the label.</param>
    /// <param name="Component">The component, which takes a <c>Screen</c> parameter.</param>
    public sealed record Tab(
        string Key,
        string Id,
        string LabelKey,
        [property: DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)]
        [param: DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)]
        Type Component);

    /// <summary>Gets the tabs in the order shown.</summary>
    public static IReadOnlyList<Tab> All { get; } =
    [
        new(StaffAddresses.PersonalTab, "personal", "Staff_Tab_Personal", typeof(StaffPersonalTab)),
        new(StaffAddresses.WorkTab, "work", "Staff_Tab_Work", typeof(StaffWorkTab)),
        new(StaffAddresses.ContractsTab, "contracts", "Staff_Tab_Contracts", typeof(StaffContractsTab)),
        new(StaffAddresses.PayTab, "pay", "Staff_Tab_Pay", typeof(StaffPayTab)),
        new(StaffAddresses.HistoryTab, "history", "Staff_Tab_History", typeof(StaffHistoryTab)),
        new(StaffAddresses.FilesTab, "files", "Staff_Tab_Files", typeof(StaffFilesTab)),
        new(StaffAddresses.SignInTab, "sign-in", "Staff_Tab_SignIn", typeof(StaffSignInTab)),
    ];

    /// <summary>Returns the tab of <paramref name="key"/>, or the first one.</summary>
    public static Tab Find(string? key) => All.FirstOrDefault(t => t.Key == (key ?? string.Empty)) ?? All[0];
}

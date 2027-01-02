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
    /// <param name="OldKeys">The keys of earlier addresses whose part this tab now holds.</param>
    public sealed record Tab(
        string Key,
        string Id,
        string LabelKey,
        [property: DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)]
        [param: DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)]
        Type Component,
        params string[] OldKeys);

    /// <summary>The old address of the devices page.</summary>
    public const string OldDevicesKey = "sessions";

    /// <summary>Gets the tabs in the order shown.</summary>
    public static IReadOnlyList<Tab> All { get; } =
    [
        new(StaffRoutes.PersonalTab, "personal", "Staff_Tab_Profile", typeof(StaffProfileTab), StaffRoutes.WorkTab),
        new(StaffRoutes.ContractsTab, "contracts", "Staff_Tab_ContractsPay", typeof(StaffContractsPayTab), StaffRoutes.PayTab),
        new(StaffRoutes.HistoryTab, "history", "Staff_Tab_History", typeof(StaffHistoryTab)),
        new(StaffRoutes.FilesTab, "files", "Staff_Tab_Files", typeof(StaffFilesTab)),
        new(StaffRoutes.SignInTab, "sign-in", "Staff_Tab_SignIn", typeof(StaffSignInTab), OldDevicesKey),
    ];

    /// <summary>Returns the tab that holds <paramref name="key"/>, or the first one.</summary>
    public static Tab Find(string? key)
        => All.FirstOrDefault(t => t.Key == (key ?? string.Empty) || t.OldKeys.Contains(key, StringComparer.Ordinal)) ?? All[0];
}

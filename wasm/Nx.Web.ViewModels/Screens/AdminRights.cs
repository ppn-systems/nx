// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens;

/// <summary>Combinations of permission nodes more than one screen asks about.</summary>
public static class AdminRights
{
    /// <summary>
    /// Returns whether the caller sees the administrative list of accounts, by the rule of the server: the right to read
    /// members, and to change or lock them.
    /// </summary>
    public static bool CanListAccounts(Func<string, bool> can)
    {
        ArgumentNullException.ThrowIfNull(can);
        return can(AdminPermissions.MemberRead) && (can(AdminPermissions.MemberUpdate) || can(AdminPermissions.MemberDisable));
    }

    /// <summary>Returns whether the caller reads staff records.</summary>
    public static bool CanReadStaffRecords(Func<string, bool> can)
    {
        ArgumentNullException.ThrowIfNull(can);
        return can(AdminPermissions.StaffRecordRead);
    }

    /// <summary>Returns whether the caller changes staff records; managing works only together with reading.</summary>
    public static bool CanManageStaffRecords(Func<string, bool> can)
        => CanReadStaffRecords(can) && can(AdminPermissions.StaffRecordManage);
}

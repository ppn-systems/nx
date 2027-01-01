// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Reflection;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.Tests;

/// <summary>
/// Every node the portal knows but those of staff records, which turn the members page into the employees. A test of
/// the accounts signs in with these.
/// </summary>
internal static class EveryPermission
{
    public static string[] ButStaffRecords { get; } =
    [
        .. typeof(AdminPermissions)
            .GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            .Where(static f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(static f => (string)f.GetRawConstantValue()!)
            .Where(static node => !node.StartsWith("staff.", StringComparison.Ordinal)),
    ];
}

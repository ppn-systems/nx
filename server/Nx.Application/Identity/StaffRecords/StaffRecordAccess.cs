// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Abstractions.Context;
using Nx.Domain.Identity.Roles;

namespace Nx.Application.Identity.StaffRecords;

/// <summary>Who may do what with staff records; managing and revealing work only together with reading.</summary>
internal static class StaffRecordAccess
{
    public static bool MayRead(RequestContext context) => context.Permissions.HasPermission(Permissions.StaffRecordRead);

    public static bool MayManage(RequestContext context)
        => MayRead(context) && context.Permissions.HasPermission(Permissions.StaffRecordManage);

    public static bool MayReveal(RequestContext context)
        => MayRead(context) && context.Permissions.HasPermission(Permissions.StaffRecordReveal);
}

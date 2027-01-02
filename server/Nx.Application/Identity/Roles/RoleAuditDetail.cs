// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Contracts.Identity.Audit;
using Nx.Domain.Identity.Audit;

namespace Nx.Application.Identity.Roles;

/// <summary>The detail of the audit rows of roles.</summary>
internal static class RoleAuditDetail
{
    public static string RoleUpserted(
        string slug,
        short priority,
        IReadOnlyList<string> permissions,
        IReadOnlyList<string> inherits)
        => AuditDetailJson.Write(w =>
        {
            w.WriteString(AuditDetailKeys.Slug, slug);
            w.WriteNumber(AuditDetailKeys.Priority, priority);
            AuditDetailJson.WriteWords(w, AuditDetailKeys.Permissions, permissions);
            AuditDetailJson.WriteWords(w, AuditDetailKeys.Inherits, inherits);
        });

    public static string RoleDeleted(string slug)
        => AuditDetailJson.Write(w => w.WriteString(AuditDetailKeys.Slug, slug));

    public static string MemberRoles(IReadOnlyList<string> roleSlugs)
        => AuditDetailJson.Write(w => AuditDetailJson.WriteWords(w, AuditDetailKeys.Roles, roleSlugs));
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Identity.Roles;

/// <summary>Organization roles, role assignments and the permission epoch they move.</summary>
internal static class OrganizationRoleSql
{
    private const string RoleColumns =
        "organization_id, id, slug, display_name, priority, authority_tier, is_system, permissions, inherits, created_at, revision";

    /// <summary>
    /// Set-based system-role seed. Permissions and inherits travel as one newline-joined text per role
    /// (the store rejects any node containing a newline before encoding).
    /// </summary>
    public const string EnsureSystemRoles =
        """
        INSERT INTO organization_role (
            organization_id, id, slug, display_name, priority, authority_tier, is_system, permissions, inherits, created_at)
        SELECT $1::uuid, r.id, r.slug, r.display_name, r.priority, r.authority_tier, true,
               string_to_array(r.permissions, E'\n'), string_to_array(r.inherits, E'\n'), r.created_at
        FROM unnest($2::uuid[], $3::text[], $4::text[], $5::smallint[], $6::smallint[], $7::text[], $8::text[], $9::timestamptz[])
            AS r(id, slug, display_name, priority, authority_tier, permissions, inherits, created_at)
        ON CONFLICT (organization_id, slug) DO UPDATE
            SET permissions = EXCLUDED.permissions,
                inherits = EXCLUDED.inherits,
                revision = EXCLUDED.revision
            WHERE organization_role.is_system
              AND (organization_role.permissions, organization_role.inherits) IS DISTINCT FROM (EXCLUDED.permissions, EXCLUDED.inherits)
        -- xmax <> 0 on the returned row means the conflict branch updated it; rows left alone by the WHERE clause return nothing.
        RETURNING id, (xmax <> 0) AS grants_changed;
        """;

    /// <summary>Bumps <c>permission_epoch</c> of every member assigned any role whose grants were just synced.</summary>
    public const string BumpEpochForRolesHolders =
        """
        UPDATE member
        SET permission_epoch = permission_epoch + 1
        WHERE organization_id = $1
          AND id IN (SELECT member_id FROM member_role WHERE organization_id = $1 AND role_id = ANY($2::uuid[]));
        """;

    public const string ListOrganizationRoles =
        $"""
        SELECT {RoleColumns}
        FROM organization_role
        WHERE organization_id = $1
        ORDER BY priority DESC, slug ASC;
        """;

    public const string ListMemberRoleAssignments =
        """
        SELECT r.organization_id, r.id, r.slug, r.display_name, r.priority, r.authority_tier, r.is_system, r.permissions, r.inherits, r.created_at, r.revision, mr.expires_at
        FROM member_role mr
        INNER JOIN organization_role r
            ON r.organization_id = mr.organization_id AND r.id = mr.role_id
        WHERE mr.organization_id = $1 AND mr.member_id = $2
        ORDER BY r.priority DESC, r.slug ASC;
        """;

    public const string ListMemberRoleAssignmentsForMembers =
        """
        SELECT r.organization_id, r.id, r.slug, r.display_name, r.priority, r.authority_tier, r.is_system, r.permissions, r.inherits, r.created_at, r.revision, mr.expires_at, mr.member_id
        FROM member_role mr
        INNER JOIN organization_role r
            ON r.organization_id = mr.organization_id AND r.id = mr.role_id
        WHERE mr.organization_id = $1::uuid AND mr.member_id = ANY($2::uuid[])
        ORDER BY mr.member_id ASC, r.priority DESC, r.slug ASC;
        """;

    /// <summary>
    /// Held until commit by every transaction that changes the organization's roles or assignments, or writes a summary
    /// computed from them: what such a transaction read is still committed when it writes. Taken before the owner lock and
    /// any other row lock.
    /// </summary>
    public const string LockPermissionWrites =
        """
        SELECT pg_advisory_xact_lock(hashtextextended('member-permissions:' || $1::text, 0));
        """;

    /// <summary>
    /// The stamp of the catalog (see <c>RoleCatalogStamp</c>). A statement of its own after
    /// <see cref="LockPermissionWrites"/>, so its snapshot holds every role committed before the lock was granted.
    /// </summary>
    public const string ReadRoleCatalogStamp =
        """
        SELECT count(*)::integer, COALESCE(max(revision), 0)
        FROM organization_role
        WHERE organization_id = $1;
        """;

    // A null summary keeps the stored column.
    public const string UpdateMemberRoleSummariesAndBumpEpoch =
        """
        UPDATE member AS m
        SET organization_role = COALESCE(u.summary_role, m.organization_role),
            capabilities = COALESCE(u.summary_capabilities, m.capabilities),
            permission_epoch = m.permission_epoch + 1
        FROM unnest($2::uuid[], $3::smallint[], $4::integer[]) AS u(member_id, summary_role, summary_capabilities)
        WHERE m.organization_id = $1::uuid AND m.id = u.member_id
        RETURNING m.id, m.permission_epoch;
        """;

    public const string ListMembersByRoles =
        """
        SELECT DISTINCT member_id
        FROM member_role
        WHERE organization_id = $1
          AND role_id = ANY($2)
          AND (expires_at IS NULL OR expires_at > $3);
        """;

    // A taken slug returns no row: a creation never overwrites.
    public const string InsertCustomOrganizationRole =
        $"""
        INSERT INTO organization_role (
            organization_id, id, slug, display_name, priority, authority_tier, is_system, permissions, inherits, created_at)
        VALUES ($1, $2, $3, $4, $5, $6, false, $7, $8, $9)
        ON CONFLICT (organization_id, slug) DO NOTHING
        RETURNING {RoleColumns};
        """;

    // $10 is the revision the change was based on. A role that was written since, or is gone, returns no row.
    public const string UpdateCustomOrganizationRole =
        $"""
        UPDATE organization_role
        SET display_name = $3,
            priority = $4,
            authority_tier = $5,
            permissions = $6,
            inherits = $7,
            revision = nextval('organization_role_revision_seq')
        WHERE organization_id = $1 AND slug = $2 AND is_system = false AND revision = $8
        RETURNING {RoleColumns};
        """;

    public const string DeleteCustomOrganizationRole =
        """
        DELETE FROM organization_role
        WHERE organization_id = $1 AND slug = $2 AND is_system = false AND revision = $3;
        """;

    public const string DeleteMemberRoles =
        """
        DELETE FROM member_role
        WHERE organization_id = $1 AND member_id = $2;
        """;

    public const string InsertMemberRoles =
        """
        INSERT INTO member_role (organization_id, member_id, role_id, assigned_at, expires_at)
        SELECT $1::uuid, $2::uuid, a.role_id, $3::timestamptz, a.expires_at
        FROM unnest($4::uuid[], $5::timestamptz[]) AS a(role_id, expires_at)
        ON CONFLICT (organization_id, member_id, role_id) DO UPDATE SET
            expires_at = EXCLUDED.expires_at;
        """;

    // $1 organization, $2 owner role slug, $3 now. Locks every active owner row (id order) so concurrent disables serialize.
    // The second column is true when the member's owner role has no expiry.
    public const string LockActiveOwners =
        $"""
        SELECT m.id,
               EXISTS (
                   SELECT 1
                   FROM member_role pr
                   INNER JOIN organization_role o ON o.organization_id = pr.organization_id AND o.id = pr.role_id
                   WHERE pr.organization_id = m.organization_id AND pr.member_id = m.id
                     AND o.slug = $2 AND pr.expires_at IS NULL)
        FROM member m
        WHERE m.organization_id = $1 AND m.status = {MemberStatusActive}
          AND EXISTS (
              SELECT 1
              FROM member_role mr
              INNER JOIN organization_role r ON r.organization_id = mr.organization_id AND r.id = mr.role_id
              WHERE mr.organization_id = m.organization_id AND mr.member_id = m.id
                AND r.slug = $2 AND (mr.expires_at IS NULL OR mr.expires_at > $3))
        ORDER BY m.id
        FOR UPDATE OF m;
        """;
}

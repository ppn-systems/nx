// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Infrastructure.Persistence.Omnichannel;

/// <summary>Statements of the steps of deals. Every statement is scoped by <c>organization_id</c>.</summary>
internal static class DealStageSql
{
    // Every write of the steps of one organization holds this to the end of its transaction, so the limit of active steps,
    // the last one and the first ones are decided one at a time. The text is keyed by organization_id.
    internal const string LockStages = """
        SELECT pg_advisory_xact_lock(hashtextextended('omni_deal_stage.organization_id:' || ($1::uuid)::text, 0));
        """;

    // The shared side of LockStages, for a write that holds deal rows and must not meet a write of the steps.
    internal const string ShareStages = """
        SELECT pg_advisory_xact_lock_shared(hashtextextended('omni_deal_stage.organization_id:' || ($1::uuid)::text, 0));
        """;

    internal const string HasStages = """
        SELECT EXISTS (SELECT 1 FROM omni_deal_stage WHERE organization_id = $1);
        """;

    // $2 ids, $3 names, $4 colors, $5 now; run under LockStages.
    internal const string InsertDefaults = """
        INSERT INTO omni_deal_stage (organization_id, id, name, color_argb, sort_order, created_at, updated_at)
        SELECT $1, d.id, d.name, d.color, (d.position - 1)::int, $5, $5
        FROM unnest($2::uuid[], $3::text[], $4::bigint[]) WITH ORDINALITY AS d(id, name, color, position)
        WHERE NOT EXISTS (SELECT 1 FROM omni_deal_stage WHERE organization_id = $1);
        """;

    internal const string ListActive = """
        SELECT id, name, color_argb, sort_order, archived
        FROM omni_deal_stage
        WHERE organization_id = $1 AND NOT archived
        ORDER BY sort_order, id;
        """;

    internal const string ListAll = """
        SELECT id, name, color_argb, sort_order, archived
        FROM omni_deal_stage
        WHERE organization_id = $1
        ORDER BY archived, sort_order, id;
        """;

    internal const string GetLocked = """
        SELECT id, name, color_argb, sort_order, archived
        FROM omni_deal_stage
        WHERE organization_id = $1 AND id = $2
        FOR NO KEY UPDATE;
        """;

    internal const string CountActive = """
        SELECT count(*)
        FROM omni_deal_stage
        WHERE organization_id = $1 AND NOT archived;
        """;

    internal const string Insert = """
        INSERT INTO omni_deal_stage (organization_id, id, name, color_argb, sort_order, created_at, updated_at)
        VALUES ($1, $2, $3, $4, COALESCE((SELECT max(sort_order) + 1 FROM omni_deal_stage WHERE organization_id = $1), 0), $5, $5);
        """;

    internal const string Update = """
        UPDATE omni_deal_stage
        SET name = $3, color_argb = $4, updated_at = $5
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string SetArchived = """
        UPDATE omni_deal_stage
        SET archived = $3, updated_at = $4
        WHERE organization_id = $1 AND id = $2;
        """;

    // $2 step ids in their new order, $3 now.
    internal const string Reorder = """
        UPDATE omni_deal_stage AS s
        SET sort_order = (o.position - 1)::int, updated_at = $3
        FROM unnest($2::uuid[]) WITH ORDINALITY AS o(id, position)
        WHERE s.organization_id = $1 AND s.id = o.id;
        """;
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Infrastructure.Persistence.Omnichannel.Deals;

/// <summary>
/// Statements of the steps of deals. Every statement is scoped by <c>organization_id</c>. A pipeline's key is the value its
/// steps store: nothing for the first pipeline, its id for every other.
/// </summary>
internal static class DealStageSql
{
    // Every write of the steps and pipelines of one organization holds this to the end of its transaction, so the limits, the
    // last step and the first ones are decided one at a time. The text is keyed by organization_id.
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

    // The steps of a new pipeline: $2 ids, $3 names, $4 colors, $5 now, $6 pipeline.
    internal const string InsertPipelineDefaults = """
        INSERT INTO omni_deal_stage (organization_id, id, name, color_argb, sort_order, created_at, updated_at, pipeline_id)
        SELECT $1, d.id, d.name, d.color, (d.position - 1)::int, $5, $5, $6
        FROM unnest($2::uuid[], $3::text[], $4::bigint[]) WITH ORDINALITY AS d(id, name, color, position);
        """;

    // $2 whether archived ones are wanted.
    internal const string ListDefault = $"""
        SELECT s.id, s.name, s.color_argb, s.sort_order, s.archived, p.id
        FROM omni_deal_pipeline AS p
        JOIN omni_deal_stage AS s ON s.organization_id = $1 AND {DealSqlColumns.StageOfPipeline}
        WHERE p.organization_id = $1 AND p.is_default AND ($2::boolean OR NOT s.archived)
        ORDER BY s.archived, s.sort_order, s.id;
        """;

    // Every step with the pipeline it belongs to.
    internal const string ListEvery = $"""
        SELECT s.id, s.name, s.color_argb, s.sort_order, s.archived, p.id
        FROM omni_deal_pipeline AS p
        JOIN omni_deal_stage AS s ON s.organization_id = $1 AND {DealSqlColumns.StageOfPipeline}
        WHERE p.organization_id = $1
        ORDER BY s.archived, s.sort_order, s.id;
        """;

    // $2 the step. Locks it; the pipeline comes with it.
    internal const string GetLocked = $"""
        SELECT s.id, s.name, s.color_argb, s.sort_order, s.archived, p.id, p.owner_member_id, p.archived, s.pipeline_id
        FROM omni_deal_stage AS s
        JOIN omni_deal_pipeline AS p ON p.organization_id = $1 AND {DealSqlColumns.StageOfPipeline}
        WHERE s.organization_id = $1 AND s.id = $2
        FOR NO KEY UPDATE OF s;
        """;

    // $2 the key of a pipeline.
    internal const string ListActiveIds = """
        SELECT id
        FROM omni_deal_stage
        WHERE organization_id = $1 AND pipeline_id IS NOT DISTINCT FROM $2::uuid AND NOT archived
        ORDER BY sort_order, id;
        """;

    internal const string CountActive = """
        SELECT count(*)
        FROM omni_deal_stage
        WHERE organization_id = $1 AND pipeline_id IS NOT DISTINCT FROM $2::uuid AND NOT archived;
        """;

    // $6 the key of the pipeline.
    internal const string Insert = """
        INSERT INTO omni_deal_stage (organization_id, id, name, color_argb, sort_order, created_at, updated_at, pipeline_id)
        VALUES ($1, $2, $3, $4, COALESCE((SELECT max(sort_order) + 1 FROM omni_deal_stage WHERE organization_id = $1 AND pipeline_id IS NOT DISTINCT FROM $6::uuid), 0), $5, $5, $6);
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

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Infrastructure.Persistence.Omnichannel.Inbox;
using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Omnichannel.Deals;

/// <summary>
/// Statements of the pipelines of deals. Every statement is scoped by <c>organization_id</c>; writes run under
/// <c>DealStageSql.LockStages</c>.
/// </summary>
internal static class DealPipelineSql
{
    internal const string HasFirst = """
        SELECT EXISTS (SELECT 1 FROM omni_deal_pipeline WHERE organization_id = $1 AND is_first);
        """;

    internal const string GetDefaultId = """
        SELECT id FROM omni_deal_pipeline WHERE organization_id = $1 AND is_default;
        """;

    // $2 id, $3 name, $4 now. Whoever comes second waits for the first and writes nothing.
    internal const string InsertFirst = """
        INSERT INTO omni_deal_pipeline (organization_id, id, name, name_scope, for_everybody, is_first, is_default, created_at, updated_at)
        VALUES ($1, $2, $3, '00000000-0000-0000-0000-000000000000'::uuid, true, true, true, $4, $4)
        ON CONFLICT DO NOTHING;
        """;

    // $2 whether archived ones are wanted, $3 member, $4 they assign conversations. Those the member may use or change, and
    // those that stand on a customer. The archived ones come last, the latest first.
    internal const string List = $"""
        SELECT {DealSqlColumns.Pipeline}, {DealSqlColumns.PipelineUsable}
        FROM omni_deal_pipeline AS p
        WHERE p.organization_id = $1 AND ($2::boolean OR NOT p.archived)
          AND ({DealSqlColumns.PipelineUsable}
               OR EXISTS (SELECT 1
                          FROM omni_deal_stage AS s
                          JOIN omni_deal AS d ON d.organization_id = $1 AND d.stage_id = s.id
                          WHERE s.organization_id = $1 AND {DealSqlColumns.StageOfPipeline}))
        ORDER BY p.archived, CASE WHEN p.archived THEN p.updated_at END DESC, p.sort_order, p.id;
        """;

    // $2 pipeline ids.
    internal const string ListMembers = """
        SELECT pipeline_id, member_id
        FROM omni_deal_pipeline_member
        WHERE organization_id = $1 AND pipeline_id = ANY($2::uuid[])
        ORDER BY pipeline_id, member_id;
        """;

    // $2 pipeline, $3 member, $4 they assign conversations. Whether they may put a customer into it comes with the row.
    internal const string Get = $"""
        SELECT {DealSqlColumns.Pipeline}, {DealSqlColumns.PipelineUsable}
        FROM omni_deal_pipeline AS p
        WHERE p.organization_id = $1 AND p.id = $2;
        """;

    // $2 pipeline. The row lock makes a deal that is being opened in the pipeline wait and look again.
    internal const string Lock = """
        SELECT id
        FROM omni_deal_pipeline
        WHERE organization_id = $1 AND id = $2
        FOR NO KEY UPDATE;
        """;

    internal const string CountActive = """
        SELECT count(*)
        FROM omni_deal_pipeline
        WHERE organization_id = $1 AND NOT archived;
        """;

    internal const string CountOwned = """
        SELECT count(*)
        FROM omni_deal_pipeline
        WHERE organization_id = $1 AND owner_member_id = $2 AND NOT archived;
        """;

    // $2 id, $3 name, $4 name scope, $5 owner (NULL = shared), $6 for everybody, $7 now.
    internal const string Insert = """
        INSERT INTO omni_deal_pipeline (organization_id, id, name, name_scope, owner_member_id, for_everybody, sort_order, created_at, updated_at)
        VALUES ($1, $2, $3, $4, $5, $6, COALESCE((SELECT max(sort_order) + 1 FROM omni_deal_pipeline WHERE organization_id = $1), 0), $7, $7);
        """;

    // $3 name, $4 name scope (NULL keeps), $5 for everybody, $6 now.
    internal const string Update = """
        UPDATE omni_deal_pipeline
        SET name = $3, name_scope = COALESCE($4::uuid, name_scope), for_everybody = $5, updated_at = $6
        WHERE organization_id = $1 AND id = $2;
        """;

    // $3 archived, $4 name scope (NULL keeps), $5 now.
    internal const string SetArchived = """
        UPDATE omni_deal_pipeline
        SET archived = $3, name_scope = COALESCE($4::uuid, name_scope), updated_at = $5
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string ClearDefault = """
        UPDATE omni_deal_pipeline
        SET is_default = false, updated_at = $2
        WHERE organization_id = $1 AND is_default;
        """;

    internal const string SetDefault = """
        UPDATE omni_deal_pipeline
        SET is_default = true, updated_at = $3
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string DeleteMembers = """
        DELETE FROM omni_deal_pipeline_member
        WHERE organization_id = $1 AND pipeline_id = $2;
        """;

    // $2 pipeline, $3 member ids. Only members of the organization who were not erased are written.
    internal const string InsertMembers = """
        INSERT INTO omni_deal_pipeline_member (organization_id, pipeline_id, member_id)
        SELECT $1, $2, m.id
        FROM member AS m
        WHERE m.organization_id = $1 AND m.id = ANY($3::uuid[]) AND m.erased_at IS NULL;
        """;

    // $2 step. Its pipeline, whether it may be used by the member, and the step's and pipeline's state. $3 member, $4 they
    // assign conversations. The share lock makes an archive of the step wait.
    internal const string LockStageForDeal = $"""
        SELECT p.id, s.archived, p.archived, {DealSqlColumns.PipelineUsable}
        FROM omni_deal_stage AS s
        JOIN omni_deal_pipeline AS p ON p.organization_id = $1 AND {DealSqlColumns.StageOfPipeline}
        WHERE s.organization_id = $1 AND s.id = $2
        FOR SHARE OF s;
        """;

    // $2 pipeline. The ids of its open deals move to the step $3 at $4.
    internal const string MoveOpenDeals = $"""
        UPDATE omni_deal
        SET stage_id = $3, changed_at = $4, version = version + 1
        WHERE organization_id = $1 AND outcome = {DealOutcomeOpen} AND stage_id IN (
            SELECT s.id
            FROM omni_deal_pipeline AS p
            JOIN omni_deal_stage AS s ON s.organization_id = $1 AND {DealSqlColumns.StageOfPipeline}
            WHERE p.organization_id = $1 AND p.id = $2)
        RETURNING id;
        """;

    internal const string CountOpenDeals = $"""
        SELECT count(*)
        FROM omni_deal_pipeline AS p
        JOIN omni_deal_stage AS s ON s.organization_id = $1 AND {DealSqlColumns.StageOfPipeline}
        JOIN omni_deal AS d ON d.organization_id = $1 AND d.stage_id = s.id AND d.outcome = {DealOutcomeOpen}
        WHERE p.organization_id = $1 AND p.id = $2;
        """;

    // $2 owner, NULL for the shared ones.
    internal const string ListActiveIds = """
        SELECT id
        FROM omni_deal_pipeline
        WHERE organization_id = $1 AND owner_member_id IS NOT DISTINCT FROM $2::uuid AND NOT archived
        ORDER BY sort_order, id;
        """;

    // $2 ids in their new order, $3 now.
    internal const string Reorder = """
        UPDATE omni_deal_pipeline AS p
        SET sort_order = (o.position - 1)::int, updated_at = $3
        FROM unnest($2::uuid[]) WITH ORDINALITY AS o(id, position)
        WHERE p.organization_id = $1 AND p.id = o.id;
        """;

    // $2 member, $3 pipeline. As DealSql.HasUnseenOpenDealsOfStage, over the steps of the pipeline.
    internal const string HasUnseenOpenDeals = $"""
        SELECT EXISTS (
            SELECT 1
            FROM omni_deal_pipeline AS p
            JOIN omni_deal_stage AS s ON s.organization_id = $1 AND {DealSqlColumns.StageOfPipeline}
            JOIN omni_deal AS d ON d.organization_id = $1 AND d.stage_id = s.id AND d.outcome = {DealOutcomeOpen}
            JOIN omni_contact AS ct ON ct.organization_id = $1 AND ct.id = d.contact_id
            WHERE p.organization_id = $1 AND p.id = $3
              AND NOT COALESCE({ContactVisibilitySqlColumns.VisibleContact}, false));
        """;

    // Erasure of a member ($2): their pipelines become shared ones nobody but managers may use, with the name kept.
    // The name scope stays too: the erasure must neither fail nor rename, so one of these may have the name of a shared
    // pipeline. Renaming or restoring it moves it to the shared names, which are then checked.
    internal const string ReleaseOwned = """
        UPDATE omni_deal_pipeline
        SET owner_member_id = NULL, for_everybody = false, updated_at = $3
        WHERE organization_id = $1 AND owner_member_id = $2;
        """;

    internal const string DeleteMemberships = """
        DELETE FROM omni_deal_pipeline_member
        WHERE organization_id = $1 AND member_id = $2;
        """;
}

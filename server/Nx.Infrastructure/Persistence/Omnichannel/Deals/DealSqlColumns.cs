// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Infrastructure.Persistence.Omnichannel.Deals;

/// <summary>The columns of a deal, in the order <c>DealSessionQueries.ReadAsync</c> reads them, and how steps and pipelines join.</summary>
internal static class DealSqlColumns
{
    internal const string Pipeline = """
        p.id, p.name, p.sort_order, p.archived, p.owner_member_id, p.for_everybody, p.is_first, p.is_default
        """;

    // A step "s" belongs to a pipeline "p". A step stored without one belongs to the organization's first pipeline, and the
    // steps of that pipeline are always stored so.
    internal const string StageOfPipeline = """
        (s.pipeline_id = p.id OR (s.pipeline_id IS NULL AND p.is_first))
        """;

    // Member "p" may use the pipeline: they assign conversations ($4), it is theirs ($3), or it is shared with them.
    internal const string PipelineUsable = """
        ($4::boolean OR COALESCE(p.owner_member_id = $3::uuid, false) OR (p.owner_member_id IS NULL AND (p.for_everybody OR EXISTS (
            SELECT 1 FROM omni_deal_pipeline_member AS pm
            WHERE pm.organization_id = $1 AND pm.pipeline_id = p.id AND pm.member_id = $3::uuid))))
        """;

    internal const string Deal = """
        id, contact_id, stage_id, need, amount, outcome, lost_reason, opened_by, channel_account_id, opened_at, changed_at, closed_at, closed_by, version
        """;
}

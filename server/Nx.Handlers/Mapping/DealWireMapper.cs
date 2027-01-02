// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Domain.Omnichannel.Deals;

namespace Nx.Handlers.Mapping;

/// <summary>Maps deals, their steps and their pipelines to the wire.</summary>
internal static class DealWireMapper
{
    public static DealWire ToWire(DealRecord deal)
    {
        ArgumentNullException.ThrowIfNull(deal);
        return new DealWire
        {
            DealId = deal.Id,
            ContactId = deal.ContactId,
            StageId = deal.StageId,
            Need = deal.Need,
            Amount = deal.Amount ?? DealWire.NoAmount,
            Outcome = deal.Outcome,
            LostReason = deal.LostReason,
            OpenedByMemberId = deal.OpenedBy ?? Guid.Empty,
            ChannelAccountId = deal.ChannelAccountId,
            OpenedAtUnixMs = deal.OpenedAt.ToUnixTimeMilliseconds(),
            ChangedAtUnixMs = deal.ChangedAt.ToUnixTimeMilliseconds(),
            ClosedAtUnixMs = deal.ClosedAt?.ToUnixTimeMilliseconds() ?? 0,
            ClosedByMemberId = deal.ClosedBy ?? Guid.Empty,
            Version = deal.Version,
        };
    }

    public static DealWire[] ToWire(IReadOnlyList<DealRecord> deals)
    {
        ArgumentNullException.ThrowIfNull(deals);
        return [.. deals.Select(static deal => ToWire(deal))];
    }

    public static DealStageWire[] ToWire(IReadOnlyList<DealStageRecord> stages)
    {
        ArgumentNullException.ThrowIfNull(stages);
        return
        [
            .. stages.Select(static stage => new DealStageWire
            {
                StageId = stage.Id,
                Name = stage.Name,
                ColorArgb = stage.ColorArgb,
                SortOrder = stage.SortOrder,
                IsArchived = stage.Archived,
                PipelineId = stage.PipelineId,
            }),
        ];
    }

    public static DealPipelineWire[] ToWire(IReadOnlyList<DealPipelineRecord> pipelines)
    {
        ArgumentNullException.ThrowIfNull(pipelines);
        return
        [
            .. pipelines.Select(static pipeline => new DealPipelineWire
            {
                PipelineId = pipeline.Id,
                Name = pipeline.Name,
                SortOrder = pipeline.SortOrder,
                IsArchived = pipeline.Archived,
                OwnerMemberId = pipeline.OwnerMemberId,
                ForEverybody = pipeline.ForEverybody,
                MemberIds = [.. pipeline.MemberIds],
                IsDefault = pipeline.IsDefault,
                CanUse = pipeline.CanUse,
                CanChange = pipeline.CanChange,
                Stages = ToWire(pipeline.Stages),
            }),
        ];
    }
}

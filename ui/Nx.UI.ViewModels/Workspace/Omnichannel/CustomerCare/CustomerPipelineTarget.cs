// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.UI.Core.Omnichannel;

namespace Nx.UI.ViewModels.Workspace.Omnichannel.CustomerCare;

/// <summary>A pipeline a deal can go to, and the step it starts on there.</summary>
/// <param name="PipelineId">The pipeline.</param>
/// <param name="Name">Its name.</param>
/// <param name="StageId">Its first step.</param>
public sealed record CustomerPipelineTarget(Guid PipelineId, string Name, Guid StageId)
{
    /// <summary>The other pipelines the member may use, for a deal on <paramref name="stageId"/>.</summary>
    internal static IReadOnlyList<CustomerPipelineTarget> For(CustomerStageCatalog catalog, Guid stageId)
    {
        Guid current = catalog.PipelineOf(stageId);
        List<CustomerPipelineTarget> targets = [];
        foreach (CustomerPipeline pipeline in catalog.Active.Where(p => p.CanUse && p.PipelineId != current))
        {
            if (CustomerStageCatalog.StagesOf(pipeline) is [CustomerDealStage first, ..])
            {
                targets.Add(new(pipeline.PipelineId, pipeline.Name, first.StageId));
            }
        }

        return targets;
    }
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using Microsoft.Extensions.Localization;
using Nx.Socket.Omnichannel.Customers;
using Nx.Web.ViewModels.Screens.Crm;
using Nx.Web.ViewModels.Text;

namespace Nx.Web.Components.Crm;

/// <summary>The one way the portal names a pipeline, and a step beside it.</summary>
public static class DealPipelineText
{
    /// <summary>
    /// A shared pipeline by its name; somebody else's with its owner; the member's own marked as such when another
    /// listed one has the same name; an archived one marked as such.
    /// </summary>
    public static string Name(IStringLocalizer<Strings> text, DealPipelineSnapshot pipeline, DealPipelineCatalog listed, MemberNames names)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(pipeline);
        ArgumentNullException.ThrowIfNull(listed);
        ArgumentNullException.ThrowIfNull(names);
        string name = pipeline.Name;
        if (pipeline.OwnerMemberId != Guid.Empty)
        {
            if (pipeline.OwnerMemberId != listed.Me)
            {
                name = $"{name} ({names.NameOf(pipeline.OwnerMemberId) ?? text["Pipeline_AMember"].Value})";
            }
            else
            {
                string folded = VietnameseText.Fold(pipeline.Name);
                if (listed.All.Any(other => other.PipelineId != pipeline.PipelineId && VietnameseText.Fold(other.Name) == folded))
                {
                    name = $"{name} ({text["Pipeline_Mine"].Value})";
                }
            }
        }

        return pipeline.IsArchived ? $"{name} ({text["Pipeline_Archived"].Value})" : name;
    }

    /// <summary>
    /// The name of a step, with its pipeline when several are in use; null for a step that is not listed.
    /// </summary>
    public static string? Stage(IStringLocalizer<Strings> text, Guid stageId, DealPipelineCatalog listed, MemberNames names)
        => Parts(text, stageId, listed, names) is not var (pipeline, step) ? null
            : pipeline is null ? step : $"{pipeline} · {step}";

    /// <summary>
    /// The same two names apart, for a place that may leave the pipeline out; no pipeline while only one is in use.
    /// </summary>
    public static (string? Pipeline, string Step)? Parts(IStringLocalizer<Strings> text, Guid stageId, DealPipelineCatalog listed, MemberNames names)
    {
        ArgumentNullException.ThrowIfNull(listed);
        if (listed.FindByStage(stageId) is not { } pipeline)
        {
            return null;
        }

        string step = pipeline.Stages.First(s => s.StageId == stageId).Name;
        return (listed.HasSeveral ? Name(text, pipeline, listed, names) : null, step);
    }
}

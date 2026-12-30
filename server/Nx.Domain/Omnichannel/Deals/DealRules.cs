// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Omnichannel.Deals;

namespace Nx.Domain.Omnichannel.Deals;

/// <summary>A step an organization starts with.</summary>
/// <param name="Name">Step name.</param>
/// <param name="ColorArgb">ARGB color.</param>
public readonly record struct DefaultDealStage(string Name, uint ColorArgb);

/// <summary>Pure rules of deals and their steps.</summary>
public static class DealRules
{
    /// <summary>Maximum step name length.</summary>
    public const int NameMaxLength = 40;

    /// <summary>Maximum active steps of a pipeline.</summary>
    public const int MaxActiveStages = 8;

    /// <summary>Maximum active pipelines of an organization.</summary>
    public const int MaxActivePipelines = 50;

    /// <summary>Maximum active pipelines one member owns.</summary>
    public const int MaxOwnedPipelines = 5;

    /// <summary>Maximum members a pipeline is shared with.</summary>
    public const int MaxPipelineMembers = 200;

    /// <summary>Most archived pipelines listed, the latest ones: the list travels in one reply.</summary>
    public const int MaxArchivedPipelinesListed = 100;

    /// <summary>Most steps an event carries; with more it says only that they changed.</summary>
    public const int MaxEventStages = 1_000;

    /// <summary>
    /// Most steps one pipeline of the list of pipelines carries, the active ones first; with the other bounds it keeps the
    /// largest list within one reply.
    /// </summary>
    public const int MaxStagesListedPerPipeline = MaxActiveStages + 100;

    /// <summary>The name of the first pipeline of an organization, until somebody renames it.</summary>
    public const string FirstPipelineName = "Bán hàng";

    /// <summary>Maximum length of the need of a deal.</summary>
    public const int NeedMaxLength = 200;

    /// <summary>Largest amount of a deal, in whole đồng.</summary>
    public const long MaxAmount = 1_000_000_000_000;

    /// <summary>Most closed deals returned with a contact's deals.</summary>
    public const int MaxClosedListed = 20;

    /// <summary>The steps a new pipeline gets, in order.</summary>
    public static IReadOnlyList<DefaultDealStage> DefaultStages { get; } =
    [
        new("Mới", 0xFF1E88E5),
        new("Tư vấn", 0xFFFB8C00),
        new("Báo giá", 0xFF8E24AA),
    ];

    /// <summary>Checks an already trimmed step name.</summary>
    public static bool IsValidName(string trimmedName)
    {
        ArgumentNullException.ThrowIfNull(trimmedName);
        return trimmedName.Length is >= 1 and <= NameMaxLength;
    }

    /// <summary>Checks an entered amount; <see langword="null"/> is none.</summary>
    public static bool IsValidAmount(long? amount) => amount is null or (>= 0 and <= MaxAmount);

    /// <summary>Whether a client may name <paramref name="reason"/>: a contact merge alone closes a deal as <see cref="DealLostReason.Merged"/>.</summary>
    public static bool IsClientLostReason(DealLostReason reason) => reason is >= DealLostReason.Price and <= DealLostReason.Other;
}

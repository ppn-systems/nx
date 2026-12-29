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

    /// <summary>Maximum active steps of an organization.</summary>
    public const int MaxActiveStages = 8;

    /// <summary>Maximum length of the need of a deal.</summary>
    public const int NeedMaxLength = 200;

    /// <summary>Largest amount of a deal, in whole đồng.</summary>
    public const long MaxAmount = 1_000_000_000_000;

    /// <summary>Most closed deals returned with a contact's deals.</summary>
    public const int MaxClosedListed = 20;

    /// <summary>The steps an organization without any gets, in order.</summary>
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

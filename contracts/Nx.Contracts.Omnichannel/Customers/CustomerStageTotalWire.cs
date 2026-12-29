// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Omnichannel.Customers;

/// <summary>
/// The open deals on one step.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class CustomerStageTotalWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static CustomerStageTotalWire Create() => new();

    /// <summary>Step identifier.</summary>
    [SerializeOrder(0)]
    public Guid StageId { get; set; }

    /// <summary>Number of open deals on the step.</summary>
    [SerializeOrder(1)]
    public int OpenDeals { get; set; }

    /// <summary>Sum of their amounts in whole đồng; a deal without an amount adds nothing.</summary>
    [SerializeOrder(2)]
    public long Amount { get; set; }
}

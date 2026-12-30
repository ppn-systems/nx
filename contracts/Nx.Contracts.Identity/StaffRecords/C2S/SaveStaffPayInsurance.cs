// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Identity.StaffRecords.C2S;

/// <summary>Saves the pay and insurance section (replies with <c>MutationResult</c>).</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SaveStaffPayInsurance : PacketBase<SaveStaffPayInsurance>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="TaxCode"/>.</summary>
    public const int MaxTaxCode = 32 + WireBounds.TextSlack;

    /// <summary>Wire-level bound for <see cref="Bank"/>.</summary>
    public const int MaxBank = 200 + WireBounds.TextSlack;

    /// <summary>Wire-level bound for <see cref="AccountNumber"/>.</summary>
    public const int MaxAccountNumber = 32 + WireBounds.TextSlack;

    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.SaveStaffPayInsurance;

    /// <summary>Record id.</summary>
    [SerializeOrder(0)]
    public Guid RecordId { get; set; }

    /// <summary>Version of the record the caller read.</summary>
    [SerializeOrder(1)]
    public long Version { get; set; }

    /// <summary>Answer on social insurance.</summary>
    [SerializeOrder(2)]
    public StaffSocialInsurance SocialInsurance { get; set; }

    /// <summary>First date; only with yes, as <c>yyyymmdd</c>; <c>0</c> for none.</summary>
    [SerializeOrder(3)]
    public int SocialInsuranceSince { get; set; }

    /// <summary>Keep, set or clear the tax code.</summary>
    [SerializeOrder(4)]
    public StaffValueAction TaxCodeAction { get; set; }

    /// <summary>Tax code; only when set.</summary>
    [SerializeOrder(5)]
    public string TaxCode { get; set; } = string.Empty;

    /// <summary>Bank.</summary>
    [SerializeOrder(6)]
    public string Bank { get; set; } = string.Empty;

    /// <summary>Keep, set or clear the account number.</summary>
    [SerializeOrder(7)]
    public StaffValueAction AccountNumberAction { get; set; }

    /// <summary>Account number; only when set.</summary>
    [SerializeOrder(8)]
    public string AccountNumber { get; set; } = string.Empty;

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.TaxCode, MaxTaxCode))
        {
            failureReason = "TaxCode exceeds the wire bound.";
            return false;
        }

        if (!WireBounds.Within(this.Bank, MaxBank))
        {
            failureReason = "Bank exceeds the wire bound.";
            return false;
        }

        if (!WireBounds.Within(this.AccountNumber, MaxAccountNumber))
        {
            failureReason = "AccountNumber exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}

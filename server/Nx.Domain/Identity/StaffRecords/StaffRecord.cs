// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.StaffRecords;

namespace Nx.Domain.Identity.StaffRecords;

/// <summary>
/// A staff record as stored. The protected values are ciphertext; <see langword="null"/> is "not entered". Printing it
/// gives the id only.
/// </summary>
public sealed record StaffRecord
{
    /// <summary>Record id, made by the client.</summary>
    public required Guid Id { get; init; }

    /// <summary>Linked account, if any.</summary>
    public Guid? MemberId { get; init; }

    /// <summary>Name; the only field a record must have.</summary>
    public required string Name { get; init; }

    /// <summary>Gender.</summary>
    public MemberGender Gender { get; init; }

    /// <summary>Birth date.</summary>
    public DateOnly? BirthDate { get; init; }

    /// <summary>Nationality.</summary>
    public string Nationality { get; init; } = string.Empty;

    /// <summary>Residence.</summary>
    public string Residence { get; init; } = string.Empty;

    /// <summary>Phone number.</summary>
    public string Phone { get; init; } = string.Empty;

    /// <summary>Name of the emergency contact.</summary>
    public string EmergencyName { get; init; } = string.Empty;

    /// <summary>Relation of the emergency contact.</summary>
    public string EmergencyRelation { get; init; } = string.Empty;

    /// <summary>Phone number of the emergency contact.</summary>
    public string EmergencyPhone { get; init; } = string.Empty;

    /// <summary>Contact e-mail; it opens nothing and no sign-in reads it.</summary>
    public string Email { get; init; } = string.Empty;

    /// <summary>Kind of identity paper.</summary>
    public StaffPaperKind PaperKind { get; init; }

    /// <summary>Encrypted ID card or passport number.</summary>
    public byte[]? IdNumber { get; init; }

    /// <summary>Issue date of the paper.</summary>
    public DateOnly? IssueDate { get; init; }

    /// <summary>Issue place of the paper.</summary>
    public string IssuePlace { get; init; } = string.Empty;

    /// <summary>Expiry of the paper.</summary>
    public DateOnly? PaperExpiry { get; init; }

    /// <summary>Employee code, unique in the organization when given.</summary>
    public string EmployeeCode { get; init; } = string.Empty;

    /// <summary>Position.</summary>
    public string Position { get; init; } = string.Empty;

    /// <summary>Department.</summary>
    public string Department { get; init; } = string.Empty;

    /// <summary>Start date.</summary>
    public DateOnly? StartDate { get; init; }

    /// <summary>Qualification.</summary>
    public string Qualification { get; init; } = string.Empty;

    /// <summary>Skill grade.</summary>
    public string SkillGrade { get; init; } = string.Empty;

    /// <summary>Record of the direct manager, if any.</summary>
    public Guid? ManagerRecordId { get; init; }

    /// <summary>Answer on social insurance.</summary>
    public StaffSocialInsurance SocialInsurance { get; init; }

    /// <summary>First date of social insurance.</summary>
    public DateOnly? SocialInsuranceSince { get; init; }

    /// <summary>Encrypted tax code.</summary>
    public byte[]? TaxCode { get; init; }

    /// <summary>Bank.</summary>
    public string Bank { get; init; } = string.Empty;

    /// <summary>Encrypted account number.</summary>
    public byte[]? AccountNumber { get; init; }

    /// <summary>Leaving date.</summary>
    public DateOnly? LeavingDate { get; init; }

    /// <summary>Leaving reason.</summary>
    public string LeavingReason { get; init; } = string.Empty;

    /// <summary>
    /// Whether the record may still be deleted as made by mistake: a start date, a leaving date or a row, once saved, ends
    /// it for good.
    /// </summary>
    public bool RemovableAsMistake { get; init; } = true;

    /// <summary>Raised by every write of the record.</summary>
    public long Version { get; init; } = 1;

    /// <summary>The id only, never a value.</summary>
    public override string ToString() => $"{nameof(StaffRecord)} {this.Id}";
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Nx.Contracts.Identity.Audit;

/// <summary>
/// Every name the server lists under <see cref="AuditDetailKeys.Fields"/>, with the action that writes it: the same name
/// can be another field under another action. The writers take these and no text, and the portal has a word for each.
/// Stored rows keep the names, so a text here never changes.
/// </summary>
public sealed class AuditFieldName
{
    /// <summary>The display name of an account.</summary>
    public static readonly AuditFieldName MemberDisplayName = new(AuditAction.MemberUpdatedByAdmin, "displayName");

    /// <summary>The sign-in e-mail of an account.</summary>
    public static readonly AuditFieldName MemberEmail = new(AuditAction.MemberUpdatedByAdmin, "email");

    /// <summary>The account a staff record is tied to.</summary>
    public static readonly AuditFieldName StaffAccount = new(AuditAction.StaffRecordChanged, "account");

    /// <summary>The name of the person.</summary>
    public static readonly AuditFieldName StaffName = new(AuditAction.StaffRecordChanged, "name");

    /// <summary>Gender.</summary>
    public static readonly AuditFieldName StaffGender = new(AuditAction.StaffRecordChanged, "gender");

    /// <summary>Date of birth.</summary>
    public static readonly AuditFieldName StaffBirthDate = new(AuditAction.StaffRecordChanged, "birthDate");

    /// <summary>Nationality.</summary>
    public static readonly AuditFieldName StaffNationality = new(AuditAction.StaffRecordChanged, "nationality");

    /// <summary>Place of residence.</summary>
    public static readonly AuditFieldName StaffResidence = new(AuditAction.StaffRecordChanged, "residence");

    /// <summary>Phone number.</summary>
    public static readonly AuditFieldName StaffPhone = new(AuditAction.StaffRecordChanged, "phone");

    /// <summary>Emergency contact.</summary>
    public static readonly AuditFieldName StaffEmergencyName = new(AuditAction.StaffRecordChanged, "emergencyName");

    /// <summary>Relationship to the emergency contact.</summary>
    public static readonly AuditFieldName StaffEmergencyRelation = new(AuditAction.StaffRecordChanged, "emergencyRelation");

    /// <summary>Phone number of the emergency contact.</summary>
    public static readonly AuditFieldName StaffEmergencyPhone = new(AuditAction.StaffRecordChanged, "emergencyPhone");

    /// <summary>Contact e-mail.</summary>
    public static readonly AuditFieldName StaffEmail = new(AuditAction.StaffRecordChanged, "email");

    /// <summary>Type of identity paper.</summary>
    public static readonly AuditFieldName StaffPaperKind = new(AuditAction.StaffRecordChanged, "paperKind");

    /// <summary>Number of the identity paper.</summary>
    public static readonly AuditFieldName StaffIdNumber = new(AuditAction.StaffRecordChanged, "idNumber");

    /// <summary>Issue date of the paper.</summary>
    public static readonly AuditFieldName StaffIssueDate = new(AuditAction.StaffRecordChanged, "issueDate");

    /// <summary>Issue place of the paper.</summary>
    public static readonly AuditFieldName StaffIssuePlace = new(AuditAction.StaffRecordChanged, "issuePlace");

    /// <summary>Expiry of the paper.</summary>
    public static readonly AuditFieldName StaffPaperExpiry = new(AuditAction.StaffRecordChanged, "paperExpiry");

    /// <summary>Employee code.</summary>
    public static readonly AuditFieldName StaffEmployeeCode = new(AuditAction.StaffRecordChanged, "employeeCode");

    /// <summary>Position.</summary>
    public static readonly AuditFieldName StaffPosition = new(AuditAction.StaffRecordChanged, "position");

    /// <summary>Department.</summary>
    public static readonly AuditFieldName StaffDepartment = new(AuditAction.StaffRecordChanged, "department");

    /// <summary>Start date.</summary>
    public static readonly AuditFieldName StaffStartDate = new(AuditAction.StaffRecordChanged, "startDate");

    /// <summary>Qualification.</summary>
    public static readonly AuditFieldName StaffQualification = new(AuditAction.StaffRecordChanged, "qualification");

    /// <summary>Skill grade.</summary>
    public static readonly AuditFieldName StaffSkillGrade = new(AuditAction.StaffRecordChanged, "skillGrade");

    /// <summary>Direct manager.</summary>
    public static readonly AuditFieldName StaffManager = new(AuditAction.StaffRecordChanged, "manager");

    /// <summary>Whether social insurance is paid.</summary>
    public static readonly AuditFieldName StaffSocialInsurance = new(AuditAction.StaffRecordChanged, "socialInsurance");

    /// <summary>Since when social insurance is paid.</summary>
    public static readonly AuditFieldName StaffSocialInsuranceSince = new(AuditAction.StaffRecordChanged, "socialInsuranceSince");

    /// <summary>Tax code.</summary>
    public static readonly AuditFieldName StaffTaxCode = new(AuditAction.StaffRecordChanged, "taxCode");

    /// <summary>Bank.</summary>
    public static readonly AuditFieldName StaffBank = new(AuditAction.StaffRecordChanged, "bank");

    /// <summary>Bank account number.</summary>
    public static readonly AuditFieldName StaffAccountNumber = new(AuditAction.StaffRecordChanged, "accountNumber");

    /// <summary>Leaving date.</summary>
    public static readonly AuditFieldName StaffLeavingDate = new(AuditAction.StaffRecordChanged, "leavingDate");

    /// <summary>Reason for leaving.</summary>
    public static readonly AuditFieldName StaffLeavingReason = new(AuditAction.StaffRecordChanged, "leavingReason");

    /// <summary>The name of a file of a staff record.</summary>
    public static readonly AuditFieldName FileName = new(AuditAction.StaffFileChanged, "name");

    /// <summary>The kind of paper a file is.</summary>
    public static readonly AuditFieldName FileKind = new(AuditAction.StaffFileChanged, "kind");

    /// <summary>The contract or event a file belongs to.</summary>
    public static readonly AuditFieldName FileLink = new(AuditAction.StaffFileChanged, "link");

    private AuditFieldName(AuditAction action, string name)
    {
        this.Action = action;
        this.Name = name;
    }

    /// <summary>The action whose entries list this name.</summary>
    public AuditAction Action { get; }

    /// <summary>The name as it is stored.</summary>
    public string Name { get; }

    /// <summary>The stored names of <paramref name="fields"/>, in their order.</summary>
    public static IReadOnlyList<string> NamesOf(IReadOnlyList<AuditFieldName> fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        string[] names = new string[fields.Count];
        for (int i = 0; i < names.Length; i++)
        {
            names[i] = fields[i].Name;
        }

        return names;
    }
}

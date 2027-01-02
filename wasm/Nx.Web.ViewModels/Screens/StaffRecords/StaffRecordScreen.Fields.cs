// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Web.ViewModels.Screens.StaffRecords;

// Where the refusal of a form stands: under its field when it names one.
public sealed partial class StaffRecordScreen
{
    /// <summary>
    /// Gets the element id of the field the last refusal is about, or null when it is about the form as a whole and stands
    /// above its buttons.
    /// </summary>
    public string? ErrorFieldId => this.SignIn is { } signIn ? SignInField(signIn.ErrorKey) : this.ActionErrorKey switch
    {
        "Staff_Error_Name" => "sp-name",
        "Person_Error_Email" => "sp-email",
        "Staff_Error_CodeTaken" => "sw-code",
        "Staff_Error_InsuranceSince" => "si-since",
        "Staff_Error_LeavingDate" => "sl-date",
        "Staff_Error_Date" => this.BadDateField(),
        "Staff_Error_ContractType" => "sr-type",
        "Staff_Error_SigningDate" => "sr-signed",
        "Staff_Error_EffectiveDate" => "sr-effective",
        "Staff_Error_Salary" => "sr-salary",
        "Staff_Error_PayNeeds" => "sr-grade",
        "Staff_Error_EventKind" => "sr-kind",
        "Staff_Error_EventDate" => "sr-date",
        "Staff_Error_EventText" => "sr-text",
        "Staff_Error_Year" or "Staff_Error_YearThere" => "sr-year",
        "Staff_Error_FiguresNeeded" or "Staff_Error_Figures" => this.Row is StaffYearForm year && StaffFigures.TryReadTenths(year.DaysOff, StaffLimits.MaxDaysOffTenths, out _) ? "sr-hours" : "sr-days",
        _ => null,
    };

    private static string? SignInField(string? key) => key switch
    {
        null => null,
        "Staff_Error_Name" or "Person_Error_NameLong" => "si-name",
        _ when key.Contains("Password", StringComparison.Ordinal) => "si-password",
        _ when key.Contains("Email", StringComparison.Ordinal) => "si-email",
        _ => null,
    };

    // The first date of the open form that the record cannot hold.
    private string? BadDateField()
    {
        static bool Bad(int date) => !StaffFigures.IsAllowedDate(date);

        return this.Papers is { } papers ? (Bad(papers.Draft.IssueDate) ? "sd-issued" : "sd-expiry")
            : this.PayInsurance is not null ? "si-since"
            : this.Leaving is not null ? "sl-date"
            : this.Row switch
            {
                StaffContractForm contract => Bad(contract.SigningDate) ? "sr-signed" : "sr-expiry",
                StaffPayForm => "sr-effective",
                StaffEventForm => "sr-date",
                _ => null,
            };
    }
}

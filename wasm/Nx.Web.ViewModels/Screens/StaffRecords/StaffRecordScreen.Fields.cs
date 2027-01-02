// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Web.ViewModels.Screens.StaffRecords;

// Where the refusal of a form stands: under its field when it names one.
public sealed partial class StaffRecordScreen
{
    // The field of the refusal in ActionErrorKey, asked when it is shown: a date or a figure typed since may move it.
    private Func<string?>? _faultyField;

    /// <summary>
    /// Gets the element id of the field the last refusal is about, or null when it is about the form as a whole and stands
    /// above its buttons.
    /// </summary>
    public string? ErrorFieldId => this.SignIn is { } signIn
        ? signIn.FieldInError switch
        {
            FormField.Name => "si-name",
            FormField.Password => "si-password",
            FormField.Email => "si-email",
            FormField.None or FormField.Title or FormField.Shortcut or FormField.Body or FormField.Slug or FormField.Repeat or FormField.Start or FormField.End
                or FormField.Host or FormField.Port or FormField.Credentials or FormField.Need or FormField.Amount or FormField.Reason or FormField.Due
                or FormField.Note or FormField.Birthday or FormField.Phone or FormField.MaxUnreplied or FormField.Weight => null,
            _ => null,
        }
        : _faultyField?.Invoke();

    private void Refuse(string? key, Func<string?>? field)
    {
        this.ActionErrorKey = key;
        _faultyField = field;
    }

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

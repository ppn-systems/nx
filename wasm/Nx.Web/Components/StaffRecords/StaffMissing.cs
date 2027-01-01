// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Web.ViewModels.Screens.StaffRecords;

namespace Nx.Web.Components.StaffRecords;

/// <summary>Names the data the server says is missing from a record, and the tab that holds each, where one does.</summary>
public static class StaffMissing
{
    /// <summary>One missing item and the tab that holds it.</summary>
    public readonly record struct Item(string LabelKey, string Tab);

    private static readonly (StaffMissingFields Field, string LabelKey, string Tab)[] s_fields =
    [
        (StaffMissingFields.Gender, "Staff_Gender", StaffRoutes.PersonalTab),
        (StaffMissingFields.BirthDate, "Staff_BirthDate", StaffRoutes.PersonalTab),
        (StaffMissingFields.Nationality, "Staff_Nationality", StaffRoutes.PersonalTab),
        (StaffMissingFields.Residence, "Staff_Residence", StaffRoutes.PersonalTab),
        (StaffMissingFields.Qualification, "Staff_Qualification", StaffRoutes.WorkTab),
        (StaffMissingFields.Position, "Staff_Position", StaffRoutes.WorkTab),
        (StaffMissingFields.StartDate, "Staff_StartDate", StaffRoutes.WorkTab),
        (StaffMissingFields.IdNumber, "Staff_Missing_IdNumber", StaffRoutes.PersonalTab),
        (StaffMissingFields.Contract, "Staff_Missing_Contract", StaffRoutes.ContractsTab),
        (StaffMissingFields.SocialInsurance, "Staff_Missing_SocialInsurance", StaffRoutes.PayTab),
        (StaffMissingFields.Salary, "Staff_Missing_Salary", StaffRoutes.PayTab),
    ];

    /// <summary>Returns the items of <paramref name="missing"/>.</summary>
    public static List<Item> Items(StaffMissingFields missing)
    {
        List<Item> items = [];
        foreach ((StaffMissingFields field, string labelKey, string tab) in s_fields)
        {
            if ((missing & field) != 0)
            {
                items.Add(new Item(labelKey, tab));
            }
        }

        return items;
    }
}

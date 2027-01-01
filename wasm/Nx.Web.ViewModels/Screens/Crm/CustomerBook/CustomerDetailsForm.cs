// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using Nx.Contracts.Identity.Members;
using Nx.Socket.Omnichannel.Customers;

namespace Nx.Web.ViewModels.Screens.Crm.CustomerBook;

/// <summary>Birthday, e-mail and gender as typed. The year may stay empty.</summary>
public sealed class CustomerDetailsForm
{
    /// <summary>Gets or sets the day as typed.</summary>
    public string Day { get; set; } = string.Empty;

    /// <summary>Gets or sets the month as typed.</summary>
    public string Month { get; set; } = string.Empty;

    /// <summary>Gets or sets the year as typed.</summary>
    public string Year { get; set; } = string.Empty;

    /// <summary>Gets or sets the e-mail address as typed.</summary>
    public string Email { get; set; } = string.Empty;

    /// <summary>Gets or sets the gender chosen.</summary>
    public MemberGender Gender { get; set; }

    /// <summary>Returns the form of details as stored.</summary>
    public static CustomerDetailsForm Of(CustomerDetailsSnapshot details)
    {
        ArgumentNullException.ThrowIfNull(details);
        return new CustomerDetailsForm
        {
            Day = Number(details.BirthDay),
            Month = Number(details.BirthMonth),
            Year = Number(details.BirthYear),
            Email = details.Email,
            Gender = details.Gender,
        };
    }

    /// <summary>The birthday as read: day and month, and the year when it is known. Empty without one.</summary>
    public static string Birthday(CustomerDetailsSnapshot details)
    {
        ArgumentNullException.ThrowIfNull(details);
        return details.BirthDay == 0 ? string.Empty
            : string.Create(CultureInfo.InvariantCulture, $"{details.BirthDay:00}/{details.BirthMonth:00}")
                + (details.BirthYear == 0 ? string.Empty : "/" + Number(details.BirthYear));
    }

    /// <summary>
    /// Reads the three numbers: none of them, or a day and a month that exist with the year empty or from 1900 to 2100.
    /// </summary>
    public bool TryReadBirthday(out byte day, out byte month, out short year)
    {
        day = 0;
        month = 0;
        year = 0;
        string d = this.Day.Trim();
        string m = this.Month.Trim();
        string y = this.Year.Trim();
        if (d.Length == 0 && m.Length == 0 && y.Length == 0)
        {
            return true;
        }

        if (!byte.TryParse(d, NumberStyles.None, CultureInfo.InvariantCulture, out day)
            || !byte.TryParse(m, NumberStyles.None, CultureInfo.InvariantCulture, out month)
            || (y.Length > 0 && (!short.TryParse(y, NumberStyles.None, CultureInfo.InvariantCulture, out year) || year is < 1900 or > 2100)))
        {
            return false;
        }

        // 2000 is a leap year, so without a year every day a month can have is allowed.
        return month is >= 1 and <= 12 && day >= 1 && day <= DateTime.DaysInMonth(year == 0 ? 2000 : year, month);
    }

    private static string Number(int value) => value == 0 ? string.Empty : value.ToString(CultureInfo.InvariantCulture);
}

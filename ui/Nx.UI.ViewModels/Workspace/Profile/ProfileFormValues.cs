// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Identity.Members;
using Nx.UI.Core.Contacts;

namespace Nx.UI.ViewModels.Workspace.Profile;

/// <summary>A birthday as the form holds it: all three parts, none of them, or only some while it is being chosen.</summary>
internal readonly record struct ProfileBirthday(int? Day, int? Month, int? Year)
{
    /// <summary>The stored form of a birthday, where <c>0</c> means not set.</summary>
    public static ProfileBirthday Of(byte day, byte month, short year)
        => new(day > 0 ? day : null, month > 0 ? month : null, year > 0 ? year : null);

    /// <summary>True for no birthday at all and for a day the calendar has.</summary>
    public bool CanBeStored
        => this is { Day: null, Month: null, Year: null }
            || (this is { Day: { } day, Month: { } month and >= 1 and <= 12, Year: { } year and >= 1 and <= 9999 }
                && day >= 1
                && day <= DateTime.DaysInMonth(year, month));
}

/// <summary>The values of the edit form.</summary>
internal readonly record struct ProfileFormValues(string Name, string Bio, string Phone, MemberGender Gender, ProfileBirthday Birthday)
{
    /// <summary>What the form shows for a stored profile.</summary>
    public static ProfileFormValues Of(MemberProfileModel profile)
        => new(
            profile.DisplayName,
            profile.BioDescription,
            profile.PhoneNumber,
            profile.Gender,
            ProfileBirthday.Of(profile.BirthDay, profile.BirthMonth, profile.BirthYear));

    /// <summary>
    /// Field by field: what the member changed from <paramref name="before"/> stays, the rest becomes
    /// <paramref name="after"/>. The birthday is one field, so two dates are never mixed.
    /// </summary>
    public static ProfileFormValues Merge(ProfileFormValues typed, ProfileFormValues before, ProfileFormValues after)
        => new(
            string.Equals(typed.Name, before.Name, StringComparison.Ordinal) ? after.Name : typed.Name,
            string.Equals(typed.Bio, before.Bio, StringComparison.Ordinal) ? after.Bio : typed.Bio,
            string.Equals(typed.Phone, before.Phone, StringComparison.Ordinal) ? after.Phone : typed.Phone,
            typed.Gender == before.Gender ? after.Gender : typed.Gender,
            typed.Birthday == before.Birthday ? after.Birthday : typed.Birthday);
}

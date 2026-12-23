// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Identity.Members;

namespace Nx.UI.ViewModels.Workspace.Profile;

/// <summary>The inputs of the "edit personal information" page.</summary>
public sealed partial class ProfileEditForm : ObservableObject
{
    // The oldest year the server takes.
    private const int OldestYear = 1900;

    private readonly TimeProvider _time;

    internal ProfileEditForm(TimeProvider time)
    {
        _time = time;
        this.DayOptions = Range(1, 31);
        this.MonthOptions = Range(1, 12);
        this.YearOptions = ReadOnlyCollection<int>.Empty;
        this.OfferYears(null);
    }

    /// <summary>Selectable birth day values.</summary>
    public IReadOnlyList<int> DayOptions { get; }

    /// <summary>Selectable birth month values.</summary>
    public IReadOnlyList<int> MonthOptions { get; }

    /// <summary>Selectable birth years, the current one first.</summary>
    [ObservableProperty]
    public partial ReadOnlyCollection<int> YearOptions { get; set; }

    /// <summary>Editable display name input.</summary>
    [ObservableProperty]
    public partial string EditDisplayName { get; set; } = string.Empty;

    /// <summary>Editable bio description input.</summary>
    [ObservableProperty]
    public partial string EditBioDescription { get; set; } = string.Empty;

    /// <summary>Editable phone number input.</summary>
    [ObservableProperty]
    public partial string EditPhoneNumber { get; set; } = string.Empty;

    /// <summary>Radio state for Male.</summary>
    [ObservableProperty]
    public partial bool IsMaleSelected { get; set; }

    /// <summary>Radio state for Female.</summary>
    [ObservableProperty]
    public partial bool IsFemaleSelected { get; set; }

    /// <summary>Radio state for Other.</summary>
    [ObservableProperty]
    public partial bool IsOtherGenderSelected { get; set; }

    /// <summary>Chosen birth day, or none.</summary>
    [ObservableProperty]
    public partial int? SelectedBirthDay { get; set; }

    /// <summary>Chosen birth month, or none.</summary>
    [ObservableProperty]
    public partial int? SelectedBirthMonth { get; set; }

    /// <summary>Chosen birth year, or none.</summary>
    [ObservableProperty]
    public partial int? SelectedBirthYear { get; set; }

    [RelayCommand]
    private void RemoveBirthday()
    {
        this.SelectedBirthDay = null;
        this.SelectedBirthMonth = null;
        this.SelectedBirthYear = null;
    }

    /// <summary>Puts <paramref name="values"/> into the inputs.</summary>
    internal void Show(ProfileFormValues values)
    {
        // Before the selection: a list that is replaced drops what was selected in it.
        this.OfferYears(values.Birthday.Year);
        this.EditDisplayName = values.Name;
        this.EditBioDescription = values.Bio;
        this.EditPhoneNumber = values.Phone;
        this.IsMaleSelected = values.Gender == MemberGender.Male;
        this.IsFemaleSelected = values.Gender == MemberGender.Female;
        this.IsOtherGenderSelected = values.Gender == MemberGender.Other;
        this.SelectedBirthDay = values.Birthday.Day;
        this.SelectedBirthMonth = values.Birthday.Month;
        this.SelectedBirthYear = values.Birthday.Year;
    }

    /// <summary>What the inputs hold; <paramref name="unchosen"/> is the gender when no button is on.</summary>
    internal ProfileFormValues Typed(MemberGender unchosen)
        => new(
            this.EditDisplayName ?? string.Empty,
            this.EditBioDescription ?? string.Empty,
            this.EditPhoneNumber ?? string.Empty,
            this.IsMaleSelected
                ? MemberGender.Male
                : (this.IsFemaleSelected ? MemberGender.Female : (this.IsOtherGenderSelected ? MemberGender.Other : unchosen)),
            new ProfileBirthday(this.SelectedBirthDay, this.SelectedBirthMonth, this.SelectedBirthYear));

    /// <summary>Empties every input.</summary>
    internal void Clear() => this.Show(new ProfileFormValues(string.Empty, string.Empty, string.Empty, MemberGender.Unspecified, default));

    // A stored year outside the usual range is offered too, so that it is sent back as it is.
    private void OfferYears(int? stored)
    {
        int now = _time.GetLocalNow().Year;
        int newest = Math.Max(now, stored ?? now);
        int oldest = Math.Min(OldestYear, stored ?? OldestYear);
        if (this.YearOptions.Count > 0 && this.YearOptions[0] == newest && this.YearOptions[^1] == oldest)
        {
            return;
        }

        List<int> years = new(newest - oldest + 1);
        for (int year = newest; year >= oldest; year--)
        {
            years.Add(year);
        }

        this.YearOptions = years.AsReadOnly();
    }

    private static List<int> Range(int first, int last)
    {
        List<int> values = new(last - first + 1);
        for (int value = first; value <= last; value++)
        {
            values.Add(value);
        }

        return values;
    }
}

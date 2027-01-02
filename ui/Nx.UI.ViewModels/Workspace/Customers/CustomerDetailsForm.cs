// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Identity.Members;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;

namespace Nx.UI.ViewModels.Workspace.Customers;

/// <summary>One gender of the form.</summary>
public sealed partial class CustomerGenderChoice : ObservableObject
{
    internal CustomerGenderChoice(MemberGender value, Action<MemberGender> choose)
    {
        this.Value = value;
        this.ChooseCommand = new RelayCommand(() => choose(value));
    }

    /// <summary>The gender.</summary>
    public MemberGender Value { get; }

    /// <summary>Its text.</summary>
    [ObservableProperty]
    public partial string Text { get; set; } = string.Empty;

    /// <summary>True when chosen.</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>Chooses it.</summary>
    public IRelayCommand ChooseCommand { get; }
}

/// <summary>Birthday, e-mail and gender as they are typed. The year of a birthday may stay empty.</summary>
public sealed partial class CustomerDetailsForm : ObservableObject
{
    /// <summary>Longest e-mail address.</summary>
    public const int MaxEmailLength = 254;

    private const int OldestYear = 1900;

    private readonly LocalizationService _loc;
    private MemberGender _gender;

    internal CustomerDetailsForm(LocalizationService localization, TimeProvider time)
    {
        _loc = localization;
        this.Days = [.. Enumerable.Range(1, 31).Select(static d => (int?)d).Prepend(null)];
        this.Months = [.. Enumerable.Range(1, 12).Select(static m => (int?)m).Prepend(null)];
        int now = time.GetLocalNow().Year;
        this.Years = [.. Enumerable.Range(0, now - OldestYear + 1).Select(i => (int?)(now - i)).Prepend(null)];
        this.Genders =
        [
            new(MemberGender.Unspecified, this.ChooseGender),
            new(MemberGender.Female, this.ChooseGender),
            new(MemberGender.Male, this.ChooseGender),
            new(MemberGender.Other, this.ChooseGender),
        ];
        this.ShowTexts();
    }

    /// <summary>Days, with none first.</summary>
    public IReadOnlyList<int?> Days { get; }

    /// <summary>Months, with none first.</summary>
    public IReadOnlyList<int?> Months { get; }

    /// <summary>Years, the newest first, with none first of all.</summary>
    public IReadOnlyList<int?> Years { get; }

    /// <summary>The four genders.</summary>
    public IReadOnlyList<CustomerGenderChoice> Genders { get; }

    /// <summary>Chosen day.</summary>
    [ObservableProperty]
    public partial int? Day { get; set; }

    /// <summary>Chosen month.</summary>
    [ObservableProperty]
    public partial int? Month { get; set; }

    /// <summary>Chosen year, or none.</summary>
    [ObservableProperty]
    public partial int? Year { get; set; }

    /// <summary>Typed e-mail.</summary>
    [ObservableProperty]
    public partial string Email { get; set; } = string.Empty;

    private bool _birthdayRefused;
    private bool _emailRefused;

    /// <summary>Said at the birthday when it cannot be kept; empty otherwise.</summary>
    public string BirthdayError => _birthdayRefused ? _loc.BookAddBirthday : string.Empty;

    /// <summary>True when <see cref="BirthdayError"/> is shown.</summary>
    public bool HasBirthdayError => _birthdayRefused;

    /// <summary>Said at the e-mail when it cannot be kept; empty otherwise.</summary>
    public string EmailError => _emailRefused ? _loc.DetailsEmailWrong : string.Empty;

    /// <summary>True when <see cref="EmailError"/> is shown.</summary>
    public bool HasEmailError => _emailRefused;

    /// <summary>Label of the birthday.</summary>
    public string BirthdayLabel => _loc.DetailsBirthday;

    /// <summary>Label of the day.</summary>
    public string DayLabel => _loc.DetailsDay;

    /// <summary>Label of the month.</summary>
    public string MonthLabel => _loc.DetailsMonth;

    /// <summary>Label of the year.</summary>
    public string YearLabel => _loc.DetailsYear;

    /// <summary>Label of the e-mail.</summary>
    public string EmailLabel => _loc.DetailsEmail;

    /// <summary>Label of the gender.</summary>
    public string GenderLabel => _loc.DetailsGender;

    /// <summary>The chosen gender.</summary>
    internal MemberGender Gender => _gender;

    /// <summary>
    /// True when the birthday is one that can be kept: none, or a day and a month that exist, with a year or without one.
    /// </summary>
    private bool HasValidBirthday
        => (this.Day, this.Month, this.Year) is (null, null, null)
            || (this.Day is { } day && this.Month is { } month && day <= DateTime.DaysInMonth(this.Year ?? 2000, month));

    internal byte BirthDay => (byte)(this.Day ?? 0);

    internal byte BirthMonth => (byte)(this.Month ?? 0);

    internal short BirthYear => (short)(this.Year ?? 0);

    /// <summary>Says at each field what cannot be kept; true when all can.</summary>
    internal bool Check()
    {
        this.Refuse(birthday: !this.HasValidBirthday, email: !CustomerInputRules.IsEmail(this.Email));
        return !_birthdayRefused && !_emailRefused;
    }

    partial void OnDayChanged(int? value) => this.Refuse(birthday: false, _emailRefused);

    partial void OnMonthChanged(int? value) => this.Refuse(birthday: false, _emailRefused);

    partial void OnYearChanged(int? value) => this.Refuse(birthday: false, _emailRefused);

    partial void OnEmailChanged(string value) => this.Refuse(_birthdayRefused, email: false);

    private void Refuse(bool birthday, bool email)
    {
        (_birthdayRefused, _emailRefused) = (birthday, email);
        this.OnPropertyChanged(nameof(this.BirthdayError));
        this.OnPropertyChanged(nameof(this.HasBirthdayError));
        this.OnPropertyChanged(nameof(this.EmailError));
        this.OnPropertyChanged(nameof(this.HasEmailError));
    }

    internal void Show(CustomerDetails? details)
    {
        this.Day = details is { BirthDay: > 0 } ? details.BirthDay : null;
        this.Month = details is { BirthMonth: > 0 } ? details.BirthMonth : null;
        this.Year = details is { BirthYear: > 0 } ? details.BirthYear : null;
        this.Email = details?.Email ?? string.Empty;
        this.ChooseGender(details?.Gender ?? MemberGender.Unspecified);
    }

    internal void ShowTexts()
    {
        foreach (CustomerGenderChoice choice in this.Genders)
        {
            choice.Text = GenderText(choice.Value, _loc);
        }

        this.OnPropertyChanged(string.Empty);
    }

    internal static string GenderText(MemberGender gender, LocalizationService loc) => loc.Get(gender switch
    {
        MemberGender.Male => nameof(LocalizationService.ProfileGenderMale),
        MemberGender.Female => nameof(LocalizationService.ProfileGenderFemale),
        MemberGender.Other => nameof(LocalizationService.ProfileGenderOther),
        MemberGender.Unspecified or _ => nameof(LocalizationService.DetailsNone),
    });

    private void ChooseGender(MemberGender gender)
    {
        _gender = gender;
        foreach (CustomerGenderChoice choice in this.Genders)
        {
            choice.IsSelected = choice.Value == gender;
        }
    }
}

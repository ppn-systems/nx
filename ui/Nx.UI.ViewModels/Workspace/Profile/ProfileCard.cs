// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Nx.Contracts.Identity.Members;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Text;
using Nx.UI.Core.Text.Search;

namespace Nx.UI.ViewModels.Workspace.Profile;

/// <summary>The member the profile dialog shows.</summary>
public sealed partial class ProfileCard : ObservableObject
{
    private readonly LocalizationService _loc;

    internal ProfileCard(LocalizationService localization) => _loc = localization;

    /// <summary>Displayed member identifier.</summary>
    [ObservableProperty]
    public partial Guid MemberId { get; set; }

    /// <summary>Displayed member name.</summary>
    [ObservableProperty]
    public partial string DisplayName { get; set; } = string.Empty;

    /// <summary>Avatar initials fallback.</summary>
    [ObservableProperty]
    public partial string Initials { get; set; } = "NX";

    /// <summary>Avatar palette index.</summary>
    [ObservableProperty]
    public partial int ColorIndex { get; set; }

    /// <summary>Work email.</summary>
    [ObservableProperty]
    public partial string Email { get; set; } = string.Empty;

    /// <summary>Phone number.</summary>
    [ObservableProperty]
    public partial string PhoneNumber { get; set; } = string.Empty;

    /// <summary>Business description or bio.</summary>
    [ObservableProperty]
    public partial string BioDescription { get; set; } = string.Empty;

    /// <summary>Current gender enum.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GenderText))]
    public partial MemberGender Gender { get; set; }

    /// <summary>Formatted gender text.</summary>
    public string GenderText => this.Gender switch
    {
        MemberGender.Male => _loc.ProfileGenderMale,
        MemberGender.Female => _loc.ProfileGenderFemale,
        MemberGender.Other => _loc.ProfileGenderOther,
        MemberGender.Unspecified or _ => _loc.ProfileGenderUnspecified,
    };

    /// <summary>Birth day (<c>1..31</c> or <c>0</c>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BirthdayText))]
    public partial byte BirthDay { get; set; }

    /// <summary>Birth month (<c>1..12</c> or <c>0</c>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BirthdayText))]
    public partial byte BirthMonth { get; set; }

    /// <summary>Birth year (<c>0</c> if unset).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BirthdayText))]
    public partial short BirthYear { get; set; }

    /// <summary>Formatted birthday text (<c>dd/MM/yyyy</c>).</summary>
    public string BirthdayText => this.BirthDay > 0 && this.BirthMonth > 0 && this.BirthYear > 0
        ? string.Create(CultureInfo.InvariantCulture, $"{this.BirthDay:D2}/{this.BirthMonth:D2}/{this.BirthYear:D4}")
        : _loc.ProfileGenderUnspecified;

    /// <summary>S3 avatar object ID.</summary>
    [ObservableProperty]
    public partial Guid AvatarObjectId { get; set; }

    /// <summary>S3 cover object ID.</summary>
    [ObservableProperty]
    public partial Guid CoverObjectId { get; set; }

    /// <summary>Decoded avatar image bytes.</summary>
    [ObservableProperty]
    public partial byte[]? AvatarBytes { get; set; }

    /// <summary>Decoded cover image bytes.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCoverImage))]
    public partial byte[]? CoverBytes { get; set; }

    /// <summary>True when a cover banner image is loaded.</summary>
    public bool HasCoverImage => this.CoverBytes is { Length: > 0 };

    /// <summary>
    /// Shows <paramref name="profile"/>. A picture that comes without bytes stays while its id is the same; one that was
    /// replaced or removed goes.
    /// </summary>
    internal void Apply(MemberProfileModel profile)
    {
        this.MemberId = profile.MemberId;
        this.DisplayName = profile.DisplayName;
        this.Initials = VietnameseTextFolder.ExtractInitials(profile.DisplayName);
        this.ColorIndex = AvatarPalette.FromId(profile.MemberId);
        this.Email = profile.Email;
        this.PhoneNumber = profile.PhoneNumber;
        this.BioDescription = profile.BioDescription;
        this.Gender = profile.Gender;
        this.BirthDay = profile.BirthDay;
        this.BirthMonth = profile.BirthMonth;
        this.BirthYear = profile.BirthYear;
        // Before the ids are assigned: they say which pictures are on screen.
        if (profile.AvatarBytes is not null || profile.AvatarObjectId != this.AvatarObjectId)
        {
            this.AvatarBytes = profile.AvatarBytes;
        }

        if (profile.CoverBytes is not null || profile.CoverObjectId != this.CoverObjectId)
        {
            this.CoverBytes = profile.CoverBytes;
        }

        this.AvatarObjectId = profile.AvatarObjectId;
        this.CoverObjectId = profile.CoverObjectId;
    }

    /// <summary>Removes the pictures, until they are read again.</summary>
    internal void ClearPictures()
    {
        this.AvatarBytes = null;
        this.CoverBytes = null;
    }

    /// <summary>Shows nobody.</summary>
    internal void Clear()
    {
        this.MemberId = Guid.Empty;
        this.DisplayName = string.Empty;
        this.Initials = "NX";
        this.ColorIndex = 0;
        this.Email = string.Empty;
        this.PhoneNumber = string.Empty;
        this.BioDescription = string.Empty;
        this.Gender = MemberGender.Unspecified;
        this.BirthDay = 0;
        this.BirthMonth = 0;
        this.BirthYear = 0;
        this.AvatarObjectId = Guid.Empty;
        this.CoverObjectId = Guid.Empty;
        this.ClearPictures();
    }

    /// <summary>The shown values as a profile, without the pictures.</summary>
    internal MemberProfileModel ToModel()
        => new()
        {
            MemberId = this.MemberId,
            DisplayName = this.DisplayName,
            Email = this.Email,
            PhoneNumber = this.PhoneNumber,
            BioDescription = this.BioDescription,
            Gender = this.Gender,
            BirthDay = this.BirthDay,
            BirthMonth = this.BirthMonth,
            BirthYear = this.BirthYear,
            AvatarObjectId = this.AvatarObjectId,
            CoverObjectId = this.CoverObjectId,
        };
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Storage;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;

namespace Nx.UI.ViewModels.Workspace.Rooms;

/// <summary>
/// ViewModel for the Zalo-style User and Colleague Profile modal with S3-backed avatar and cover photo uploads.
/// </summary>
public sealed partial class ProfileModalViewModel : ObservableObject
{
    private readonly LocalizationService _loc;
    private readonly IFilePickerService _filePicker;
    private readonly Func<IProfileWorkspaceSession?> _sessionProvider;
    private readonly Func<ServerAccountDescriptor?> _accountProvider;
    private readonly Action<MemberProfileModel>? _onOwnProfileUpdated;
    private readonly Func<Guid, Task>? _onStartDirectChat;
    private readonly Func<Guid, ContactRelationshipKind>? _getRelationship;
    private readonly Func<Guid, Task>? _onSendFriendRequest;

    /// <summary>Initializes a new <see cref="ProfileModalViewModel"/>.</summary>
    public ProfileModalViewModel(
        LocalizationService localization,
        IFilePickerService filePicker,
        Func<IProfileWorkspaceSession?> sessionProvider,
        Func<ServerAccountDescriptor?> accountProvider,
        Action<MemberProfileModel>? onOwnProfileUpdated = null,
        Func<Guid, Task>? onStartDirectChat = null,
        Func<Guid, ContactRelationshipKind>? getRelationship = null,
        Func<Guid, Task>? onSendFriendRequest = null)
    {
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(filePicker);
        ArgumentNullException.ThrowIfNull(sessionProvider);
        ArgumentNullException.ThrowIfNull(accountProvider);

        _loc = localization;
        _filePicker = filePicker;
        _sessionProvider = sessionProvider;
        _accountProvider = accountProvider;
        _onOwnProfileUpdated = onOwnProfileUpdated;
        _onStartDirectChat = onStartDirectChat;
        _getRelationship = getRelationship;
        _onSendFriendRequest = onSendFriendRequest;
        this.Notice = new ActionNotice(localization);
        this.LateNotice = new ActionNotice(localization);
        this.Notice.Late += this.LateNotice.Show;

        List<int> days = new(32);
        for (int d = 1; d <= 31; d++)
        {
            days.Add(d);
        }

        List<int> months = new(12);
        for (int m = 1; m <= 12; m++)
        {
            months.Add(m);
        }

        List<int> years = new(71);
        for (int y = 2015; y >= 1950; y--)
        {
            years.Add(y);
        }

        this.DayOptions = days;
        this.MonthOptions = months;
        this.YearOptions = years;
    }

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L => _loc;

    /// <summary>Selectable birth day values.</summary>
    public IReadOnlyList<int> DayOptions { get; }

    /// <summary>Selectable birth month values.</summary>
    public IReadOnlyList<int> MonthOptions { get; }

    /// <summary>Selectable birth year values.</summary>
    public IReadOnlyList<int> YearOptions { get; }

    /// <summary>True when the Profile modal is visible.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>True when viewing the edit personal info sub-page.</summary>
    [ObservableProperty]
    public partial bool IsEditing { get; set; }

    /// <summary>True when viewing the signed-in user's own profile.</summary>
    [ObservableProperty]
    public partial bool IsOwnProfile { get; set; }

    /// <summary>True while an upload or save operation is in progress.</summary>
    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    /// <summary>Displayed member identifier.</summary>
    [ObservableProperty]
    public partial Guid TargetMemberId { get; set; }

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

    /// <summary>Formatted gender text.</summary>
    public string GenderText => this.Gender switch
    {
        MemberGender.Male => _loc.ProfileGenderMale,
        MemberGender.Female => _loc.ProfileGenderFemale,
        MemberGender.Other => _loc.ProfileGenderOther,
        MemberGender.Unspecified or _ => _loc.ProfileGenderUnspecified,
    };

    /// <summary>Current gender enum.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GenderText))]
    public partial MemberGender Gender { get; set; }

    /// <summary>Formatted birthday text (<c>dd/MM/yyyy</c>).</summary>
    public string BirthdayText => this.BirthDay > 0 && this.BirthMonth > 0 && this.BirthYear > 0
        ? string.Create(CultureInfo.InvariantCulture, $"{this.BirthDay:D2}/{this.BirthMonth:D2}/{this.BirthYear:D4}")
        : _loc.ProfileGenderUnspecified;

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

    /// <summary>True when viewing a colleague who is not yet a friend and can be sent a friend request.</summary>
    [ObservableProperty]
    public partial bool CanSendFriendRequestToMember { get; set; }

    /// <summary>Why the profile, the picture, the chat or the friend request was not done.</summary>
    public ActionNotice Notice { get; }

    /// <summary>The same, for an answer that came after the dialog was closed or showed another profile.</summary>
    public ActionNotice LateNotice { get; }

    /// <summary>True when a cover banner image is loaded.</summary>
    public bool HasCoverImage => this.CoverBytes is { Length: > 0 };

    /// <summary>Transient confirmation banner text.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatusBanner))]
    public partial string StatusBannerText { get; set; } = string.Empty;

    /// <summary>True when <see cref="StatusBannerText"/> is non-empty.</summary>
    public bool HasStatusBanner => !string.IsNullOrEmpty(this.StatusBannerText);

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

    /// <summary>Editable birth day selection.</summary>
    [ObservableProperty]
    public partial int SelectedBirthDay { get; set; } = 1;

    /// <summary>Editable birth month selection.</summary>
    [ObservableProperty]
    public partial int SelectedBirthMonth { get; set; } = 1;

    /// <summary>Editable birth year selection.</summary>
    [ObservableProperty]
    public partial int SelectedBirthYear { get; set; } = 2000;

    /// <summary>Opens the signed-in member's own profile modal.</summary>
    public Task OpenOwnProfileAsync(CancellationToken ct = default)
        => this.OpenMemberProfileAsync(null, isOwn: true, ct);

    /// <summary>Opens a colleague's or own profile modal.</summary>
    public async Task OpenMemberProfileAsync(Guid? memberId, bool isOwn = false, CancellationToken ct = default)
    {
        IProfileWorkspaceSession? session = _sessionProvider();
        ServerAccountDescriptor? account = _accountProvider();
        if (session is null || account is null)
        {
            return;
        }

        this.IsOwnProfile = isOwn || memberId is null || memberId == account.MemberId;
        this.IsEditing = false;
        this.StatusBannerText = string.Empty;
        this.Notice.Clear();
        this.AvatarBytes = null;
        this.CoverBytes = null;
        this.IsOpen = true;

        (OpStatus status, MemberProfileModel? profile) = await session
            .GetMemberProfileAsync(memberId, ct)
            .ConfigureAwait(true);

        if (status == OpStatus.Ok && profile is not null)
        {
            this.ApplyProfile(profile);
        }
        else if (this.IsOwnProfile)
        {
            this.ApplyProfile(new MemberProfileModel
            {
                MemberId = account.MemberId,
                DisplayName = account.DisplayName,
                Email = account.Email,
            });
        }
    }

    [RelayCommand]
    private void Close()
    {
        this.Notice.Clear();
        this.IsOpen = false;
        this.IsEditing = false;
    }

    [RelayCommand]
    private void BeginEdit()
    {
        if (!this.IsOwnProfile)
        {
            return;
        }

        this.EditDisplayName = this.DisplayName;
        this.EditBioDescription = this.BioDescription;
        this.EditPhoneNumber = this.PhoneNumber;
        this.IsMaleSelected = this.Gender == MemberGender.Male;
        this.IsFemaleSelected = this.Gender == MemberGender.Female;
        this.IsOtherGenderSelected = this.Gender == MemberGender.Other;
        this.SelectedBirthDay = this.BirthDay > 0 ? this.BirthDay : 1;
        this.SelectedBirthMonth = this.BirthMonth > 0 ? this.BirthMonth : 1;
        this.SelectedBirthYear = this.BirthYear > 0 ? this.BirthYear : 2000;
        this.StatusBannerText = string.Empty;
        this.Notice.Clear();
        this.IsEditing = true;
    }

    [RelayCommand]
    private void CancelEdit()
    {
        this.Notice.Clear();
        this.IsEditing = false;
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task SaveEditAsync(CancellationToken ct)
    {
        IProfileWorkspaceSession? session = _sessionProvider();
        if (session is null || !this.IsOwnProfile)
        {
            return;
        }

        string trimmedName = (this.EditDisplayName ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmedName))
        {
            return;
        }

        MemberGender selectedGender = this.IsMaleSelected
            ? MemberGender.Male
            : (this.IsFemaleSelected ? MemberGender.Female : (this.IsOtherGenderSelected ? MemberGender.Other : this.Gender));

        int maxDays = DateTime.DaysInMonth(Math.Clamp(this.SelectedBirthYear, 1900, 2100), Math.Clamp(this.SelectedBirthMonth, 1, 12));
        byte day = (byte)Math.Clamp(this.SelectedBirthDay, 1, maxDays);
        byte month = (byte)Math.Clamp(this.SelectedBirthMonth, 1, 12);
        short year = (short)Math.Clamp(this.SelectedBirthYear, 1950, 2020);

        this.IsBusy = true;
        try
        {
            int turn = this.Notice.Turn;
            (bool done, (OpStatus Status, MemberProfileModel? Profile) reply) = await this.Notice
                .RunAsync(
                    () => session.UpdateOwnProfileAsync(
                        trimmedName,
                        (this.EditBioDescription ?? string.Empty).Trim(),
                        selectedGender,
                        day,
                        month,
                        year,
                        (this.EditPhoneNumber ?? string.Empty).Trim(),
                        this.AvatarObjectId,
                        this.CoverObjectId,
                        ct),
                    static answer => answer.Status == OpStatus.Ok && answer.Profile is null ? OpStatus.Fault : answer.Status)
                .ConfigureAwait(true);

            if (done && reply.Profile is { } updated)
            {
                if (turn == this.Notice.Turn)
                {
                    this.ApplyProfile(updated);
                    this.IsEditing = false;
                    this.StatusBannerText = _loc.ProfileSavedBanner;
                }

                _onOwnProfileUpdated?.Invoke(updated);
            }
        }
        finally
        {
            this.IsBusy = false;
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task UploadAvatarAsync(CancellationToken ct)
        => this.UploadProfileMediaAsync(StorageObjectPurpose.UserAvatar, ct);

    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task UploadCoverAsync(CancellationToken ct)
        => this.UploadProfileMediaAsync(StorageObjectPurpose.UserCover, ct);

    private async Task UploadProfileMediaAsync(StorageObjectPurpose purpose, CancellationToken ct)
    {
        IProfileWorkspaceSession? session = _sessionProvider();
        if (session is null || !this.IsOwnProfile)
        {
            return;
        }

        PickedMediaFile? file = await _filePicker.PickImageAsync(ct).ConfigureAwait(true);
        if (file is null)
        {
            return;
        }

        this.IsBusy = true;
        try
        {
            bool isAvatar = purpose == StorageObjectPurpose.UserAvatar;
            int turn = this.Notice.Turn;
            (bool done, (OpStatus Status, MemberProfileModel? Profile) reply) = await this.Notice
                .RunAsync(
                    () => this.StoreProfileImageAsync(session, purpose, file, ct),
                    static answer => answer.Status == OpStatus.Ok && answer.Profile is null ? OpStatus.Fault : answer.Status)
                .ConfigureAwait(true);

            if (done && reply.Profile is { } updated)
            {
                bool samePlace = turn == this.Notice.Turn;
                MemberProfileModel withBytes = updated with
                {
                    AvatarBytes = isAvatar ? file.Data : (samePlace ? this.AvatarBytes : updated.AvatarBytes),
                    CoverBytes = isAvatar ? (samePlace ? this.CoverBytes : updated.CoverBytes) : file.Data,
                };
                if (samePlace)
                {
                    this.ApplyProfile(withBytes);
                    this.StatusBannerText = _loc.ProfileSavedBanner;
                }

                if (isAvatar)
                {
                    _onOwnProfileUpdated?.Invoke(withBytes);
                }
            }
        }
        finally
        {
            this.IsBusy = false;
        }
    }

    // Upload, then store the new object on the profile; the first step that is refused ends it.
    private async Task<(OpStatus Status, MemberProfileModel? Profile)> StoreProfileImageAsync(
        IProfileWorkspaceSession session,
        StorageObjectPurpose purpose,
        PickedMediaFile file,
        CancellationToken ct)
    {
        bool isAvatar = purpose == StorageObjectPurpose.UserAvatar;
        string name = this.DisplayName;
        string bio = this.BioDescription;
        MemberGender gender = this.Gender;
        byte day = this.BirthDay;
        byte month = this.BirthMonth;
        short year = this.BirthYear;
        string phone = this.PhoneNumber;
        Guid avatarId = this.AvatarObjectId;
        Guid coverId = this.CoverObjectId;

        (OpStatus uploadStatus, Guid objectId) = await session
            .UploadProfileImageAsync(purpose, file, ct)
            .ConfigureAwait(true);
        if (uploadStatus != OpStatus.Ok || objectId == Guid.Empty)
        {
            return (uploadStatus == OpStatus.Ok ? OpStatus.Fault : uploadStatus, null);
        }

        return await session
            .UpdateOwnProfileAsync(name, bio, gender, day, month, year, phone, isAvatar ? objectId : avatarId, isAvatar ? coverId : objectId, ct)
            .ConfigureAwait(true);
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task SendMessageToMemberAsync()
    {
        if (this.IsOwnProfile || this.TargetMemberId == Guid.Empty || _onStartDirectChat is null)
        {
            return;
        }

        this.StatusBannerText = string.Empty;
        Guid memberId = this.TargetMemberId;
        int turn = this.Notice.Turn;
        bool opened = await this.Notice
            .RunAsync(async () =>
            {
                await _onStartDirectChat(memberId).ConfigureAwait(true);
                return OpStatus.Ok;
            })
            .ConfigureAwait(true);
        if (opened && turn == this.Notice.Turn)
        {
            this.IsOpen = false;
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task SendFriendRequestToMemberAsync()
    {
        if (this.IsOwnProfile || this.TargetMemberId == Guid.Empty || _onSendFriendRequest is null)
        {
            return;
        }

        this.StatusBannerText = string.Empty;
        Guid memberId = this.TargetMemberId;
        int turn = this.Notice.Turn;

        // The callback reports nothing: a request that was stored shows up in the refreshed relationship.
        bool sent = await this.Notice
            .RunAsync(async () =>
            {
                await _onSendFriendRequest(memberId).ConfigureAwait(true);
                return _getRelationship?.Invoke(memberId) == ContactRelationshipKind.None ? OpStatus.Fault : OpStatus.Ok;
            })
            .ConfigureAwait(true);
        if (sent && turn == this.Notice.Turn)
        {
            this.CanSendFriendRequestToMember = false;
            this.StatusBannerText = _loc.StrangerBannerOutgoingRequest;
        }
    }

    private void ApplyProfile(MemberProfileModel profile)
    {
        this.TargetMemberId = profile.MemberId;
        this.CanSendFriendRequestToMember = !this.IsOwnProfile
            && _onSendFriendRequest is not null
            && (_getRelationship?.Invoke(profile.MemberId) ?? ContactRelationshipKind.Friend) == ContactRelationshipKind.None;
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
        this.AvatarObjectId = profile.AvatarObjectId;
        this.CoverObjectId = profile.CoverObjectId;
        if (profile.AvatarBytes is not null)
        {
            this.AvatarBytes = profile.AvatarBytes;
        }

        if (profile.CoverBytes is not null)
        {
            this.CoverBytes = profile.CoverBytes;
        }
    }
}

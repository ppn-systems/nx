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

    // What the server last stored of each member who was signed in here, and the order of the calls about it.
    private readonly Dictionary<Guid, OwnProfile> _ownProfiles = [];
    private int _openings;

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

    // Opening the own profile again shows the previous data until the answer: it may still be a colleague's.
    private bool HoldsOwnProfile => this.IsOwnProfile && _accountProvider()?.MemberId == this.TargetMemberId;

    /// <summary>Removes every failure text: what follows belongs to another account, or to none.</summary>
    public void ForgetFailures()
    {
        this.Notice.Forget();
        this.LateNotice.Clear();
    }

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
        int opening = ++_openings;

        // The own profile is read after the changes already on their way, so it cannot be older than them.
        OwnProfile? own = this.IsOwnProfile ? this.Own(account.MemberId) : null;
        if (own is not null)
        {
            await own.Order.WaitAsync(ct).ConfigureAwait(true);
        }

        try
        {
            (OpStatus status, MemberProfileModel? profile) = await session
                .GetMemberProfileAsync(memberId, ct)
                .ConfigureAwait(true);

            bool read = status == OpStatus.Ok && profile is not null;
            if (read)
            {
                _ = own?.Store(profile!);
            }

            if (opening != _openings)
            {
                return;
            }

            if (read)
            {
                this.ApplyProfile(profile!);
            }
            else if (this.IsOwnProfile && this.TargetMemberId != account.MemberId)
            {
                this.ApplyProfile(new MemberProfileModel
                {
                    MemberId = account.MemberId,
                    DisplayName = account.DisplayName,
                    Email = account.Email,
                });
            }
        }
        finally
        {
            _ = own?.Order.Release();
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
        if (!this.HoldsOwnProfile)
        {
            return;
        }

        this.ShowForm(this.StoredForm());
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
        if (session is null || !this.HoldsOwnProfile)
        {
            return;
        }

        EditForm typed = this.TypedForm();
        EditForm seeded = this.StoredForm();
        if (string.IsNullOrEmpty(typed.Name.Trim()))
        {
            return;
        }

        this.IsBusy = true;
        try
        {
            Guid accountId = this.TargetMemberId;
            MemberProfileModel shown = this.ShownProfile();
            int turn = this.Notice.Turn;
            bool done = await this.ChangeOwnProfileAsync(
                    accountId,
                    shown,
                    current =>
                    {
                        // A field the member did not touch takes what the server holds by now.
                        EditForm send = EditForm.Merge(typed, seeded, EditForm.Of(current));
                        int maxDays = DateTime.DaysInMonth(Math.Clamp(send.Year, 1900, 2100), Math.Clamp(send.Month, 1, 12));
                        return session.UpdateOwnProfileAsync(
                            send.Name.Trim(),
                            send.Bio.Trim(),
                            send.Gender,
                            (byte)Math.Clamp(send.Day, 1, maxDays),
                            (byte)Math.Clamp(send.Month, 1, 12),
                            (short)Math.Clamp(send.Year, 1950, 2020),
                            send.Phone.Trim(),
                            current.AvatarObjectId,
                            current.CoverObjectId,
                            ct);
                    },
                    avatarBytes: null,
                    coverBytes: null,
                    announce: true,
                    ct)
                .ConfigureAwait(true);

            if (done && turn == this.Notice.Turn)
            {
                this.IsEditing = false;
                this.StatusBannerText = _loc.ProfileSavedBanner;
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
        if (session is null || !this.HoldsOwnProfile)
        {
            return;
        }

        Guid accountId = this.TargetMemberId;
        MemberProfileModel shown = this.ShownProfile();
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
            Guid objectId = Guid.Empty;

            // The upload itself changes nothing on the profile, so a save does not wait for it.
            bool uploaded = await this.Notice
                .RunAsync(async () =>
                {
                    (OpStatus status, Guid id) = await session.UploadProfileImageAsync(purpose, file, ct).ConfigureAwait(true);
                    objectId = id;
                    return status == OpStatus.Ok && id == Guid.Empty ? OpStatus.Fault : status;
                })
                .ConfigureAwait(true);
            if (!uploaded || _accountProvider()?.MemberId != accountId)
            {
                return;
            }

            bool done = await this.ChangeOwnProfileAsync(
                    accountId,
                    shown,
                    current => session.UpdateOwnProfileAsync(
                        current.DisplayName,
                        current.BioDescription,
                        current.Gender,
                        current.BirthDay,
                        current.BirthMonth,
                        current.BirthYear,
                        current.PhoneNumber,
                        isAvatar ? objectId : current.AvatarObjectId,
                        isAvatar ? current.CoverObjectId : objectId,
                        ct),
                    isAvatar ? file.Data : null,
                    isAvatar ? null : file.Data,
                    announce: isAvatar,
                    ct,
                    turn)
                .ConfigureAwait(true);

            if (done && turn == this.Notice.Turn)
            {
                this.StatusBannerText = _loc.ProfileSavedBanner;
            }
        }
        finally
        {
            this.IsBusy = false;
        }
    }

    // One change at a time per account, so each is built on what the one before it stored. A stored change is applied
    // whatever the dialog did meanwhile; `turn` only decides where a failure is told.
    private async Task<bool> ChangeOwnProfileAsync(
        Guid accountId,
        MemberProfileModel shown,
        Func<MemberProfileModel, Task<(OpStatus Status, MemberProfileModel? Profile)>> send,
        byte[]? avatarBytes,
        byte[]? coverBytes,
        bool announce,
        CancellationToken ct,
        int? turn = null)
    {
        OwnProfile own = this.Own(accountId);
        return await this.Notice
            .RunAsync(
                async () =>
                {
                    await own.Order.WaitAsync(ct).ConfigureAwait(true);
                    try
                    {
                        (OpStatus status, MemberProfileModel? updated) = await send(own.Stored ?? shown).ConfigureAwait(true);
                        if (status != OpStatus.Ok || updated is null)
                        {
                            return status == OpStatus.Ok ? OpStatus.Fault : status;
                        }

                        MemberProfileModel stored = own.Store(updated with
                        {
                            AvatarBytes = avatarBytes ?? updated.AvatarBytes,
                            CoverBytes = coverBytes ?? updated.CoverBytes,
                        });
                        if (_accountProvider()?.MemberId == accountId)
                        {
                            this.ShowStored(stored);
                            if (announce)
                            {
                                _onOwnProfileUpdated?.Invoke(stored);
                            }
                        }

                        return OpStatus.Ok;
                    }
                    finally
                    {
                        _ = own.Order.Release();
                    }
                },
                turn: turn)
            .ConfigureAwait(true);
    }

    // An open edit form keeps what the member typed; the other fields follow.
    private void ShowStored(MemberProfileModel stored)
    {
        if (!this.HoldsOwnProfile)
        {
            return;
        }

        if (!this.IsEditing)
        {
            this.ApplyProfile(stored);
            return;
        }

        EditForm typed = this.TypedForm();
        EditForm before = this.StoredForm();
        this.ApplyProfile(stored);
        this.ShowForm(EditForm.Merge(typed, before, this.StoredForm()));
    }

    private OwnProfile Own(Guid memberId)
    {
        if (!_ownProfiles.TryGetValue(memberId, out OwnProfile? own))
        {
            own = new OwnProfile();
            _ownProfiles.Add(memberId, own);
        }

        return own;
    }

    private MemberProfileModel ShownProfile()
        => new()
        {
            MemberId = this.TargetMemberId,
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

    private EditForm StoredForm() => EditForm.Of(this.ShownProfile());

    private EditForm TypedForm()
        => new(
            this.EditDisplayName ?? string.Empty,
            this.EditBioDescription ?? string.Empty,
            this.EditPhoneNumber ?? string.Empty,
            this.IsMaleSelected
                ? MemberGender.Male
                : (this.IsFemaleSelected ? MemberGender.Female : (this.IsOtherGenderSelected ? MemberGender.Other : this.Gender)),
            this.SelectedBirthDay,
            this.SelectedBirthMonth,
            this.SelectedBirthYear);

    private void ShowForm(EditForm form)
    {
        this.EditDisplayName = form.Name;
        this.EditBioDescription = form.Bio;
        this.EditPhoneNumber = form.Phone;
        this.IsMaleSelected = form.Gender == MemberGender.Male;
        this.IsFemaleSelected = form.Gender == MemberGender.Female;
        this.IsOtherGenderSelected = form.Gender == MemberGender.Other;
        this.SelectedBirthDay = form.Day;
        this.SelectedBirthMonth = form.Month;
        this.SelectedBirthYear = form.Year;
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

    private sealed class OwnProfile
    {
        public SemaphoreSlim Order { get; } = new(1, 1);

        public MemberProfileModel? Stored { get; private set; }

        // A reply carries no picture bytes: the ones held stay while the picture is the same.
        public MemberProfileModel Store(MemberProfileModel profile)
            => this.Stored = profile with
            {
                AvatarBytes = profile.AvatarBytes ?? (this.Stored?.AvatarObjectId == profile.AvatarObjectId ? this.Stored.AvatarBytes : null),
                CoverBytes = profile.CoverBytes ?? (this.Stored?.CoverObjectId == profile.CoverObjectId ? this.Stored.CoverBytes : null),
            };
    }

    private readonly record struct EditForm(string Name, string Bio, string Phone, MemberGender Gender, int Day, int Month, int Year)
    {
        public static EditForm Of(MemberProfileModel profile)
            => new(
                profile.DisplayName,
                profile.BioDescription,
                profile.PhoneNumber,
                profile.Gender,
                profile.BirthDay > 0 ? profile.BirthDay : 1,
                profile.BirthMonth > 0 ? profile.BirthMonth : 1,
                profile.BirthYear > 0 ? profile.BirthYear : 2000);

        // Field by field: what the member changed from `before` stays, the rest becomes `after`.
        public static EditForm Merge(EditForm typed, EditForm before, EditForm after)
            => new(
                string.Equals(typed.Name, before.Name, StringComparison.Ordinal) ? after.Name : typed.Name,
                string.Equals(typed.Bio, before.Bio, StringComparison.Ordinal) ? after.Bio : typed.Bio,
                string.Equals(typed.Phone, before.Phone, StringComparison.Ordinal) ? after.Phone : typed.Phone,
                typed.Gender == before.Gender ? after.Gender : typed.Gender,
                typed.Day == before.Day ? after.Day : typed.Day,
                typed.Month == before.Month ? after.Month : typed.Month,
                typed.Year == before.Year ? after.Year : typed.Year);
    }
}

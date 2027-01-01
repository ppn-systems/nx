// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Contacts.Abstractions;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.SignIn;

namespace Nx.UI.ViewModels.Workspace.Profile;

/// <summary>The changes a member makes to their own profile: one after the other, per account.</summary>
public sealed partial class ProfileOwnChanges
{
    private readonly ProfileDialogViewModel _dialog;
    private readonly OwnProfileStore _profiles;
    private readonly IFilePickerService _filePicker;
    private readonly Func<IProfileWorkspaceSession?> _sessionProvider;
    private readonly Func<ServerAccountDescriptor?> _accountProvider;
    private readonly Action<MemberProfileModel>? _onOwnProfileUpdated;

    internal ProfileOwnChanges(
        ProfileDialogViewModel dialog,
        OwnProfileStore profiles,
        IFilePickerService filePicker,
        Func<IProfileWorkspaceSession?> sessionProvider,
        Func<ServerAccountDescriptor?> accountProvider,
        Action<MemberProfileModel>? onOwnProfileUpdated)
    {
        _dialog = dialog;
        _profiles = profiles;
        _filePicker = filePicker;
        _sessionProvider = sessionProvider;
        _accountProvider = accountProvider;
        _onOwnProfileUpdated = onOwnProfileUpdated;
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task SaveEditAsync(CancellationToken ct)
    {
        IProfileWorkspaceSession? session = _sessionProvider();
        ServerAccountDescriptor? account = _accountProvider();
        if (session is null || account is null || !_dialog.HoldsOwnProfile)
        {
            return;
        }

        ProfileFormValues typed = _dialog.Form.Typed(_dialog.Card.Gender);
        ProfileFormValues seeded = _dialog.ShownValues();
        if (string.IsNullOrEmpty(typed.Name.Trim()))
        {
            return;
        }

        if (typed.Birthday != seeded.Birthday && !typed.Birthday.CanBeStored)
        {
            _dialog.StatusBannerText = string.Empty;
            _dialog.Notice.Show(_dialog.L.ProfileBirthdayInvalid);
            return;
        }

        OwnProfile own = _profiles.Of(account.ScopeKey);
        int departures = _dialog.Departures;
        _dialog.IsBusy = true;
        try
        {
            int turn = _dialog.Notice.Turn;
            bool done = await this.ChangeOwnProfileAsync(
                    account.ScopeKey,
                    own,
                    session,
                    current =>
                    {
                        // A field the member did not touch takes what the server holds by now.
                        ProfileFormValues send = ProfileFormValues.Merge(typed, seeded, ProfileFormValues.Of(current));
                        return session.UpdateOwnProfileAsync(
                            send.Name.Trim(),
                            send.Bio.Trim(),
                            send.Gender,
                            (byte)(send.Birthday.Day ?? 0),
                            (byte)(send.Birthday.Month ?? 0),
                            (short)(send.Birthday.Year ?? 0),
                            send.Phone.Trim(),
                            current.AvatarObjectId,
                            current.CoverObjectId,
                            ct);
                    },
                    avatarBytes: null,
                    coverBytes: null,
                    ct)
                .ConfigureAwait(true);

            if (done && turn == _dialog.Notice.Turn)
            {
                _dialog.IsEditing = false;
                _dialog.StatusBannerText = _dialog.L.ProfileSavedBanner;
            }
        }
        finally
        {
            // After leaving the account the flag belongs to whatever is shown now.
            if (departures == _dialog.Departures)
            {
                _dialog.IsBusy = false;
            }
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
        ServerAccountDescriptor? account = _accountProvider();
        if (session is null || account is null || !_dialog.HoldsOwnProfile)
        {
            return;
        }

        string scopeKey = account.ScopeKey;
        OwnProfile own = _profiles.Of(scopeKey);
        PickedMediaFile? file = await _filePicker.PickImageAsync(ct).ConfigureAwait(true);
        if (file is null || own.IsDropped || !this.IsSignedInAs(scopeKey))
        {
            return;
        }

        int departures = _dialog.Departures;
        _dialog.IsBusy = true;
        try
        {
            bool isAvatar = purpose == StorageObjectPurpose.UserAvatar;
            int turn = _dialog.Notice.Turn;
            Guid objectId = Guid.Empty;

            // The upload itself changes nothing on the profile, so a save does not wait for it.
            bool uploaded = await _dialog.Notice
                .RunAsync(async () =>
                {
                    (OpStatus status, Guid id) = await session.UploadProfileImageAsync(purpose, file, ct).ConfigureAwait(true);
                    objectId = id;
                    return status == OpStatus.Ok && id == Guid.Empty ? OpStatus.Fault : status;
                }, this.UploadRefusalText)
                .ConfigureAwait(true);
            if (!uploaded || own.IsDropped || !this.IsSignedInAs(scopeKey))
            {
                return;
            }

            bool done = await this.ChangeOwnProfileAsync(
                    scopeKey,
                    own,
                    session,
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
                    ct,
                    turn)
                .ConfigureAwait(true);

            if (done && turn == _dialog.Notice.Turn)
            {
                _dialog.StatusBannerText = _dialog.L.ProfileSavedBanner;
            }
        }
        finally
        {
            if (departures == _dialog.Departures)
            {
                _dialog.IsBusy = false;
            }
        }
    }

    // Conflict is the upload request's storage-full answer.
    private string UploadRefusalText(OpStatus status)
        => status switch
        {
            OpStatus.Conflict => _dialog.L.DeliveryFailureStorageFull,
            OpStatus.Forbidden or OpStatus.Unauthorized => _dialog.L.OmnichannelErrorNoPermission,
            OpStatus.RateLimited => _dialog.L.RateLimitedNotice,
            OpStatus.Ok or OpStatus.NotFound or OpStatus.Invalid or OpStatus.Unavailable or OpStatus.Fault or OpStatus.Stale or _ => _dialog.L.ActionFailedNotice,
        };

    // A stored change is applied whatever the dialog did meanwhile; `turn` only decides where a failure is told.
    private Task<bool> ChangeOwnProfileAsync(
        string scopeKey,
        OwnProfile own,
        IProfileWorkspaceSession session,
        Func<MemberProfileModel, Task<(OpStatus Status, MemberProfileModel? Profile)>> send,
        byte[]? avatarBytes,
        byte[]? coverBytes,
        CancellationToken ct,
        int? turn = null)
        => _dialog.Notice.RunAsync(
            () => own.ChangeAsync(
                () => session.ReadOwnProfileAsync(ct),
                () => this.IsSignedInAs(scopeKey),
                send,
                updated => updated with
                {
                    AvatarBytes = avatarBytes ?? updated.AvatarBytes,
                    CoverBytes = coverBytes ?? updated.CoverBytes,
                },
                stored =>
                {
                    if (this.IsSignedInAs(scopeKey))
                    {
                        _dialog.ShowStored(stored);
                        // Also after a cover: the name or picture may have been changed on another device.
                        _onOwnProfileUpdated?.Invoke(stored);
                    }
                },
                ct),
            turn: turn);

    private bool IsSignedInAs(string scopeKey)
        => string.Equals(_accountProvider()?.ScopeKey, scopeKey, StringComparison.Ordinal);
}

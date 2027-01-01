// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Contacts.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.SignIn;
using Nx.UI.ViewModels.Workspace.Notices;

namespace Nx.UI.ViewModels.Workspace.Profile;

/// <summary>
/// ViewModel for the Zalo-style User and Colleague Profile dialog with S3-backed avatar and cover photo uploads.
/// </summary>
public sealed partial class ProfileDialogViewModel : ObservableObject
{
    private readonly LocalizationService _loc;
    private readonly Func<IProfileWorkspaceSession?> _sessionProvider;
    private readonly Func<ServerAccountDescriptor?> _accountProvider;
    private readonly OwnProfileStore _ownProfiles = new();

    // The account whose profile the dialog was opened for.
    private string? _shownScopeKey;
    private int _openings;

    /// <summary>Initializes a new <see cref="ProfileDialogViewModel"/>.</summary>
    public ProfileDialogViewModel(
        LocalizationService localization,
        IFilePickerService filePicker,
        Func<IProfileWorkspaceSession?> sessionProvider,
        Func<ServerAccountDescriptor?> accountProvider,
        Action<MemberProfileModel>? onOwnProfileUpdated = null,
        Func<Guid, Task>? onStartDirectChat = null,
        Func<Guid, ContactRelationshipKind>? getRelationship = null,
        Func<Guid, Task<OpStatus>>? onSendFriendRequest = null,
        TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(filePicker);
        ArgumentNullException.ThrowIfNull(sessionProvider);
        ArgumentNullException.ThrowIfNull(accountProvider);

        _loc = localization;
        _sessionProvider = sessionProvider;
        _accountProvider = accountProvider;
        this.Card = new ProfileCard(localization);
        this.Form = new ProfileEditForm(time ?? TimeProvider.System);
        this.Changes = new ProfileOwnChanges(this, _ownProfiles, filePicker, sessionProvider, accountProvider, onOwnProfileUpdated);
        this.Actions = new ProfileMemberActions(this, onStartDirectChat, getRelationship, onSendFriendRequest);
        this.Notice = new ActionNotice(localization);
        this.LateNotice = new ActionNotice(localization);
        this.Notice.Late += this.LateNotice.Show;
    }

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L => _loc;

    /// <summary>The member shown.</summary>
    public ProfileCard Card { get; }

    /// <summary>The inputs of the edit page.</summary>
    public ProfileEditForm Form { get; }

    /// <summary>Save and picture uploads of the own profile.</summary>
    public ProfileOwnChanges Changes { get; }

    /// <summary>Message and friend request.</summary>
    public ProfileMemberActions Actions { get; }

    /// <summary>True when the Profile dialog is visible.</summary>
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

    /// <summary>Why the profile, the picture, the chat or the friend request was not done.</summary>
    public ActionNotice Notice { get; }

    /// <summary>The same, for an answer that came after the dialog was closed or showed another profile.</summary>
    public ActionNotice LateNotice { get; }

    /// <summary>Transient confirmation banner text.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatusBanner))]
    public partial string StatusBannerText { get; set; } = string.Empty;

    /// <summary>True when <see cref="StatusBannerText"/> is non-empty.</summary>
    public bool HasStatusBanner => !string.IsNullOrEmpty(this.StatusBannerText);

    // How often an account was left: a call that started before the last time changes nothing on screen.
    internal int Departures { get; private set; }

    // Only a profile that was read can be changed: a change built on less would blank what the server holds.
    internal bool HoldsOwnProfile
        => this.IsOwnProfile
            && _accountProvider() is { } account
            && account.MemberId == this.Card.MemberId
            && this.Keeps(account.ScopeKey);

    /// <summary>True while a profile read of this account is held.</summary>
    public bool Keeps(string scopeKey) => _ownProfiles.Find(scopeKey) is not null;

    /// <summary>
    /// The shell shows another account, or none: the dialog closes and keeps nothing on screen, and what is still on its
    /// way is not told.
    /// </summary>
    public void LeaveAccount()
    {
        _openings++;
        this.Departures++;
        _shownScopeKey = null;
        this.Notice.Forget();
        this.LateNotice.Clear();
        this.IsOpen = false;
        this.IsEditing = false;
        this.IsOwnProfile = false;
        this.IsBusy = false;
        this.StatusBannerText = string.Empty;
        this.Card.Clear();
        this.Form.Clear();
        this.Actions.CanSendFriendRequestToMember = false;
    }

    /// <summary>The account was signed out or its session ended: everything held about it goes.</summary>
    public void ForgetAccount(string scopeKey)
    {
        ArgumentNullException.ThrowIfNull(scopeKey);

        _ownProfiles.Drop(scopeKey);
        if (string.Equals(_shownScopeKey, scopeKey, StringComparison.Ordinal))
        {
            this.LeaveAccount();
        }
    }

    /// <summary>Opens the signed-in member's own profile dialog.</summary>
    public Task OpenOwnProfileAsync(CancellationToken ct = default)
        => this.OpenMemberProfileAsync(null, isOwn: true, ct);

    /// <summary>Opens a colleague's or own profile dialog.</summary>
    public async Task OpenMemberProfileAsync(Guid? memberId, bool isOwn = false, CancellationToken ct = default)
    {
        IProfileWorkspaceSession? session = _sessionProvider();
        ServerAccountDescriptor? account = _accountProvider();
        if (session is null || account is null)
        {
            return;
        }

        // Nothing of another member stays on screen while this one is read.
        if (this.Card.MemberId != (memberId ?? account.MemberId))
        {
            this.Card.Clear();
            this.Actions.CanSendFriendRequestToMember = false;
        }

        _shownScopeKey = account.ScopeKey;
        this.IsOwnProfile = isOwn || memberId is null || memberId == account.MemberId;
        this.IsEditing = false;
        this.StatusBannerText = string.Empty;
        this.Notice.Clear();
        this.Card.ClearPictures();
        this.IsOpen = true;
        int opening = ++_openings;

        // The own profile is read after the changes already on their way, so it cannot be older than them.
        OwnProfile? own = this.IsOwnProfile ? _ownProfiles.Of(account.ScopeKey) : null;
        if (own is not null)
        {
            await own.Order.WaitAsync(ct).ConfigureAwait(true);
        }

        try
        {
            if (own is { IsDropped: true })
            {
                return;
            }

            (OpStatus status, MemberProfileModel? profile) = await SessionCallGuard
                .RunAsync(() => session.GetMemberProfileAsync(memberId, ct), (OpStatus.Fault, null))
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
                this.Show(profile!);
                return;
            }

            this.Notice.Show(_loc.ActionFailedNotice);
            if (this.IsOwnProfile && this.Card.MemberId != account.MemberId)
            {
                this.Show(own?.Stored ?? new MemberProfileModel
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

        this.Form.Show(this.ShownValues());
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

    // An open edit form keeps what the member typed; the other fields follow.
    internal void ShowStored(MemberProfileModel stored)
    {
        if (!this.HoldsOwnProfile)
        {
            return;
        }

        if (!this.IsEditing)
        {
            this.Show(stored);
            return;
        }

        ProfileFormValues typed = this.Form.Typed(this.Card.Gender);
        ProfileFormValues before = this.ShownValues();
        this.Show(stored);
        this.Form.Show(ProfileFormValues.Merge(typed, before, this.ShownValues()));
    }

    private void Show(MemberProfileModel profile)
    {
        this.Card.Apply(profile);
        this.Actions.Offer(profile.MemberId);
    }

    internal ProfileFormValues ShownValues() => ProfileFormValues.Of(this.Card.ToModel());
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Identity.Abstractions;

namespace Nx.Web.ViewModels.Screens.People;

/// <summary>
/// State of <c>/members/{id}</c>: one member of the directory, with that member's devices and latest audit entries. The
/// actions and their dialogs are those of <see cref="MembersScreen"/>.
/// </summary>
public sealed class MemberPageScreen
{
    private readonly Guid _memberId;
    private bool _reading;
    private readonly Func<Task<OpStatus>> _signOutEverywhere;
    private bool _left;

    /// <summary>Initializes the page.</summary>
    /// <param name="directory">The member list and its dialogs.</param>
    /// <param name="devices">Accessor of the live device-session client.</param>
    /// <param name="compliance">Accessor of the live compliance client.</param>
    /// <param name="can">Permission check.</param>
    /// <param name="memberId">The member shown.</param>
    /// <param name="signOut">Signs the portal out; called when the current device session is revoked.</param>
    /// <param name="signOutEverywhere">Ends every session of the caller's own account, this one included.</param>
    public MemberPageScreen(
        MembersScreen directory,
        Func<IDeviceSessionSocketClient?> devices,
        Func<IComplianceSocketClient?> compliance,
        Func<string, bool> can,
        Guid memberId,
        Func<Task> signOut,
        Func<Task<OpStatus>> signOutEverywhere)
    {
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(signOutEverywhere);
        _signOutEverywhere = signOutEverywhere;
        _memberId = memberId;
        this.Directory = directory;
        this.Devices = new DeviceSessionsScreen(devices, memberId, signOut);
        this.Activity = new MemberActivityScreen(compliance, can, memberId);
    }

    /// <summary>Gets the member list and its dialogs.</summary>
    public MembersScreen Directory { get; }

    /// <summary>Gets the member's device sessions.</summary>
    public DeviceSessionsScreen Devices { get; }

    /// <summary>Gets the member's latest audit entries.</summary>
    public MemberActivityScreen Activity { get; }

    /// <summary>Gets the member, or null unless <see cref="State"/> is <see cref="MemberPageState.Ready"/> or erased.</summary>
    public MemberRow? Member => this.Directory.Find(_memberId);

    /// <summary>Gets what the page has to show.</summary>
    public MemberPageState State
    {
        get
        {
            if (!this.Directory.HasLoaded)
            {
                return this.Directory.ListErrorKey is null ? MemberPageState.Loading : MemberPageState.Failed;
            }

            MemberRow? member = this.Member;
            if (member is null)
            {
                // A reload asks for this member again: not found is said only once that answer is in.
                if (_reading)
                {
                    return MemberPageState.Loading;
                }

                return this.Directory.ListErrorKey is null ? MemberPageState.NotFound : MemberPageState.Failed;
            }

            return member.IsErased ? MemberPageState.Erased : MemberPageState.Ready;
        }
    }

    /// <summary>Gets a value indicating whether the devices part is shown.</summary>
    public bool ShowsDevices => this.State == MemberPageState.Ready && this.Directory.CanSeeDevices(this.Member!);

    /// <summary>Gets a value indicating whether "end all sessions" is offered.</summary>
    public bool CanEndAll => this.ShowsDevices && this.Devices.Rows.Count > 0;

    /// <summary>Gets a value indicating whether "end all sessions" waits to be confirmed or, for the own account, to be answered.</summary>
    public bool IsConfirmingEndAll { get; private set; }

    /// <summary>Gets a value indicating whether the request that ends the caller's own sessions is in flight.</summary>
    public bool IsEndingOwn { get; private set; }

    /// <summary>Gets the localization key of why the caller's own sessions could not be ended, or null.</summary>
    public string? EndAllErrorKey { get; private set; }

    /// <summary>Gets a value indicating whether the page holds input or a request that a silent update must wait for.</summary>
    public bool IsBusy => !_left
        && (this.Directory.HasOpenDialog || this.Directory.IsBusy || this.Devices.IsBusy || this.Devices.PendingRevoke is not null || this.IsConfirmingEndAll);

    /// <summary>Asks for confirmation of "end all sessions".</summary>
    public void OpenEndAll()
    {
        if (this.CanEndAll && !this.Devices.IsBusy)
        {
            this.EndAllErrorKey = null;
            this.IsConfirmingEndAll = true;
        }
    }

    /// <summary>Closes the confirmation.</summary>
    public void CancelEndAll() => this.IsConfirmingEndAll = false;

    /// <summary>
    /// Ends the sessions after the confirmation. The own account is signed out everywhere with one request, whose failure
    /// stays in the confirmation; another member's sessions are ended one after another. A run goes on when the page is
    /// left, but reports nothing any more.
    /// </summary>
    /// <param name="time">Time source of the pause between two requests.</param>
    /// <param name="progressed">Called as the run advances.</param>
    /// <param name="ct">The caller's token.</param>
    /// <returns>Whether the page must load again, and whether every session ended.</returns>
    public async Task<(bool Reload, bool Ended)> EndAllAsync(TimeProvider time, Action progressed, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(progressed);
        if (!this.IsConfirmingEndAll || this.IsEndingOwn || this.Member is not { } member)
        {
            return default;
        }

        if (this.Directory.IsSelf(member))
        {
            this.IsEndingOwn = true;
            this.EndAllErrorKey = null;
            OpStatus status;
            try
            {
                status = await _signOutEverywhere().ConfigureAwait(false);
            }
            finally
            {
                this.IsEndingOwn = false;
            }

            this.EndAllErrorKey = status == OpStatus.Ok ? null : ScreenErrors.ForStatus(status);
            return (false, status == OpStatus.Ok);
        }

        this.IsConfirmingEndAll = false;
        await this.Devices.RevokeAllAsync(time, () =>
        {
            if (!_left)
            {
                progressed();
            }
        }, ct).ConfigureAwait(false);
        return (!_left, !_left && !this.Devices.HasFailures);
    }

    /// <summary>Tells the screen that its page is gone.</summary>
    public void Leave()
    {
        _left = true;
        this.IsConfirmingEndAll = false;
        this.Devices.CancelRevoke();
    }

    /// <summary>
    /// Loads the member, then the parts the caller may see. Each part keeps its own error, so a partly loaded page shows
    /// what it has.
    /// </summary>
    /// <param name="memberLoaded">Called once the member is known, before the parts are requested.</param>
    /// <param name="ct">The caller's token.</param>
    public async Task LoadAsync(Action? memberLoaded = null, CancellationToken ct = default)
    {
        await this.LoadMemberAsync(ct).ConfigureAwait(false);
        memberLoaded?.Invoke();
        await this.LoadPartsAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Loads the member alone, for a page that shows only who they are.</summary>
    public async Task LoadMemberAsync(CancellationToken ct = default)
    {
        _reading = true;
        try
        {
            await this.Directory.LoadAsync(ct).ConfigureAwait(false);
            await this.Directory.IncludeAsync(_memberId, ct).ConfigureAwait(false);
        }
        finally
        {
            _reading = false;
        }
    }

    /// <summary>Loads the devices and the activity of the member that was loaded.</summary>
    public async Task LoadPartsAsync(CancellationToken ct = default)
    {
        if (this.State != MemberPageState.Ready)
        {
            return;
        }

        Task devices = this.ShowsDevices ? this.Devices.LoadAsync(ct) : Task.CompletedTask;
        await Task.WhenAll(devices, this.Activity.LoadAsync(ct)).ConfigureAwait(false);
    }
}

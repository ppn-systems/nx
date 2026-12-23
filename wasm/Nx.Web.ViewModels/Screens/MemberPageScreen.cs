// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Socket.Abstractions;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// State of <c>/members/{id}</c>: one member of the directory, with that member's devices and latest audit entries. The
/// actions and their dialogs are those of <see cref="MembersScreen"/>.
/// </summary>
public sealed class MemberPageScreen
{
    private readonly Guid _memberId;
    private bool _reading;

    /// <summary>Initializes the page.</summary>
    /// <param name="directory">The member list and its dialogs.</param>
    /// <param name="devices">Accessor of the live device-session client.</param>
    /// <param name="compliance">Accessor of the live compliance client.</param>
    /// <param name="can">Permission check.</param>
    /// <param name="memberId">The member shown.</param>
    /// <param name="signOut">Signs the portal out; called when the current device session is revoked.</param>
    public MemberPageScreen(
        MembersScreen directory,
        Func<IDeviceSessionSocketClient?> devices,
        Func<IComplianceSocketClient?> compliance,
        Func<string, bool> can,
        Guid memberId,
        Func<Task> signOut)
    {
        ArgumentNullException.ThrowIfNull(directory);
        _memberId = memberId;
        this.Directory = directory;
        this.Devices = new SessionsScreen(devices, memberId, signOut);
        this.Activity = new MemberActivityScreen(compliance, can, memberId);
    }

    /// <summary>Gets the member list and its dialogs.</summary>
    public MembersScreen Directory { get; }

    /// <summary>Gets the member's device sessions.</summary>
    public SessionsScreen Devices { get; }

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

    /// <summary>Gets the roles of the member by display name; a slug with no known role is shown as it is.</summary>
    public string[] RoleNames => this.Member is null
        ? []
        : [.. this.Member.RoleSlugs.Select(slug => this.Directory.Roles.FirstOrDefault(r => string.Equals(r.Slug, slug, StringComparison.Ordinal))?.DisplayName ?? slug)];

    /// <summary>
    /// Loads the member, then the parts the caller may see. Each part keeps its own error, so a partly loaded page shows
    /// what it has.
    /// </summary>
    /// <param name="memberLoaded">Called once the member is known, before the parts are requested.</param>
    /// <param name="ct">The caller's token.</param>
    public async Task LoadAsync(Action? memberLoaded = null, CancellationToken ct = default)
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

        memberLoaded?.Invoke();
        if (this.State != MemberPageState.Ready)
        {
            return;
        }

        Task devices = this.ShowsDevices ? this.Devices.LoadAsync(ct) : Task.CompletedTask;
        await Task.WhenAll(devices, this.Activity.LoadAsync(ct)).ConfigureAwait(false);
    }
}

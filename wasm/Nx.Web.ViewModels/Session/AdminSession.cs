// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Sessions;
using Nx.Socket.Chat.Abstractions;
using Nx.Socket.Connection;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.Compliance;
using Nx.Socket.Identity.Members;
using Nx.Socket.Identity.Sessions;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Storage.Abstractions;
using Nx.Web.ViewModels.Abstractions;
using Nx.Web.ViewModels.Configuration;
using Nx.Web.ViewModels.Screens.Crm;
using Nx.Web.ViewModels.Screens.Crm.CustomerBook;

namespace Nx.Web.ViewModels.Session;

/// <summary>
/// Signed-in administrator session: sign-in, persistent restore on the next visit, cross-tab sign-out,
/// reconnect with backoff and the administration access gate.
/// </summary>
/// <remarks>
/// The only persisted data is the <see cref="VaultEntry"/>. The token rotates on every restore, so the whole
/// read-vault, authenticate, write-vault sequence runs inside one cross-tab lock and always re-reads the vault first.
/// The vault is cleared only when the server answered and rejected the token, never on a network failure.
/// </remarks>
public sealed class AdminSession : IAsyncDisposable
{
    /// <summary>Name of the cross-tab lock guarding token rotation.</summary>
    public const string LockName = "nx-admin-session";

    private const string DeviceName = "Web admin";

    private readonly ServerOptions _options;
    private readonly string _pageHost;
    private readonly ISessionVault _vault;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly List<IDisposable> _subscriptions = [];
    private readonly PendingSignIn _pending = new();
    private readonly SessionConnector _connector;
    private readonly SessionVaultKeeper _keeper;
    private readonly SessionRestorer _restorer;
    private readonly ReconnectLoop _reconnect;
    private readonly ServerTrust _trust;

    private ISocketSession? _session;
    private IDisposable? _vaultSubscription;
    private Guid _deviceSessionId;
    private bool _disposed;

    // Cancels the restore that runs at page start; the reconnect loop has its own source.
    private CancellationTokenSource _restores;
    private int _signOuts;
    private string _serverBeforeChoosing = string.Empty;
    private AdminState _stateBeforeChoosing = AdminState.SignedOut;

    /// <summary>Initializes a new <see cref="AdminSession"/>.</summary>
    /// <param name="options">Server configuration.</param>
    /// <param name="pageHost">Host name the page is served from (decides whether <c>ws://</c> is acceptable).</param>
    /// <param name="factory">Creates socket sessions.</param>
    /// <param name="vault">Browser storage for the session entry.</param>
    /// <param name="crossTabLock">Cross-tab lock.</param>
    /// <param name="time">Time source for backoff delays.</param>
    /// <param name="trust">Decides which server key the connection is pinned to.</param>
    public AdminSession(
        ServerOptions options,
        string pageHost,
        ISocketSessionFactory factory,
        ISessionVault vault,
        ICrossTabLock crossTabLock,
        TimeProvider time,
        ServerTrust trust)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(trust);
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(vault);
        ArgumentNullException.ThrowIfNull(crossTabLock);
        ArgumentNullException.ThrowIfNull(time);

        _options = options;
        _trust = trust;
        _pageHost = pageHost ?? string.Empty;
        _vault = vault;
        _connector = new SessionConnector(factory, () => this.UpdateRequired?.Invoke());
        _keeper = new SessionVaultKeeper(vault, crossTabLock, this.RaiseChanged);
        _restorer = new SessionRestorer(_connector, _keeper, vault, crossTabLock, () => _signOuts, time);
        _restores = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _reconnect = new ReconnectLoop(
            time,
            _lifetime.Token,
            () => this.State,
            () => _session is { IsNegotiated: true },
            () => this.IsOffline,
            offline =>
            {
                this.IsOffline = offline;
                this.RaiseChanged();
            },
            this.AttemptRestoreAsync,
            this.LocalSignOut);
        this.ConfigStatus = options.Validate(_pageHost);
    }

    /// <summary>Raised after any observable state change.</summary>
    public event Action? Changed;

    /// <summary>Raised when the server requires a different wire protocol version (a newer portal build exists).</summary>
    public event Action? UpdateRequired;

    /// <summary>Gets the server key trust decision (drives the confirmation, mismatch and retry screens).</summary>
    public ServerTrust Trust => _trust;

    /// <summary>Gets the configuration validation result.</summary>
    public ServerConfigStatus ConfigStatus { get; }

    /// <summary>Gets the routing state.</summary>
    public AdminState State { get; private set; } = AdminState.Starting;

    /// <summary>Gets a value indicating whether the connection is currently lost (the "Mất kết nối" banner).</summary>
    public bool IsOffline { get; private set; }

    /// <summary>
    /// Gets a value indicating whether the current session cannot be restored after the tab is closed because
    /// browser storage refused the token. The session itself stays signed in on the in-memory token.
    /// </summary>
    public bool SessionNotSaved => _keeper.SessionNotSaved;

    /// <summary>Gets a value indicating whether the last sign-out happened because the account lacks administration rights.</summary>
    public bool NoAdminAccess { get; private set; }

    /// <summary>Gets the privacy-notice version the member is asked to acknowledge (valid in <see cref="AdminState.PrivacyNoticeRequired"/>).</summary>
    public int PrivacyNoticeVersion { get; private set; }

    /// <summary>
    /// Gets a value indicating whether this build carries the text of <see cref="PrivacyNoticeVersion"/>. When it does
    /// not, the page is out of date (or ahead of the server) and no acknowledgement is recorded.
    /// </summary>
    public bool CanShowPrivacyNotice => this.PrivacyNoticeVersion == PrivacyNoticeText.CurrentVersion;

    /// <summary>Gets the server selection (the configured default or the address the user typed).</summary>
    public ServerSelection Selection => _trust.Selection;

    /// <summary>Gets the configured organization slug; empty (the form asks) for any server other than the configured one.</summary>
    public string ConfiguredOrganizationSlug => this.Selection.IsConfiguredServer ? _options.OrganizationSlug : string.Empty;

    /// <summary>Gets the signed-in organization slug.</summary>
    public string OrganizationSlug { get; private set; } = string.Empty;

    /// <summary>
    /// Gets the signed-in organization's name, kept current by the server's push; empty when signed out. It stays in
    /// memory only.
    /// </summary>
    public string OrganizationName { get; private set; } = string.Empty;

    /// <summary>Shows a new name of the organization at once, before the server's push arrives.</summary>
    public void ApplyOrganizationName(string name)
    {
        if (string.IsNullOrEmpty(name) || _session is null || string.Equals(name, this.OrganizationName, StringComparison.Ordinal))
        {
            return;
        }

        this.OrganizationName = name;
        this.RaiseChanged();
    }

    /// <summary>Gets the storage object of the organization's logo; empty when it has none. Kept current like the name.</summary>
    public Guid OrganizationLogoId { get; private set; }

    /// <summary>Takes a new logo of the organization at once, before the server's push arrives.</summary>
    public void ApplyOrganizationLogo(Guid logoId)
    {
        if (_session is null || logoId == this.OrganizationLogoId)
        {
            return;
        }

        this.OrganizationLogoId = logoId;
        this.RaiseChanged();
    }

    /// <summary>Gets the signed-in display name.</summary>
    public string DisplayName { get; private set; } = string.Empty;

    /// <summary>Gets the signed-in member id.</summary>
    public Guid MemberId { get; private set; }

    /// <summary>
    /// Gets a value indicating whether the signed-in member has an administrator's rank or more, which some requests take
    /// on top of a permission. The server says so; it is followed when it changes.
    /// </summary>
    public bool IsOrganizationAdmin { get; private set; }

    /// <summary>Gets the in-memory effective permissions.</summary>
    public PermissionSet Permissions { get; private set; } = PermissionSet.Empty;

    /// <summary>Gets the device-session client of the live connection, or null when not connected.</summary>
    public IDeviceSessionSocketClient? DeviceSessions => _session?.DeviceSessions;

    /// <summary>Gets the member client of the live connection, or null when not connected.</summary>
    public IMemberSocketClient? Members => _session?.Members;

    /// <summary>Gets the role client of the live connection, or null when not connected.</summary>
    public IRoleSocketClient? Roles => _session?.Roles;

    /// <summary>Gets the compliance client of the live connection, or null when not connected.</summary>
    public IComplianceSocketClient? Compliance => _session?.Compliance;

    /// <summary>Gets the staff-record client of the live connection, or null when not connected.</summary>
    public IStaffRecordSocketClient? StaffRecords => _session?.StaffRecords;

    /// <summary>Gets the organization-unit client of the live connection, or null when not connected.</summary>
    public IOrganizationUnitSocketClient? Units => _session?.Units;

    /// <summary>Gets the organization-settings client of the live connection, or null when not connected.</summary>
    public IOrganizationSettingsSocketClient? Settings => _session?.Settings;

    /// <summary>Gets the storage client of the live connection, or null when not connected.</summary>
    public IStorageSocketClient? Storage => _session?.Storage;

    /// <summary>Gets the file library client of the current session, or null.</summary>
    public IFileLibrarySocketClient? Library => _session?.Library;

    /// <summary>Gets the channel-account client of the live connection, or null when not connected.</summary>
    // The layout lists these in every state, and a temporary password is answered the change and the sign-out only. Null
    // until then, so that the list is read once the password is changed.
    public IChannelAccountSocketClient? ChannelAccounts
        => this.State == AdminState.MustChangePassword ? null : _session?.ChannelAccounts;

    /// <summary>Gets the live channel operations client when signed in.</summary>
    public IChannelOperationSocketClient? ChannelOperations
        => this.State == AdminState.MustChangePassword ? null : _session?.ChannelOperations;

    /// <summary>Gets the routing client of the live connection, or null when not connected.</summary>
    public IRoutingSocketClient? Routing => _session?.Routing;

    /// <summary>Gets the customer-care figures client of the current session.</summary>
    public ICareReportSocketClient? CareReports => _session?.CareReports;

    /// <summary>Gets the tag client of the live connection, or null.</summary>
    public ITagSocketClient? Tags => _session?.Tags;

    /// <summary>Gets the deal client of the live connection, or null.</summary>
    public IDealSocketClient? Deals => _session?.Deals;

    /// <summary>Gets the clients of the customer records, or null while not connected.</summary>
    public CustomerRecordClients? Crm
        => _session is { } live
            ? new CustomerRecordClients(live.ChannelContacts, live.Customers, live.Deals, live.FollowUps, live.Conversations, live.Tags)
            : null;

    /// <summary>Gets the customer-list client of the live connection, or null.</summary>
    public ICustomerSocketClient? Customers => _session?.Customers;

    /// <summary>Gets the client of the book of all customers on the live connection, or null.</summary>
    public ICustomerBookSocketClient? CustomerBook => _session?.CustomerBook;

    /// <summary>Gets the clients of the table of all customers, or null while not connected.</summary>
    public CustomerBookClients? Book
        => _session is { } live
            ? new CustomerBookClients(live.CustomerBook, live.Deals, live.Tags, live.ChannelAccounts, live.ChannelContacts, live.Conversations)
            : null;

    /// <summary>Gets the task client of the live connection, or null.</summary>
    public IFollowUpSocketClient? FollowUps => _session?.FollowUps;

    /// <summary>Gets the announcement client of the live session, or null.</summary>
    public IAnnouncementSocketClient? Announcements => _session?.Announcements;

    /// <summary>Gets the quick-reply client of the live connection, or null.</summary>
    public IQuickReplySocketClient? QuickReplies => _session?.QuickReplies;

    /// <summary>Gets the room-administration client of the live connection, or null.</summary>
    public IRoomAdministrationSocketClient? RoomAdministration => _session?.RoomAdministration;

    /// <summary>Returns whether the signed-in member holds <paramref name="node"/>.</summary>
    public bool Can(string node) => this.Permissions.Has(node);

    /// <summary>Reads the vault and tries to restore the previous session; shows sign-in when there is none.</summary>
    public async Task StartAsync(CancellationToken ct = default)
    {
        if (this.ConfigStatus == ServerConfigStatus.Unavailable)
        {
            // Offline: the configuration is unknown, so nothing can connect. The shell shows the offline state
            // and the page reloads itself once the configuration can be downloaded again.
            this.State = AdminState.Starting;
            this.IsOffline = true;
            this.RaiseChanged();
            return;
        }

        if (this.ConfigStatus == ServerConfigStatus.NoDefaultServer)
        {
            await this.Selection.InitializeAsync(ct).ConfigureAwait(false);
            if (this.Selection.HasServer)
            {
                await this.StartForSelectedServerAsync(ct).ConfigureAwait(false);
                return;
            }

            _stateBeforeChoosing = AdminState.SignedOut;
            this.State = AdminState.ChoosingServer;
            this.RaiseChanged();
            return;
        }

        if (this.ConfigStatus != ServerConfigStatus.Valid)
        {
            this.State = AdminState.ConfigurationError;
            this.RaiseChanged();
            return;
        }

        await this.StartForSelectedServerAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Gets a value indicating whether another server can be chosen while the stored sign-in is being retried.</summary>
    public bool CanChangeServerWhileOffline
        => this.State == AdminState.Starting && this.IsOffline && this.ConfigStatus != ServerConfigStatus.Unavailable;

    /// <summary>Opens the choose-server screen: while signed out, at the server trust screen, or while offline at start.</summary>
    public void BeginChooseServer()
    {
        if (this.State is not (AdminState.SignedOut or AdminState.ServerTrustRequired) && !this.CanChangeServerWhileOffline)
        {
            throw new InvalidOperationException("The server can only be changed while signed out.");
        }

        if (this.State == AdminState.Starting)
        {
            // A reply that arrives after another server is chosen must not be stored under that server.
            this.StopRestores();
            _serverBeforeChoosing = this.Selection.HostKey;
        }

        _stateBeforeChoosing = this.State;
        this.State = AdminState.ChoosingServer;
        this.RaiseChanged();
    }

    /// <summary>Gets a value indicating whether the choose-server screen can be left (a server is selected).</summary>
    public bool CanCancelChooseServer => this.Selection.HasServer;

    /// <summary>Leaves the choose-server screen without changing the server.</summary>
    public void CancelChooseServer()
    {
        if (this.State != AdminState.ChoosingServer || !this.CanCancelChooseServer)
        {
            return;
        }

        this.State = _stateBeforeChoosing;
        this.RaiseChanged();
        if (this.State == AdminState.Starting)
        {
            this.StartLoop(initialDelay: true);
        }
    }

    /// <summary>Selects the typed server; on success trust is resolved again for the new server.</summary>
    public async Task<ServerChoiceResult> ChooseServerAsync(string? input, CancellationToken ct = default)
    {
        if (this.State != AdminState.ChoosingServer)
        {
            throw new InvalidOperationException("Not choosing a server.");
        }

        ServerChoiceResult result = await this.Selection.TryChooseAsync(input, ct).ConfigureAwait(false);
        if (result == ServerChoiceResult.Accepted)
        {
            await this.RestartForNewServerAsync(ct).ConfigureAwait(false);
        }

        return result;
    }

    /// <summary>Returns to the configured server.</summary>
    public async Task UseConfiguredServerAsync(CancellationToken ct = default)
    {
        if (this.State != AdminState.ChoosingServer)
        {
            throw new InvalidOperationException("Not choosing a server.");
        }

        if (!this.Selection.HasConfiguredServer)
        {
            throw new InvalidOperationException("No default server is configured.");
        }

        await this.Selection.ResetToConfiguredAsync(ct).ConfigureAwait(false);
        await this.RestartForNewServerAsync(ct).ConfigureAwait(false);
    }

    private async Task RestartForNewServerAsync(CancellationToken ct)
    {
        _vaultSubscription?.Dispose();
        _vaultSubscription = null;
        _pending.Reset();
        this.IsOffline = false;
        if (_stateBeforeChoosing == AdminState.Starting && this.Selection.HostKey != _serverBeforeChoosing)
        {
            // A token that storage refused belongs to the server left behind.
            _keeper.ClearUnsaved();
        }

        await _trust.ResetAsync().ConfigureAwait(false);
        await this.StartForSelectedServerAsync(ct).ConfigureAwait(false);
    }

    private async Task StartForSelectedServerAsync(CancellationToken ct)
    {
        await _trust.ResolveAsync(ct).ConfigureAwait(false);
        if (_trust.State != ServerTrustState.Pinned)
        {
            this.State = AdminState.ServerTrustRequired;
            this.RaiseChanged();
            return;
        }

        await this.ContinueStartAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Confirms the displayed server fingerprint, pins the key and continues starting.</summary>
    public async Task ConfirmServerKeyAsync(CancellationToken ct = default)
    {
        await _trust.ConfirmAsync(ct).ConfigureAwait(false);
        await this.ContinueAfterTrustChangeAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Declines the displayed server fingerprint; nothing is stored and nothing connects.</summary>
    public void DeclineServerKey()
    {
        _trust.Decline();
        this.RaiseChanged();
    }

    /// <summary>Forgets the stored server key (the only way out of a key mismatch) and resolves again.</summary>
    public async Task ForgetServerAsync(CancellationToken ct = default)
    {
        await _trust.ForgetAsync(ct).ConfigureAwait(false);
        await this.ContinueAfterTrustChangeAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Probes the server key again after a decline or a network failure.</summary>
    public async Task RetryServerProbeAsync(CancellationToken ct = default)
    {
        if (this.State != AdminState.ServerTrustRequired || _trust.State is ServerTrustState.Mismatch or ServerTrustState.ConfirmationRequired)
        {
            return;
        }

        await _trust.ResolveAsync(ct).ConfigureAwait(false);
        await this.ContinueAfterTrustChangeAsync(ct).ConfigureAwait(false);
    }

    private async Task ContinueAfterTrustChangeAsync(CancellationToken ct)
    {
        if (this.State != AdminState.ServerTrustRequired)
        {
            return;
        }

        if (_trust.State == ServerTrustState.Pinned)
        {
            await this.ContinueStartAsync(ct).ConfigureAwait(false);
        }
        else
        {
            this.RaiseChanged();
        }
    }

    private async Task ContinueStartAsync(CancellationToken ct)
    {
        _vaultSubscription = _vault.SubscribeChanges(this.OnVaultChanged);

        VaultEntry? entry = await _vault.ReadAsync().ConfigureAwait(false);
        if (entry is null)
        {
            this.State = AdminState.SignedOut;
            this.RaiseChanged();
            return;
        }

        // The splash from here on, also after the key confirmation or the choose-server screen.
        this.State = AdminState.Starting;
        this.RaiseChanged();

        // A sign-out, another server or the page closing stops this restore as it stops the loop.
        using CancellationTokenSource start = CancellationTokenSource.CreateLinkedTokenSource(ct, _restores.Token);
        RestoreOutcome outcome;
        try
        {
            outcome = await this.AttemptRestoreAsync(start.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return;
        }

        if (start.IsCancellationRequested)
        {
            return;
        }

        if (outcome == RestoreOutcome.Restored)
        {
            this.StartLoop(initialDelay: false);
        }
        else if (outcome == RestoreOutcome.Unreachable)
        {
            this.IsOffline = true;
            this.RaiseChanged();
            this.StartLoop(initialDelay: true);
        }
        else
        {
            // Rejected or the entry vanished: the vault is already cleared by the attempt.
            this.LocalSignOut();
        }
    }

    /// <summary>Signs in with email and password. The password is never stored.</summary>
    public async Task<SignInResult> SignInAsync(
        string organizationSlug,
        string email,
        string password,
        bool remember,
        CancellationToken ct = default)
    {
        this.NoAdminAccess = false;
        (ISocketSession? session, SignInProblem problem) = await _connector.ConnectAsync(ct).ConfigureAwait(false);
        if (session is null)
        {
            return new SignInResult(problem);
        }

        SignInWithPasswordOutcome outcome;
        try
        {
            Guid deviceId = await _vault.GetOrCreateDeviceIdAsync().ConfigureAwait(false);
            outcome = await session.DeviceSessions
                .SignInWithPasswordAsync(organizationSlug, email, password, deviceId, DeviceName, ct)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            await session.DisposeAsync().ConfigureAwait(false);
            throw;
        }
        catch (Exception ex) when (SessionTransport.IsUnanswered(ex, ct))
        {
            await session.DisposeAsync().ConfigureAwait(false);
            return FailedSignIn(RequestRejectionMapper.TryMap(ex, out OpStatus refused) ? refused : OpStatus.Ok);
        }

        if (outcome.Status != OpStatus.Ok)
        {
            await session.DisposeAsync().ConfigureAwait(false);
            return SessionTransport.IsTransient(outcome.Status)
                ? new SignInResult(SignInProblem.ServerBusy)
                : new SignInResult(SignInProblem.Rejected, outcome.Failure);
        }

        PermissionSet permissions = new(outcome.EffectivePermissions);
        if (!permissions.HasAdminAccess())
        {
            await this.RevokeQuietlyAsync(session, outcome.MemberId, outcome.DeviceSessionId, ct).ConfigureAwait(false);
            await session.DisposeAsync().ConfigureAwait(false);
            await _vault.ClearAsync().ConfigureAwait(false);
            this.NoAdminAccess = true;
            this.RaiseChanged();
            return new SignInResult(SignInProblem.NoAdminAccess);
        }

        this.Adopt(session, outcome.MemberId, outcome.DeviceSessionId, outcome.DisplayName, organizationSlug, outcome.OrganizationName, permissions);
        this.OrganizationLogoId = outcome.OrganizationLogoObjectId;
        this.IsOrganizationAdmin = outcome.IsOrganizationAdmin;

        if (outcome.MustChangePassword)
        {
            // Nothing is persisted until the temporary password is replaced.
            _pending.Set(outcome.SessionToken, remember);
            this.State = AdminState.MustChangePassword;
            this.RaiseChanged();
            return new SignInResult(SignInProblem.None);
        }

        _pending.Set(outcome.SessionToken, remember);
        (bool completed, OpStatus refusal) = await this.CompleteSignInAsync(ct).ConfigureAwait(false);
        if (!completed)
        {
            // The notice status could not be read: stay out of SignedIn and drop the freshly created device session.
            await this.RevokeQuietlyAsync(session, outcome.MemberId, outcome.DeviceSessionId, ct).ConfigureAwait(false);
            _pending.Reset();
            this.LocalSignOut();
            return FailedSignIn(refusal);
        }

        return new SignInResult(SignInProblem.None);
    }

    // A request that got no reply: the server refused it, or could not be reached.
    private static SignInResult FailedSignIn(OpStatus refusal)
        => refusal == OpStatus.Ok
            ? new SignInResult(SignInProblem.Unreachable)
            : new SignInResult(SessionTransport.IsTransient(refusal) ? SignInProblem.ServerBusy : SignInProblem.Rejected, Refusal: refusal);

    /// <summary>
    /// Finishes a sign-in whose password step is done: shows the notice gate when the current privacy notice is not
    /// acknowledged, otherwise stores the token and enters <see cref="AdminState.SignedIn"/>.
    /// </summary>
    /// <returns>
    /// Not completed when the notice status could not be read; nothing was changed then, and the refusal is as in
    /// <see cref="SessionTransport.ReadNoticeAsync"/>.
    /// </returns>
    private async Task<(bool Completed, OpStatus Refusal)> CompleteSignInAsync(CancellationToken ct)
    {
        ISocketSession? session = _session;
        if (session is null)
        {
            return (false, OpStatus.Ok);
        }

        (PrivacyNoticeStatusSnapshot? notice, OpStatus refusal) = await SessionTransport.ReadNoticeAsync(session.Compliance, ct).ConfigureAwait(false);
        if (notice is null)
        {
            return (false, refusal);
        }

        if (notice.NeedsAcknowledgement)
        {
            // Nothing is persisted and no poll loop runs until the notice is acknowledged.
            this.PrivacyNoticeVersion = notice.CurrentVersion;
            this.State = AdminState.PrivacyNoticeRequired;
            this.RaiseChanged();
            return (true, OpStatus.Ok);
        }

        await this.EnterSignedInAsync().ConfigureAwait(false);
        return (true, OpStatus.Ok);
    }

    private async Task EnterSignedInAsync()
    {
        if (!_pending.Stored)
        {
            await this.StoreAsync(_pending.Token, _pending.Remember).ConfigureAwait(false);
        }

        _pending.Reset();
        this.State = AdminState.SignedIn;
        this.IsOffline = false;
        this.RaiseChanged();
        this.StartLoop(initialDelay: false);
    }

    /// <summary>Records that the member accepted the displayed privacy notice; on success completes the sign-in.</summary>
    public async Task<OpStatus> AcknowledgePrivacyNoticeAsync(CancellationToken ct = default)
    {
        ISocketSession? session = _session;
        if (session is null || this.State != AdminState.PrivacyNoticeRequired)
        {
            return OpStatus.Unavailable;
        }

        // Never record a version whose text was not on screen.
        if (!this.CanShowPrivacyNotice)
        {
            return OpStatus.Invalid;
        }

        OpStatus status;
        try
        {
            status = await session.Compliance.AcknowledgePrivacyNoticeAsync(this.PrivacyNoticeVersion, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (SessionTransport.IsUnanswered(ex, ct))
        {
            return RequestRejectionMapper.TryMap(ex, out OpStatus refusal) ? refusal : OpStatus.Unavailable;
        }

        if (status == OpStatus.Ok)
        {
            await this.EnterSignedInAsync().ConfigureAwait(false);
        }

        return status;
    }

    /// <summary>Changes the caller's own password; when the sign-in required it, completes the sign-in.</summary>
    public async Task<PasswordWriteSnapshot> ChangePasswordAsync(string currentPassword, string newPassword, CancellationToken ct = default)
    {
        ISocketSession? session = _session;
        if (session is null)
        {
            return new PasswordWriteSnapshot(OpStatus.Unavailable);
        }

        PasswordWriteSnapshot reply;
        try
        {
            reply = await session.DeviceSessions.ChangeOwnPasswordAsync(currentPassword, newPassword, false, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (SessionTransport.IsUnanswered(ex, ct))
        {
            return new PasswordWriteSnapshot(RequestRejectionMapper.TryMap(ex, out OpStatus refusal) ? refusal : OpStatus.Unavailable);
        }

        if (reply.Status == OpStatus.Ok && this.State == AdminState.MustChangePassword)
        {
            if (!(await this.CompleteSignInAsync(ct).ConfigureAwait(false)).Completed)
            {
                // The password is already changed but the notice status is unreadable: sign in again with the new one.
                await this.RevokeQuietlyAsync(session, this.MemberId, _deviceSessionId, ct).ConfigureAwait(false);
                _pending.Reset();
                this.LocalSignOut();
            }
        }

        return reply;
    }

    /// <summary>Revokes this device session (signing out every tab) and clears the vault.</summary>
    public async Task SignOutAsync(CancellationToken ct = default)
    {
        // First: a resume still waiting for its reply must not store a token or adopt a session afterwards.
        this.SignalSignOut();
        ISocketSession? session = _session;
        try
        {
            if (session is not null && this.State is AdminState.SignedIn or AdminState.MustChangePassword or AdminState.PrivacyNoticeRequired)
            {
                await this.RevokeQuietlyAsync(session, this.MemberId, _deviceSessionId, ct).ConfigureAwait(false);
            }
        }
        finally
        {
            await _vault.ClearAsync().ConfigureAwait(false);
            this.LocalSignOut();
        }
    }

    /// <summary>
    /// Ends every device session of the signed-in member, this one included. Only an <see cref="OpStatus.Ok"/> answer signs
    /// this browser out; otherwise the session stays and the status says why.
    /// </summary>
    public async Task<OpStatus> SignOutAllDevicesAsync(CancellationToken ct = default)
    {
        ISocketSession? session = _session;
        if (session is null)
        {
            return OpStatus.Unavailable;
        }

        OpStatus status;
        try
        {
            status = await session.DeviceSessions.SignOutSessionAsync(allDevices: true, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (SessionTransport.IsUnanswered(ex, ct))
        {
            status = RequestRejectionMapper.TryMap(ex, out OpStatus refused) ? refused : OpStatus.Unavailable;
        }

        if (status == OpStatus.Ok)
        {
            this.SignalSignOut();
            await _vault.ClearAsync().ConfigureAwait(false);
            this.LocalSignOut();
        }

        return status;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await _lifetime.CancelAsync().ConfigureAwait(false);
        _vaultSubscription?.Dispose();
        this.ReleaseSession();
        if (_reconnect.Running is { } loop)
        {
            try
            {
                await loop.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected: the loop observes the lifetime token.
            }
        }

        _reconnect.Dispose();
        _restores.Dispose();
        _lifetime.Dispose();
        _restorer.Dispose();
    }

    private Task<RestoreOutcome> AttemptRestoreAsync(CancellationToken ct)
        => _restorer.AttemptAsync(
            attempt => this.AdoptRestoredAsync(attempt.Session!, attempt.Auth, attempt.OrganizationSlug, ct),
            ct);

    private async Task<RestoreOutcome> AdoptRestoredAsync(
        ISocketSession session,
        SessionAuthOutcome auth,
        string slug,
        CancellationToken ct)
    {
        // The resume reply carries the effective permission set, exactly as sign-in does.
        PermissionSet permissions = new(auth.EffectivePermissions ?? []);

        if (!permissions.HasAdminAccess())
        {
            await this.RevokeQuietlyAsync(session, auth.MemberId, auth.DeviceSessionId, ct).ConfigureAwait(false);
            await session.DisposeAsync().ConfigureAwait(false);
            await _keeper.ClearAllAsync().ConfigureAwait(false);
            this.NoAdminAccess = true;
            return RestoreOutcome.Rejected;
        }

        (PrivacyNoticeStatusSnapshot? notice, OpStatus refusal) = await SessionTransport.ReadNoticeAsync(session.Compliance, ct).ConfigureAwait(false);

        // A sign-out while the reply was on its way: do not adopt the session.
        ct.ThrowIfCancellationRequested();
        if (notice is null)
        {
            if (refusal != OpStatus.Ok && !SessionTransport.IsTransient(refusal))
            {
                await session.DisposeAsync().ConfigureAwait(false);
                await _keeper.ClearAllAsync().ConfigureAwait(false);
                return RestoreOutcome.Rejected;
            }

            // Treated like any other transport failure: keep the stored session and retry with backoff.
            await session.DisposeAsync().ConfigureAwait(false);
            return RestoreOutcome.Unreachable;
        }

        this.Adopt(session, auth.MemberId, auth.DeviceSessionId, auth.DisplayName, slug, auth.OrganizationName, permissions);
        this.OrganizationLogoId = auth.OrganizationLogoObjectId;
        this.IsOrganizationAdmin = auth.IsOrganizationAdmin;
        if (notice.NeedsAcknowledgement)
        {
            // The restored token is already stored (rotated by the restore itself); acknowledging only unlocks the UI.
            _pending.MarkStored();
            this.PrivacyNoticeVersion = notice.CurrentVersion;
            this.State = AdminState.PrivacyNoticeRequired;
            this.RaiseChanged();
            return RestoreOutcome.Restored;
        }

        this.State = AdminState.SignedIn;
        this.IsOffline = false;
        this.RaiseChanged();
        return RestoreOutcome.Restored;
    }

    private void Adopt(
        ISocketSession session,
        Guid memberId,
        Guid deviceSessionId,
        string displayName,
        string slug,
        string organizationName,
        PermissionSet permissions)
    {
        this.ReleaseSession();
        _session = session;
        _deviceSessionId = deviceSessionId;
        this.MemberId = memberId;
        this.DisplayName = displayName;
        this.OrganizationSlug = slug;
        this.OrganizationName = organizationName;
        this.Permissions = permissions;
        this.NoAdminAccess = false;
        _subscriptions.Add(session.DeviceSessions.SubscribeSessionRevoked(this.OnSessionRevoked));
        _subscriptions.Add(session.Roles.SubscribeMemberPermissionsChanged(this.OnPermissionsChanged));
        _subscriptions.Add(session.Roles.SubscribeOrganizationAdminChanged(isAdmin =>
        {
            this.IsOrganizationAdmin = isAdmin;
            this.RaiseChanged();
        }));
        _subscriptions.Add(session.Settings.SubscribeOrganizationProfileChanged((name, logoId) =>
        {
            this.ApplyOrganizationName(name);
            this.ApplyOrganizationLogo(logoId);
        }));
    }

    private void ReleaseSession()
    {
        for (int i = 0; i < _subscriptions.Count; i++)
        {
            _subscriptions[i].Dispose();
        }

        _subscriptions.Clear();
        ISocketSession? old = _session;
        _session = null;
        if (old is not null)
        {
            _ = old.DisposeAsync().AsTask().ContinueWith(
                static _ => { },
                CancellationToken.None,
                TaskContinuationOptions.None,
                TaskScheduler.Default);
        }
    }

    private Task StoreAsync(string token, bool remember)
        => _keeper.StoreAsync(new VaultEntry(token, this.OrganizationSlug, this.MemberId.ToString(), this.DisplayName, remember));

    private void OnSessionRevoked(SessionRevokeReason reason)
    {
        _ = reason;
        this.SignalSignOut();
        _ = _reconnect.RunTrackedAsync(async () =>
        {
            await _vault.ClearAsync().ConfigureAwait(false);
            this.LocalSignOut();
        });
    }

    private void OnPermissionsChanged(string[] nodes)
    {
        this.Permissions = new PermissionSet(nodes);
        this.RaiseChanged();
    }

    private void OnVaultChanged(bool entryRemoved)
    {
        if (!entryRemoved || this.State is AdminState.SignedOut or AdminState.ChoosingServer)
        {
            // A changed entry is read under the lock on the next reconnect; nothing is remembered here.
            return;
        }

        // Another tab signed out: leave without calling the server. A token written after its removal goes too.
        this.LocalSignOut();
        _ = _reconnect.RunTrackedAsync(_keeper.RemoveWrittenAsync);
    }

    // Every restore in flight is stale from here on: it stores nothing and adopts nothing.
    private void SignalSignOut()
    {
        _signOuts++;
        this.StopRestores();
    }

    private void StopRestores()
    {
        _reconnect.Stop();
        if (_disposed)
        {
            return;
        }

        CancellationTokenSource stopped = _restores;
        _restores = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        stopped.Cancel();
        stopped.Dispose();
    }

    private void LocalSignOut()
    {
        this.SignalSignOut();
        this.ReleaseSession();
        _keeper.ClearUnsaved();
        _pending.Reset();
        this.Permissions = PermissionSet.Empty;
        this.IsOrganizationAdmin = false;
        this.DisplayName = string.Empty;
        this.OrganizationName = string.Empty;
        this.OrganizationLogoId = Guid.Empty;
        this.MemberId = Guid.Empty;
        this.IsOffline = false;
        this.State = AdminState.SignedOut;
        this.RaiseChanged();
    }

    private void StartLoop(bool initialDelay)
    {
        if (!_disposed)
        {
            _reconnect.EnsureLoop(initialDelay);
        }
    }

    private async Task RevokeQuietlyAsync(
        ISocketSession session,
        Guid memberId,
        Guid deviceSessionId,
        CancellationToken ct = default)
    {
        try
        {
            _ = await session.DeviceSessions.RevokeDeviceSessionAsync(memberId, deviceSessionId, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (SessionTransport.IsUnanswered(ex, ct))
        {
            // Offline sign-out still clears the local vault; the server expires the session on its own.
        }
    }

    private void RaiseChanged() => Changed?.Invoke();
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.Compliance;
using Nx.Socket.Identity.Members;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Customers;
using Nx.Socket.Storage;
using Nx.Socket.Storage.Abstractions;
using Nx.Web.ViewModels.Screens.AuditLog;
using Nx.Web.ViewModels.Screens.Crm.Reports;
using Nx.Web.ViewModels.Screens.Omnichannel;
using Nx.Web.ViewModels.Screens.Organization;
using Nx.Web.ViewModels.Screens.People;
using Nx.Web.ViewModels.Screens.StaffRecords;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// State of <c>/overview</c>: what needs attention, the customers of this moment, channels and employees, and the latest
/// administrative actions, built from existing requests only. Channel accounts come from the shell's
/// <see cref="ChannelAccountsScreen"/> and what is due for employees from its <see cref="StaffReminderWatch"/>. Nothing polls.
/// </summary>
public sealed class OverviewScreen
{
    /// <summary>Number of actions in the activity panel.</summary>
    public const int ActivitySize = 3;

    /// <summary>Audit pages read at most to fill the activity panel; sign-ins share the log with the actions.</summary>
    public const int ActivityPages = 3;

    /// <summary>Data-subject request pages read at most in one load.</summary>
    public const int RequestPages = 5;

    // The largest page the server answers with, for the audit log and the request list.
    private const int PageSize = 100;

    // Log entries that are not something an administrator or agent did to the organization.
    private static readonly AuditAction[] s_routine =
    [
        AuditAction.PasswordSignInSucceeded,
        AuditAction.PasswordSignInFailed,
        AuditAction.SignInLockedOut,
        AuditAction.PasswordChanged,
        AuditAction.SessionTokenReissued,
        AuditAction.ContactsMerged,
        AuditAction.FriendLookupStarted,
        AuditAction.FriendRequestStarted,
        AuditAction.FriendRequestWithdrawn,
        AuditAction.FriendAttemptRefused,
        AuditAction.FriendInviteAccepted,
        AuditAction.FriendInviteDeclined,
        AuditAction.FriendInviteDismissed,
    ];

    private readonly Func<IComplianceSocketClient?> _compliance;
    private readonly Func<IMemberSocketClient?> _members;
    private readonly Func<IStorageSocketClient?> _storage;
    private readonly Func<ICareReportSocketClient?> _reports;
    private readonly Func<string, bool> _can;
    private readonly TimeProvider _time;

    /// <summary>Initializes the screen.</summary>
    /// <param name="compliance">Accessor of the live compliance client.</param>
    /// <param name="members">Accessor of the live member client.</param>
    /// <param name="storage">Accessor of the live storage client.</param>
    /// <param name="reports">Accessor of the live customer-care figures client.</param>
    /// <param name="channels">The shell's channel-account list.</param>
    /// <param name="reminders">The shell's figures of what is due.</param>
    /// <param name="can">Permission check of the signed-in member.</param>
    /// <param name="time">Time source for the 24-hour window and for the day of the figures.</param>
    public OverviewScreen(
        Func<IComplianceSocketClient?> compliance,
        Func<IMemberSocketClient?> members,
        Func<IStorageSocketClient?> storage,
        Func<ICareReportSocketClient?> reports,
        ChannelAccountsScreen channels,
        StaffReminderWatch reminders,
        Func<string, bool> can,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(compliance);
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(reports);
        ArgumentNullException.ThrowIfNull(channels);
        ArgumentNullException.ThrowIfNull(reminders);
        ArgumentNullException.ThrowIfNull(can);
        ArgumentNullException.ThrowIfNull(time);
        _compliance = compliance;
        _members = members;
        _storage = storage;
        _reports = reports;
        this.Channels = channels;
        this.Reminders = reminders;
        _can = can;
        _time = time;

        this.Members = new(
            () => MemberReading.CanReadAdminList(_can),
            ct => _members() is { } client ? LoadMembersAsync(client, ct) : null,
            this.RaiseChanged);
        this.Requests = new(
            () => CanSeeRequests(_can),
            ct => _compliance() is { } client ? LoadRequestsAsync(client, ct) : null,
            this.RaiseChanged);
        this.SignIns = new(
            () => CanSeeAudit(_can),
            ct => _compliance() is { } client ? this.LoadSignInsAsync(client, ct) : null,
            this.RaiseChanged);
        this.Storage = new(
            () => _can(AdminPermissions.SettingsManage),
            ct => _storage() is { } client ? LoadStorageAsync(client, ct) : null,
            this.RaiseChanged);
        this.Care = new(
            () => _can(AdminPermissions.ReportRead),
            ct => _reports() is { } client ? this.LoadCareAsync(client, ct) : null,
            this.RaiseChanged);
        this.Activity = new(
            () => CanSeeAudit(_can),
            ct => _compliance() is { } client ? LoadActivityAsync(client, ct) : null,
            this.RaiseChanged);
    }

    /// <summary>Returns whether the member may see at least one block; only then is the overview offered.</summary>
    public static bool CanOpen(Func<string, bool> can)
    {
        ArgumentNullException.ThrowIfNull(can);
        return MemberReading.CanReadAdminList(can) || CanSeeRequests(can) || CanSeeAudit(can)
            || can(AdminPermissions.ChannelAccountManage) || can(AdminPermissions.SettingsManage) || AdminRights.CanReadStaffRecords(can);
    }

    /// <summary>Gets a value indicating whether the channel block is on the page.</summary>
    public bool ShowsChannels => this.Channels.CanManage && !this.Channels.IsForbidden;

    /// <summary>Gets a value indicating whether the page has any block to show.</summary>
    public bool HasBlocks
        => this.ShowsChannels || this.Members.IsShown || this.Requests.IsShown || this.SignIns.IsShown || this.Activity.IsShown
            || this.Storage.IsShown || this.Care.IsShown || this.ShowsReminders;

    /// <summary>Gets a value indicating whether what is due for employees is part of the verdict.</summary>
    public bool ShowsReminders => this.Reminders.CanSee;

    /// <summary>
    /// Gets the key of the line shown when nothing needs attention. It names only what was checked: channels, the system
    /// (data requests, sign-ins, storage, what is due for employees) or both.
    /// </summary>
    public string InOrderKey
        => !this.ShowsChannels ? "Overview_InOrder_System"
            : this.ChecksSystem ? "Overview_InOrder_Both"
            : "Overview_InOrder_Channels";

    /// <summary>Gets a value indicating whether this is a first day: the channel list is loaded and empty.</summary>
    public bool ShowsStart => this.ShowsChannels && this.Channels.HasLoaded && this.Channels.Rows.Count == 0;

    private bool ChecksSystem => this.Requests.IsShown || this.SignIns.IsShown || this.Storage.IsShown || this.ShowsReminders;

    /// <summary>Gets a value indicating whether adding employees is one of the first steps: the member may add them.</summary>
    public bool OffersAddEmployees => _can(AdminPermissions.MemberRead) && _can(AdminPermissions.MemberCreate);

    /// <summary>
    /// Gets a value indicating whether that step is done: there is more than the one account. False while the accounts
    /// are not counted, so no step is ticked that was not checked.
    /// </summary>
    public bool HasAddedEmployees
        => this.Members is { IsShown: true, Data: { } members } && members.Active.Value + members.Invited.Value + members.Disabled.Value > 1;

    /// <summary>Gets a value indicating whether older data-subject requests exist that the verdict did not look at.</summary>
    public bool OlderRequestsNotChecked => this.Requests.IsShown && this.Requests.Data is { OlderNotChecked: true };

    /// <summary>Raised when a block finished a load, so each one shows without waiting for the others.</summary>
    public event Action? Changed;

    /// <summary>Gets the shell's channel-account list.</summary>
    public ChannelAccountsScreen Channels { get; }

    /// <summary>Gets the shell's figures of what is due.</summary>
    public StaffReminderWatch Reminders { get; }

    /// <summary>Gets the member figures.</summary>
    public OverviewBlock<MemberFigures> Members { get; }

    /// <summary>Gets the data-subject request figures.</summary>
    public OverviewBlock<RequestFigures> Requests { get; }

    /// <summary>Gets the lockout figures.</summary>
    public OverviewBlock<SignInFigures> SignIns { get; }

    /// <summary>Gets the storage use against the limit.</summary>
    public OverviewBlock<StorageLevel> Storage { get; }

    /// <summary>
    /// Gets the customers of this moment. It loads and fails on its own: it is no part of the verdict or of the right to
    /// open the page.
    /// </summary>
    public OverviewBlock<CareNow> Care { get; }

    /// <summary>Gets the latest administrative actions.</summary>
    public OverviewBlock<AdminActivity> Activity { get; }

    /// <summary>Gets the channel accounts by state, or null until the list was loaded.</summary>
    public ChannelFigures? ChannelFigures
    {
        get
        {
            if (!this.ShowsChannels || !this.Channels.HasLoaded)
            {
                return null;
            }

            int Count(ChannelAccountState state) => this.Channels.Rows.Count(r => r.State == state);
            return new ChannelFigures(
                this.Channels.Rows.Count(static r => r.State == ChannelAccountState.Active && !r.IsUnserved),
                Count(ChannelAccountState.Connecting),
                Count(ChannelAccountState.NeedsRelogin),
                Count(ChannelAccountState.Disabled),
                this.Channels.Rows.Count(r => r.State == ChannelAccountState.Degraded && !this.Channels.NeedsAttention(r)));
        }
    }

    /// <summary>Lines of the attention list shown before the rest is asked for.</summary>
    public const int AttentionShown = 5;

    /// <summary>Gets what needs attention, what is broken or late first. Only loaded data is listed.</summary>
    public OverviewAttention[] Attention
    {
        get
        {
            List<OverviewAttention> items = [];
            ChannelFigures? channels = this.ChannelFigures;
            RequestFigures? requests = this.Requests.IsShown ? this.Requests.Data : null;
            SignInFigures? signIns = this.SignIns.IsShown ? this.SignIns.Data : null;

            Add(items, "Overview_Item_Relogin", new OverviewCount(channels?.NeedsRelogin ?? 0), "channels", isBroken: true);

            // The rest of what the attention rule finds: not served, or degraded for a while.
            int down = channels is null ? 0 : this.Channels.AttentionCount - channels.NeedsRelogin;
            Add(items, "Overview_Item_ChannelDown", new OverviewCount(down), "channels", isBroken: true);
            Add(items, "Overview_Item_Overdue", requests?.Overdue ?? default, "data-requests", isBroken: true);
            Add(items, "Overview_Item_Failed", requests?.Failed ?? default, "data-requests", isBroken: true);
            Add(items, "Overview_Item_Blocked", requests?.Blocked ?? default, "data-requests");
            Add(items, "Overview_Item_Lockouts", signIns?.LockoutsLastDay ?? default, "audit");
            if (this.Storage is { IsShown: true, Data: { IsNearLimit: true } level })
            {
                Add(items, "Overview_Item_Storage", new OverviewCount(level.Percent), "storage");
            }

            if (this.ShowsReminders)
            {
                Add(items, "Overview_Item_Contracts", new OverviewCount(this.Reminders.Due(StaffReminderKind.Contract)), "staff-reminders");
                Add(items, "Overview_Item_Papers", new OverviewCount(this.Reminders.Due(StaffReminderKind.Paper)), "staff-reminders");
                Add(items, "Overview_Item_Retention", new OverviewCount(this.Reminders.Due(StaffReminderKind.Retention)), "staff-reminders");
                if (this.Reminders.CanDecide && this.Reminders.Summary?.Silence == StaffReminderSilence.NoTerm)
                {
                    items.Add(new OverviewAttention("Overview_Item_NoTerm", new OverviewCount(1), "staff-reminders"));
                }
            }

            return [.. items];
        }
    }

    /// <summary>Gets a value indicating whether a source of the verdict is being loaded.</summary>
    public bool IsChecking
        => (this.ShowsChannels && !this.Channels.HasLoaded && this.Channels.ErrorKey is null && this.Channels.IsFetching)
            || (this.Requests.IsShown && this.Requests.IsLoading)
            || (this.SignIns.IsShown && this.SignIns.IsLoading)
            || (this.Storage.IsShown && this.Storage.IsLoading)
            || (this.ShowsReminders && this.Reminders.Summary is null && this.Reminders.IsLoading);

    /// <summary>Gets a value indicating whether loading again could check something that was not checked.</summary>
    public bool CanRetryVerdict
        => this.ChannelsUnchecked || HasFailed(this.Requests) || HasFailed(this.SignIns) || HasFailed(this.Storage) || this.RemindersUnchecked;

    private bool RemindersUnchecked => this.ShowsReminders && this.Reminders.Summary is null && !this.Reminders.IsLoading;

    /// <summary>Gets a value indicating whether part of what the verdict is about was not checked.</summary>
    public bool IsIncomplete => this.CanRetryVerdict || this.OlderRequestsNotChecked;

    // A list that was never loaded and is not loading has not been checked either.
    private bool ChannelsUnchecked
        => this.ShowsChannels && (this.Channels.ErrorKey is not null || (!this.Channels.HasLoaded && !this.Channels.IsFetching));

    /// <summary>Gets the verdict.</summary>
    public OverviewVerdict Verdict
    {
        get
        {
            if (!this.ShowsChannels && !this.Requests.IsShown && !this.SignIns.IsShown && !this.Storage.IsShown && !this.ShowsReminders)
            {
                return OverviewVerdict.None;
            }

            if (this.Attention.Length > 0)
            {
                return OverviewVerdict.Attention;
            }

            if (this.IsChecking)
            {
                return OverviewVerdict.Checking;
            }

            if (this.IsIncomplete)
            {
                return OverviewVerdict.Incomplete;
            }

            // Without a channel nobody can write to the organization: no line says all is well.
            return this.ShowsStart ? OverviewVerdict.NoChannel : OverviewVerdict.InOrder;
        }
    }

    /// <summary>
    /// Loads every block the member may see, each on its own, the latest actions last. A channel request already running
    /// is not repeated: the shell starts one after a reconnect.
    /// </summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        Task care = this.Care.LoadAsync(ct);
        await Task.WhenAll(
            this.Channels.CanManage ? this.Channels.RefreshAsync() : Task.CompletedTask,
            this.Members.LoadAsync(ct),
            this.Requests.LoadAsync(ct),
            this.SignIns.LoadAsync(ct),
            this.Storage.LoadAsync(ct),
            this.Reminders.EnsureFreshAsync()).ConfigureAwait(false);
        await Task.WhenAll(this.Activity.LoadAsync(ct), care).ConfigureAwait(false);
    }

    /// <summary>Loads again whatever the verdict could not check.</summary>
    public Task RetryVerdictAsync(CancellationToken ct = default)
        => Task.WhenAll(
            this.ChannelsUnchecked ? this.Channels.RefreshAsync() : Task.CompletedTask,
            HasFailed(this.Requests) ? this.Requests.LoadAsync(ct) : Task.CompletedTask,
            HasFailed(this.SignIns) ? this.SignIns.LoadAsync(ct) : Task.CompletedTask,
            HasFailed(this.Storage) ? this.Storage.LoadAsync(ct) : Task.CompletedTask,
            this.RemindersUnchecked ? this.Reminders.RefreshAsync() : Task.CompletedTask);

    /// <summary>
    /// Follows a change of the member's rights while the page is open. The shell does the same for the channel list.
    /// </summary>
    public Task SyncRightsAsync(CancellationToken ct = default)
        => Task.WhenAll(
            this.Members.SyncRightAsync(ct),
            this.Requests.SyncRightAsync(ct),
            this.SignIns.SyncRightAsync(ct),
            this.Storage.SyncRightAsync(ct),
            this.Care.SyncRightAsync(ct),
            this.Activity.SyncRightAsync(ct));

    private static bool CanSeeRequests(Func<string, bool> can)
        => can(AdminPermissions.ExportMember) || can(AdminPermissions.EraseMember);

    private static bool CanSeeAudit(Func<string, bool> can) => can(AdminPermissions.AuditRead);

    // A member ending their own session is a sign-out, not an administrative action.
    private static bool IsRoutine(AuditEntrySnapshot entry)
        => Array.IndexOf(s_routine, entry.Action) >= 0
            || (entry.Action == AuditAction.SessionRevoked && entry.ActorMemberId == entry.TargetMemberId);

    private void RaiseChanged() => this.Changed?.Invoke();

    private static void Add(List<OverviewAttention> items, string textKey, OverviewCount count, string href, bool isBroken = false)
    {
        if (count.Value > 0)
        {
            items.Add(new OverviewAttention(textKey, count, href, isBroken));
        }
    }

    private static bool HasFailed<T>(OverviewBlock<T> block)
        where T : class
        => block.IsShown && (block.ErrorKey is not null || (block.Data is null && !block.IsLoading));

    private static async Task<(OpStatus Status, StorageLevel? Data)> LoadStorageAsync(IStorageSocketClient client, CancellationToken ct)
    {
        StorageLevelSnapshot level = await client.GetStorageLevelAsync(ct).ConfigureAwait(false);
        return level.Status == OpStatus.Ok ? (level.Status, new StorageLevel(level.UsedBytes, level.LimitBytes)) : (level.Status, null);
    }

    private static async Task<(OpStatus Status, MemberFigures? Data)> LoadMembersAsync(IMemberSocketClient client, CancellationToken ct)
    {
        (OpStatus status, IReadOnlyList<AdminMemberSnapshot> members) = await client.ListMembersForAdminAsync(ct).ConfigureAwait(false);
        if (status != OpStatus.Ok)
        {
            return (status, null);
        }

        bool capped = members.Count >= MemberReading.AdminListLimit;
        OverviewCount Count(Func<AdminMemberSnapshot, bool> match) => new(members.Count(match), capped);
        return (status, new MemberFigures(
            Count(static m => m.Status == MemberStatus.Active),
            Count(static m => m.Status == MemberStatus.Invited),
            Count(static m => m.Status == MemberStatus.Disabled),
            Count(static m => AccountCheckRules.IsNotYetIn(m.Status, m.LastSeenAtUnixMs, m.MustChangePassword))));
    }

    private static async Task<(OpStatus Status, RequestFigures? Data)> LoadRequestsAsync(IComplianceSocketClient client, CancellationToken ct)
    {
        List<DataSubjectRequestSnapshot> items = [];
        Guid before = Guid.Empty;
        bool older = true;
        for (int page = 0; older && page < RequestPages; page++)
        {
            (OpStatus status, IReadOnlyList<DataSubjectRequestSnapshot> read) = await client
                .ListDataSubjectRequestsAsync(PageSize, before, ct).ConfigureAwait(false);
            if (status != OpStatus.Ok)
            {
                return (status, null);
            }

            items.AddRange(read);
            older = read.Count >= PageSize;
            before = older ? read[^1].RequestId : before;
        }

        OverviewCount Count(Func<DataSubjectRequestSnapshot, bool> match) => new(items.Count(match), older);
        return (OpStatus.Ok, new RequestFigures(
            Count(static i => i.Status == DataSubjectRequestStatus.Failed),
            Count(static i => i.Status == DataSubjectRequestStatus.Blocked),
            Count(static i => i.IsOverdue),
            older,
            Count(static i => i.Status is DataSubjectRequestStatus.Queued or DataSubjectRequestStatus.Running && !i.IsOverdue)));
    }

    // The figures of this moment do not depend on the period; today is the smallest one to ask for.
    private async Task<(OpStatus Status, CareNow? Data)> LoadCareAsync(ICareReportSocketClient client, CancellationToken ct)
    {
        DateOnly today = CareDays.Today(_time);
        (long from, long to, int offset) = CareDays.Bounds(_time, today, today);
        CareReportOutcome outcome = await client.GetCareReportAsync(from, to, offset, Guid.Empty, ct).ConfigureAwait(false);
        if (outcome.Status != OpStatus.Ok || outcome.Report is not { } report)
        {
            return (outcome.Status == OpStatus.Ok ? OpStatus.Unavailable : outcome.Status, null);
        }

        DateTimeOffset now = _time.GetUtcNow();
        TimeSpan? longest = report.LongestWaitSinceAtUnixMs > 0
            ? TimeSpan.FromMilliseconds(Math.Max(0, now.ToUnixTimeMilliseconds() - report.LongestWaitSinceAtUnixMs))
            : null;
        return (OpStatus.Ok, new CareNow(report.WaitingNow, report.UnassignedNow, report.OpenNow, longest, now));
    }

    private async Task<(OpStatus Status, SignInFigures? Data)> LoadSignInsAsync(IComplianceSocketClient client, CancellationToken ct)
    {
        long dayAgo = _time.GetUtcNow().AddDays(-1).ToUnixTimeMilliseconds();
        // The total says how many; one row is the least the server answers with.
        AuditLogPage locked = await client
            .ReadAuditLogAsync(new AuditLogFilter { Actions = [AuditAction.SignInLockedOut], FromUnixMs = dayAgo, Limit = 1 }, ct)
            .ConfigureAwait(false);
        return locked.Status == OpStatus.Ok
            ? (locked.Status, new SignInFigures(new OverviewCount(locked.Total.Total, locked.Total.IsMore)))
            : (locked.Status, null);
    }

    private static async Task<(OpStatus Status, AdminActivity? Data)> LoadActivityAsync(IComplianceSocketClient client, CancellationToken ct)
    {
        List<AuditRow> rows = [];
        Guid before = Guid.Empty;
        bool older = false;
        for (int page = 0; page < ActivityPages; page++)
        {
            AuditLogPage read = await client
                .ReadAuditLogAsync(new AuditLogFilter { BeforeId = before, Limit = PageSize }, ct).ConfigureAwait(false);
            if (read.Status != OpStatus.Ok)
            {
                return (read.Status, null);
            }

            IReadOnlyList<AuditEntrySnapshot> entries = read.Entries;

            foreach (AuditEntrySnapshot entry in entries)
            {
                if (rows.Count < ActivitySize && !IsRoutine(entry))
                {
                    rows.Add(new AuditRow(entry));
                }
            }

            older = read.HasMore;
            if (rows.Count >= ActivitySize || !read.HasMore || entries.Count == 0)
            {
                break;
            }

            before = entries[^1].Id;
        }

        return (OpStatus.Ok, new AdminActivity(rows, older && rows.Count < ActivitySize));
    }
}

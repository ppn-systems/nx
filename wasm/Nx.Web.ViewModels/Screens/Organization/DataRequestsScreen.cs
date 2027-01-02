// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Socket.Connection;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.Compliance;
using Nx.Socket.Identity.Members;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Accounts;
using Nx.Web.ViewModels.Screens.People;
using Nx.Web.ViewModels.Screens.People.Dialogs;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens.Organization;

/// <summary>What the page knows about the name of a member who is the subject of a request.</summary>
public enum SubjectState
{
    /// <summary>The name is still being read.</summary>
    Loading,

    /// <summary>The name is known.</summary>
    Named,

    /// <summary>The server answered without a name: the member's personal data was erased.</summary>
    Erased,

    /// <summary>The name could not be read.</summary>
    Unavailable,
}

/// <summary>Which requests the list shows, by what became of them.</summary>
public enum DataRequestFilter
{
    /// <summary>Every request.</summary>
    All,

    /// <summary>Queued or running.</summary>
    Waiting,

    /// <summary>Completed.</summary>
    Done,

    /// <summary>Failed or blocked.</summary>
    Problem,

    /// <summary>The export is gone.</summary>
    Expired,
}

/// <summary>The state of a subject's name, and the name when it is <see cref="SubjectState.Named"/>.</summary>
public readonly record struct SubjectLabel(SubjectState State, string Name)
{
    /// <summary>Returns the label of a name the server answered with; a blank one means erased.</summary>
    public static SubjectLabel Of(string name)
        => string.IsNullOrWhiteSpace(name) ? new(SubjectState.Erased, string.Empty) : new(SubjectState.Named, name);
}

/// <summary>
/// What the member profiles of one sign-in have answered about data subjects, so that each member is asked for once, and
/// the requests sent lately, so that the server's limit for profiles holds across visits of the page. Memory only.
/// </summary>
public sealed class SubjectProfiles
{
    /// <summary>
    /// Most profiles asked within <see cref="Window"/>. The server allows 30 per 10 seconds, and other places of the
    /// portal share that limit.
    /// </summary>
    public const int Budget = MemberReading.LookupBudget;

    /// <summary>The span the <see cref="Budget"/> applies to.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(10);

    private static readonly ConditionalWeakTable<AdminSession, SubjectProfiles> s_sessions = [];

    private readonly Dictionary<Guid, SubjectLabel> _answers = [];
    private readonly Queue<DateTimeOffset> _asked = new();
    private readonly HashSet<Guid> _erasures = [];
    private readonly Dictionary<Guid, Task> _pending = [];
    private readonly Dictionary<Guid, int> _versions = [];
    private int _signOuts;

    /// <summary>Returns the answers of <paramref name="session"/>; they are dropped when it signs out.</summary>
    public static SubjectProfiles Of(AdminSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return s_sessions.GetValue(session, static s =>
        {
            SubjectProfiles profiles = new();
            s.Changed += () =>
            {
                if (s.MemberId == Guid.Empty)
                {
                    profiles.Clear();
                }
            };
            return profiles;
        });
    }

    internal bool TryGet(Guid memberId, out SubjectLabel label) => _answers.TryGetValue(memberId, out label);

    // The request still out for this member, also after the page that sent it was left.
    internal Task? PendingFor(Guid memberId) => _pending.GetValueOrDefault(memberId);

    // Not tied to a page: the answer is kept for the sign-in whoever is still waiting for it.
    internal Task AskAsync(IMemberSocketClient members, Guid memberId, TimeProvider time)
    {
        Task ask = this.FetchAsync(members, memberId, time);
        if (!ask.IsCompleted)
        {
            _pending[memberId] = ask;
        }

        return ask;
    }

    // An erasure that completed makes the name read before it wrong, once per request.
    internal void NoteErasure(Guid requestId, Guid memberId)
    {
        if (_erasures.Add(requestId))
        {
            _ = _answers.Remove(memberId);
            _ = _pending.Remove(memberId);
            _versions[memberId] = _versions.GetValueOrDefault(memberId) + 1;
        }
    }

    // Takes one request of the budget, or says how long until there is one.
    internal bool TryTake(DateTimeOffset now, out TimeSpan wait)
    {
        while (_asked.Count > 0 && now - _asked.Peek() >= Window)
        {
            _ = _asked.Dequeue();
        }

        if (_asked.Count >= Budget)
        {
            wait = _asked.Peek() + Window - now;
            return false;
        }

        _asked.Enqueue(now);
        wait = TimeSpan.Zero;
        return true;
    }

    private async Task FetchAsync(IMemberSocketClient members, Guid memberId, TimeProvider time)
    {
        (int SignOuts, int Version) asked = (_signOuts, _versions.GetValueOrDefault(memberId));
        OpStatus status;
        MemberProfileSnapshot? profile = null;
        try
        {
            (status, profile) = await members.GetMemberProfileAsync(memberId, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, CancellationToken.None))
        {
            status = RequestRejectionMapper.ToStatus(ex);
        }

        // An answer from before a sign-out or an erasure says nothing now.
        if (asked != (_signOuts, _versions.GetValueOrDefault(memberId)))
        {
            return;
        }

        _ = _pending.Remove(memberId);
        if (status == OpStatus.RateLimited)
        {
            // It says nothing about the member, who is asked again after a window.
            this.Exhaust(time.GetUtcNow());
            return;
        }

        _answers[memberId] = status == OpStatus.Ok && profile is not null
            ? SubjectLabel.Of(profile.DisplayName)
            : new(SubjectState.Unavailable, string.Empty);
    }

    // The server said the limit is used up, by other pages too: nothing is asked for a whole window.
    private void Exhaust(DateTimeOffset now)
    {
        _asked.Clear();
        for (int i = 0; i < Budget; i++)
        {
            _asked.Enqueue(now);
        }
    }

    private void Clear()
    {
        _signOuts++;
        _answers.Clear();
        _pending.Clear();
        _erasures.Clear();
    }
}

/// <summary>
/// State of the <c>/data-requests</c> page: the data-subject request queue (newest first, keyset paging) and the
/// export download action. The download URL is a bearer credential: it is handed to the caller once and never stored.
/// </summary>
public sealed class DataRequestsScreen : IDisposable
{
    private const int PageSize = 50;

    /// <summary>The most pages an explicit load reads, so that overdue requests on older ones are listed first.</summary>
    public const int LoadPages = 5;

    private static readonly TimeSpan s_pollInterval = TimeSpan.FromSeconds(10);

    private readonly LoadSequence _loads = new();
    private readonly Func<IComplianceSocketClient?> _client;
    private readonly Func<IMemberSocketClient?> _members;
    private readonly Func<IChannelAccountSocketClient?> _accounts;
    private readonly Func<string, bool> _can;
    private readonly TimeProvider _time;
    private readonly SubjectProfiles _profiles;
    private readonly CancellationTokenSource _life = new();
    private Guid _open;
    private List<DataSubjectRequestSnapshot> _items = [];
    private Dictionary<Guid, string> _names = [];
    private bool _namesStale = true;
    private bool _listRead;
    private bool _listRefused;
    private bool _listFailed;
    private bool _naming;
    private CancellationTokenSource? _poll;
    private bool _disposed;

    /// <summary>Initializes the screen.</summary>
    public DataRequestsScreen(
        Func<IComplianceSocketClient?> client,
        Func<IMemberSocketClient?> members,
        Func<IChannelAccountSocketClient?> accounts,
        Func<string, bool> can,
        TimeProvider? time = null,
        SubjectProfiles? profiles = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(can);
        _client = client;
        _members = members;
        _accounts = accounts;
        _can = can;
        _time = time ?? TimeProvider.System;
        _profiles = profiles ?? new SubjectProfiles();
        this.GroupSender = new GroupSenderRequestDialog(new MemberDialogGate(), client);
    }

    /// <summary>Raised after a poll refreshed the list, and after a profile answered about a subject.</summary>
    public event Action? Changed;

    /// <summary>Gets the dialog that exports or anonymises one group sender.</summary>
    public GroupSenderRequestDialog GroupSender { get; }

    /// <summary>Gets the loaded requests, newest first.</summary>
    public IReadOnlyList<DataSubjectRequestSnapshot> Items => _items;

    /// <summary>Gets or sets which requests are listed; only loaded ones can be told apart.</summary>
    public DataRequestFilter Filter { get; set; }

    /// <summary>The loaded requests as the page lists them: the overdue ones first, each part newest first.</summary>
    public IReadOnlyList<DataSubjectRequestSnapshot> Shown
        => [.. _items.Where(i => this.Matches(i.Status)).OrderByDescending(static i => i.IsOverdue)];

    /// <summary>Gets the request whose details are open, as it was last read, or null.</summary>
    public DataSubjectRequestSnapshot? Opened => _items.Find(i => i.RequestId == _open);

    /// <summary>Returns whether the details of the request are open.</summary>
    public bool IsOpen(Guid requestId) => requestId != Guid.Empty && _open == requestId;

    /// <summary>Opens the details of the request, or closes them when they are open.</summary>
    public void Toggle(Guid requestId) => _open = this.IsOpen(requestId) ? Guid.Empty : requestId;

    /// <summary>Gets a value indicating whether the list is loading.</summary>
    public bool IsLoading { get; private set; }

    /// <summary>Gets a value indicating whether an older page may exist.</summary>
    public bool HasMore { get; private set; }

    /// <summary>Gets the localization key of the last list or download error, or null.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Gets a value indicating whether the caller may open the page.</summary>
    public bool CanView => _can(AdminPermissions.ExportMember) || _can(AdminPermissions.EraseMember);

    /// <summary>Gets a value indicating whether any request is still queued or running; the page polls only then.</summary>
    public bool ShouldPoll => _items.Any(static i => i.Status is DataSubjectRequestStatus.Queued or DataSubjectRequestStatus.Running);

    /// <summary>
    /// Gets a value indicating whether the caller may send a request for a customer: its dialog needs the channel
    /// accounts, which only a reader of customer conversations may list.
    /// </summary>
    public bool CanRequestForCustomer => this.CanView && _can(AdminPermissions.ConversationRead);

    /// <summary>Returns what is known about the name of the member a request is about.</summary>
    public SubjectLabel Subject(DataSubjectRequestSnapshot item)
    {
        ArgumentNullException.ThrowIfNull(item);
        Guid id = item.SubjectMemberId;
        if (id == Guid.Empty)
        {
            return new(SubjectState.Unavailable, string.Empty);
        }

        if (_names.TryGetValue(id, out string? name))
        {
            return SubjectLabel.Of(name);
        }

        if (_profiles.TryGet(id, out SubjectLabel label))
        {
            return label;
        }

        // A list that failed and was never read asks no profile, so nothing is on its way.
        return new(_listFailed && !_listRead && !_listRefused ? SubjectState.Unavailable : SubjectState.Loading, string.Empty);
    }

    /// <summary>Returns whether the Download button is enabled for <paramref name="item"/> (completed, unexpired export).</summary>
    public bool CanDownload(DataSubjectRequestSnapshot item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return _can(AdminPermissions.ExportMember)
            && item.Kind is DataSubjectRequestKind.Export or DataSubjectRequestKind.GroupSenderExport
                or DataSubjectRequestKind.ContactExport
            && item.Status == DataSubjectRequestStatus.Completed
            && item.ExpiresAtUnixMs > _time.GetUtcNow().ToUnixTimeMilliseconds();
    }

    /// <summary>
    /// Loads the newest pages, up to <see cref="LoadPages"/>, always reloads the member names used to label subjects, and starts polling while a
    /// request is queued or running. Subjects the member list does not name are asked for one by one, without being
    /// awaited; <see cref="Changed"/> follows each answer.
    /// </summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        await this.LoadCoreAsync(alwaysRefreshNames: true, ct).ConfigureAwait(false);
        this.EnsurePolling();
    }

    /// <summary>
    /// Poll refresh: loads the newest page and refetches the member names only when they were never loaded or a request
    /// appeared or changed status (an erasure that completes turns the subject into the deleted-user label).
    /// </summary>
    public Task RefreshAsync(CancellationToken ct = default) => this.LoadCoreAsync(alwaysRefreshNames: false, ct);

    private async Task LoadCoreAsync(bool alwaysRefreshNames, CancellationToken ct)
    {
        IComplianceSocketClient? client = _client();
        IMemberSocketClient? members = _members();
        if (client is null || members is null)
        {
            return;
        }

        await _loads.RunAsync(
            v => this.IsLoading = v,
            k => this.ErrorKey = k,
            async ticket =>
            {
                (OpStatus status, IReadOnlyList<DataSubjectRequestSnapshot> page) = await client
                    .ListDataSubjectRequestsAsync(PageSize, Guid.Empty, ct).ConfigureAwait(false);
                if (!_loads.IsCurrent(ticket))
                {
                    return;
                }

                if (status != OpStatus.Ok)
                {
                    this.ErrorKey = ScreenErrors.ForStatus(status);
                    return;
                }

                bool full = page.Count >= PageSize;
                if (alwaysRefreshNames)
                {
                    (page, full) = await this.ReadOlderAsync(client, page, ticket, ct).ConfigureAwait(false);
                    if (!_loads.IsCurrent(ticket))
                    {
                        return;
                    }
                }

                // Keep older pages already loaded; the pages just read replace rows with the same id.
                HashSet<Guid> fresh = [.. page.Select(static i => i.RequestId)];
                List<DataSubjectRequestSnapshot> older = [.. _items.Where(i => !fresh.Contains(i.RequestId) && (page.Count == 0 || i.RequestedAtUnixMs < page[^1].RequestedAtUnixMs))];
                Dictionary<Guid, DataSubjectRequestStatus> previous = [];
                foreach (DataSubjectRequestSnapshot old in _items)
                {
                    previous[old.RequestId] = old.Status;
                }

                _items = [.. page, .. older];
                this.HasMore = full || (older.Count > 0 && this.HasMore);
                if (alwaysRefreshNames || HasChanged(previous, _items))
                {
                    // Stays set until a names fetch succeeds, so a failed or cancelled fetch is retried by the next poll.
                    _namesStale = true;
                }

                this.NoteCompletedErasures();

                // A list that was refused is asked again by an explicit load only, never by a refresh.
                if (_namesStale && (alwaysRefreshNames || !_listRefused))
                {
                    await this.LoadNamesAsync(members, ticket, ct).ConfigureAwait(false);
                }

                if (_loads.IsCurrent(ticket))
                {
                    this.StartNaming();
                }
            },
            ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Opens the group sender dialog over the channel accounts. When the list cannot be fetched the dialog opens
    /// without accounts and shows the error.
    /// </summary>
    public async Task OpenGroupSenderAsync(CancellationToken ct = default)
    {
        IReadOnlyList<ChannelAccountSnapshot> accounts = [];
        string? errorKey = null;
        if (_accounts() is { } client)
        {
            try
            {
                ListChannelAccountsOutcome outcome = await client.ListChannelAccountsAsync(ct).ConfigureAwait(false);
                if (outcome.IsOk)
                {
                    accounts = outcome.Accounts;
                }
                else
                {
                    errorKey = ScreenErrors.ForStatus(outcome.Status);
                }
            }
            catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
            {
                errorKey = ScreenErrors.ForException(ex);
            }
        }

        this.GroupSender.Open(accounts, errorKey);
    }

    /// <summary>Sends the group sender request and reloads the queue when it was accepted.</summary>
    public async Task SubmitGroupSenderAsync(CancellationToken ct = default)
    {
        if (await this.GroupSender.ConfirmAsync(ct).ConfigureAwait(false))
        {
            await this.LoadAsync(ct).ConfigureAwait(false);
        }
    }

    /// <summary>Resource key of the request kind.</summary>
    public static string KindKey(DataSubjectRequestKind kind)
        => kind switch
        {
            DataSubjectRequestKind.Export => "Dsr_Kind_Export",
            DataSubjectRequestKind.MemberErasure => "Dsr_Kind_MemberErasure",
            DataSubjectRequestKind.ContactErasure => "Dsr_Kind_ContactErasure",
            DataSubjectRequestKind.GroupSenderExport => "Dsr_Kind_GroupSenderExport",
            DataSubjectRequestKind.GroupSenderErasure => "Dsr_Kind_GroupSenderErasure",
            DataSubjectRequestKind.ContactExport => "Dsr_Kind_ContactExport",
            _ => "Dsr_Kind_Export",
        };

    /// <summary>Resource key of the subject label of a kind whose subject is not a member; null for a member request.</summary>
    public static string? SubjectKey(DataSubjectRequestKind kind)
        => kind switch
        {
            DataSubjectRequestKind.ContactErasure or DataSubjectRequestKind.ContactExport => "Dsr_Subject_Contact",
            DataSubjectRequestKind.GroupSenderExport or DataSubjectRequestKind.GroupSenderErasure => "Dsr_Subject_GroupSender",
            DataSubjectRequestKind.Export or DataSubjectRequestKind.MemberErasure => null,
            _ => null,
        };

    /// <summary>Resource key of the request status.</summary>
    public static string StatusKey(DataSubjectRequestStatus status)
        => status switch
        {
            DataSubjectRequestStatus.Queued => "Dsr_Status_Queued",
            DataSubjectRequestStatus.Running => "Dsr_Status_Running",
            DataSubjectRequestStatus.Completed => "Dsr_Status_Completed",
            DataSubjectRequestStatus.Failed => "Dsr_Status_Failed",
            DataSubjectRequestStatus.Expired => "Dsr_Status_Expired",
            DataSubjectRequestStatus.Blocked => "Dsr_Status_Blocked",
            _ => "Dsr_Status_Queued",
        };

    /// <summary>Badge modifier of the request status.</summary>
    public static string StatusBadge(DataSubjectRequestStatus status)
        => status switch
        {
            DataSubjectRequestStatus.Completed => "success",
            DataSubjectRequestStatus.Failed or DataSubjectRequestStatus.Blocked => "danger",
            DataSubjectRequestStatus.Running => "info",
            DataSubjectRequestStatus.Queued or DataSubjectRequestStatus.Expired => "neutral",
            _ => "neutral",
        };

    /// <summary>Formats a result size in MB, or in KB (at least 1) below one MB.</summary>
    public static string FormatSize(long bytes)
        => bytes >= 1024 * 1024
            ? (bytes / (1024.0 * 1024.0)).ToString("0.#", CultureInfo.InvariantCulture) + " MB"
            : Math.Max(1, bytes / 1024).ToString(CultureInfo.InvariantCulture) + " KB";

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _life.Cancel();
        _life.Dispose();
        _poll?.Cancel();
        _poll?.Dispose();
        _poll = null;
    }

    // The server lists newest first only: an overdue request may be on any older page, so an explicit load reads on.
    // A later page that fails ends the reading, and what was read is kept.
    private async Task<(List<DataSubjectRequestSnapshot> Read, bool Full)> ReadOlderAsync(
        IComplianceSocketClient client, IReadOnlyList<DataSubjectRequestSnapshot> newest, long ticket, CancellationToken ct)
    {
        List<DataSubjectRequestSnapshot> read = [.. newest];
        HashSet<Guid> known = [.. newest.Select(static i => i.RequestId)];
        bool full = newest.Count >= PageSize;
        for (int page = 1; full && page < LoadPages && _loads.IsCurrent(ticket); page++)
        {
            (OpStatus status, IReadOnlyList<DataSubjectRequestSnapshot> older) = await client
                .ListDataSubjectRequestsAsync(PageSize, read[^1].RequestId, ct).ConfigureAwait(false);
            if (status != OpStatus.Ok)
            {
                break;
            }

            read.AddRange(older.Where(i => known.Add(i.RequestId)));
            full = older.Count >= PageSize;
        }

        return (read, full);
    }

    /// <summary>Appends the next older page.</summary>
    public async Task LoadMoreAsync(CancellationToken ct = default)
    {
        IComplianceSocketClient? client = _client();
        if (client is null || _items.Count == 0 || this.IsLoading)
        {
            return;
        }

        await _loads.RunAsync(
            v => this.IsLoading = v,
            k => this.ErrorKey = k,
            async ticket =>
            {
                (OpStatus status, IReadOnlyList<DataSubjectRequestSnapshot> page) = await client
                    .ListDataSubjectRequestsAsync(PageSize, _items[^1].RequestId, ct).ConfigureAwait(false);
                if (!_loads.IsCurrent(ticket))
                {
                    return;
                }

                if (status != OpStatus.Ok)
                {
                    this.ErrorKey = ScreenErrors.ForStatus(status);
                    return;
                }

                HashSet<Guid> known = [.. _items.Select(static i => i.RequestId)];
                _items = [.. _items, .. page.Where(i => !known.Contains(i.RequestId))];
                this.HasMore = page.Count >= PageSize;
                this.NoteCompletedErasures();
                this.StartNaming();
            },
            ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Requests a short-lived download URL for <paramref name="item"/>. Returns the URL for the caller to navigate to
    /// immediately, or null (with <see cref="ErrorKey"/> set). The URL is not kept anywhere.
    /// </summary>
    public async Task<string?> GetDownloadUrlAsync(DataSubjectRequestSnapshot item, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        IComplianceSocketClient? client = _client();
        if (client is null || !this.CanDownload(item))
        {
            return null;
        }

        this.ErrorKey = null;
        try
        {
            (OpStatus status, DataSubjectExportDownloadSnapshot? download) = await client
                .GetDataSubjectExportDownloadAsync(item.RequestId, ct).ConfigureAwait(false);
            if (status != OpStatus.Ok || download is null || download.Url.Length == 0)
            {
                this.ErrorKey = status == OpStatus.NotFound ? "Dsr_Error_ExportGone" : ScreenErrors.ForStatus(status == OpStatus.Ok ? OpStatus.Fault : status);
                return null;
            }

            return download.Url;
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            this.ErrorKey = ScreenErrors.ForException(ex);
            return null;
        }
    }

    private bool Matches(DataSubjectRequestStatus status) => this.Filter switch
    {
        DataRequestFilter.Waiting => status is DataSubjectRequestStatus.Queued or DataSubjectRequestStatus.Running,
        DataRequestFilter.Done => status == DataSubjectRequestStatus.Completed,
        DataRequestFilter.Problem => status is DataSubjectRequestStatus.Failed or DataSubjectRequestStatus.Blocked,
        DataRequestFilter.Expired => status == DataSubjectRequestStatus.Expired,
        DataRequestFilter.All => true,
        _ => true,
    };

    /// <summary>Resource key of the sentence that says why a request stands as it does, or null.</summary>
    public static string? ReasonKey(DataSubjectRequestStatus status)
        => status == DataSubjectRequestStatus.Blocked ? "Dsr_Reason_Blocked" : null;

    // Polls only while a request is queued or running; the loop ends by itself when nothing is active.
    private void EnsurePolling()
    {
        if (_disposed || _poll is not null || !this.ShouldPoll)
        {
            return;
        }

        CancellationTokenSource cts = new();
        _poll = cts;
        _ = this.PollAsync(cts);
    }

    private async Task PollAsync(CancellationTokenSource cts)
    {
        CancellationToken ct = cts.Token;
        using PeriodicTimer timer = new(s_pollInterval, _time);
        try
        {
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                await this.RefreshAsync(ct).ConfigureAwait(false);
                this.Changed?.Invoke();
                if (!this.ShouldPoll)
                {
                    break;
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Disposed.
        }
        finally
        {
            if (ReferenceEquals(_poll, cts))
            {
                _poll = null;
            }

            cts.Dispose();
        }
    }

    private static bool HasChanged(Dictionary<Guid, DataSubjectRequestStatus> previous, List<DataSubjectRequestSnapshot> current)
    {
        if (previous.Count != current.Count)
        {
            return true;
        }

        foreach (DataSubjectRequestSnapshot item in current)
        {
            if (!previous.TryGetValue(item.RequestId, out DataSubjectRequestStatus status) || status != item.Status)
            {
                return true;
            }
        }

        return false;
    }

    private async Task LoadNamesAsync(IMemberSocketClient client, long ticket, CancellationToken ct)
    {
        if (!_can(AdminPermissions.MemberRead))
        {
            _listRefused = true;
            return;
        }

        try
        {
            (OpStatus status, IReadOnlyList<AdminMemberSnapshot> members) = await client.ListMembersForAdminAsync(ct).ConfigureAwait(false);
            if (!_loads.IsCurrent(ticket))
            {
                return;
            }

            _listRefused = status == OpStatus.Forbidden;
            _listFailed = status is not (OpStatus.Ok or OpStatus.Forbidden);
            if (status == OpStatus.Ok)
            {
                _names = members.ToDictionary(static m => m.MemberId, static m => m.DisplayName);
                _namesStale = false;
                _listRead = true;
            }
            else if (_listFailed)
            {
                this.ErrorKey = ScreenErrors.ForStatus(status);
            }
        }
        catch (Exception ex) when (ScreenErrors.IsForbidden(ex))
        {
            if (_loads.IsCurrent(ticket))
            {
                _listRefused = true;
                _listFailed = false;
            }
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            if (_loads.IsCurrent(ticket))
            {
                _listFailed = true;
            }

            throw;
        }
    }

    // A name read before a listed erasure completed is read again.
    private void NoteCompletedErasures()
    {
        foreach (DataSubjectRequestSnapshot item in _items)
        {
            if (item.Kind == DataSubjectRequestKind.MemberErasure && item.Status == DataSubjectRequestStatus.Completed)
            {
                _profiles.NoteErasure(item.RequestId, item.SubjectMemberId);
            }
        }
    }

    // One round at a time, and only once the member list has answered: a member it holds costs no profile.
    private void StartNaming()
    {
        if (!_naming && !_disposed && (_listRead || _listRefused))
        {
            _ = this.NameSubjectsAsync(_life.Token);
        }
    }

    private async Task NameSubjectsAsync(CancellationToken ct)
    {
        _naming = true;
        try
        {
            while (this.NextUnnamed() is Guid id && id != Guid.Empty && _members() is { } members)
            {
                Task? ask = _profiles.PendingFor(id);
                if (ask is null)
                {
                    if (!_profiles.TryTake(_time.GetUtcNow(), out TimeSpan wait))
                    {
                        await Task.Delay(wait, _time, ct).ConfigureAwait(false);
                        continue;
                    }

                    ask = _profiles.AskAsync(members, id, _time);
                }

                await ask.WaitAsync(ct).ConfigureAwait(false);
                if (_profiles.TryGet(id, out _))
                {
                    this.Changed?.Invoke();
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Disposed.
        }
        finally
        {
            _naming = false;
        }
    }

    private Guid NextUnnamed()
        => _items
            .Where(i => !_names.ContainsKey(i.SubjectMemberId) && !_profiles.TryGet(i.SubjectMemberId, out _))
            .Select(static i => i.SubjectMemberId)
            .FirstOrDefault(static id => id != Guid.Empty);
}

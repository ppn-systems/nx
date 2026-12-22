// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;
using Nx.Socket.Omnichannel;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// State of the <c>/data-requests</c> page: the data-subject request queue (newest first, keyset paging) and the
/// export download action. The download URL is a bearer credential: it is handed to the caller once and never stored.
/// </summary>
public sealed class DataRequestsScreen : IDisposable
{
    private const int PageSize = 50;

    private static readonly TimeSpan s_pollInterval = TimeSpan.FromSeconds(10);

    private readonly LoadSequence _loads = new();
    private readonly Func<IComplianceSocketClient?> _client;
    private readonly Func<IMemberSocketClient?> _members;
    private readonly Func<IChannelAccountSocketClient?> _accounts;
    private readonly Func<string, bool> _can;
    private readonly TimeProvider _time;
    private List<DataSubjectRequestSnapshot> _items = [];
    private Dictionary<Guid, string> _names = [];
    private bool _namesStale = true;
    private CancellationTokenSource? _poll;
    private bool _disposed;

    /// <summary>Initializes the screen.</summary>
    public DataRequestsScreen(
        Func<IComplianceSocketClient?> client,
        Func<IMemberSocketClient?> members,
        Func<IChannelAccountSocketClient?> accounts,
        Func<string, bool> can,
        TimeProvider? time = null)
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
        this.GroupSender = new GroupSenderRequestDialog(new MemberDialogGate(), client);
    }

    /// <summary>Raised after a poll refreshed the list.</summary>
    public event Action? Changed;

    /// <summary>Gets the dialog that exports or anonymises one group sender.</summary>
    public GroupSenderRequestDialog GroupSender { get; }

    /// <summary>Gets the loaded requests, newest first.</summary>
    public IReadOnlyList<DataSubjectRequestSnapshot> Items => _items;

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

    /// <summary>Returns the member's display name for a request, or null when unknown or erased (clients show the "deleted user" label).</summary>
    public string? SubjectName(DataSubjectRequestSnapshot item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.SubjectMemberId != Guid.Empty && _names.TryGetValue(item.SubjectMemberId, out string? name) && name.Length > 0 ? name : null;
    }

    /// <summary>Returns whether the Download button is enabled for <paramref name="item"/> (completed, unexpired export).</summary>
    public bool CanDownload(DataSubjectRequestSnapshot item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return _can(AdminPermissions.ExportMember)
            && item.Kind is DataSubjectRequestKind.Export or DataSubjectRequestKind.GroupSenderExport
            && item.Status == DataSubjectRequestStatus.Completed
            && item.ExpiresAtUnixMs > _time.GetUtcNow().ToUnixTimeMilliseconds();
    }

    /// <summary>
    /// Loads the newest page, always reloads the member names used to label subjects, and starts polling while a
    /// request is queued or running.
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

                // Keep older pages already loaded; the newest page replaces rows with the same id.
                HashSet<Guid> fresh = [.. page.Select(static i => i.RequestId)];
                List<DataSubjectRequestSnapshot> older = [.. _items.Where(i => !fresh.Contains(i.RequestId) && (page.Count == 0 || i.RequestedAtUnixMs < page[^1].RequestedAtUnixMs))];
                Dictionary<Guid, DataSubjectRequestStatus> previous = [];
                foreach (DataSubjectRequestSnapshot old in _items)
                {
                    previous[old.RequestId] = old.Status;
                }

                _items = [.. page, .. older];
                this.HasMore = page.Count >= PageSize || (older.Count > 0 && this.HasMore);
                if (alwaysRefreshNames || HasChanged(previous, _items))
                {
                    // Stays set until a names fetch succeeds, so a failed or cancelled fetch is retried by the next poll.
                    _namesStale = true;
                }

                if (_namesStale)
                {
                    await this.LoadNamesAsync(members, ticket, ct).ConfigureAwait(false);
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
            _ => "Dsr_Kind_Export",
        };

    /// <summary>Resource key of the subject label of a kind whose subject is not a member; null for a member request.</summary>
    public static string? SubjectKey(DataSubjectRequestKind kind)
        => kind switch
        {
            DataSubjectRequestKind.ContactErasure => "Dsr_Subject_Contact",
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
        _disposed = true;
        _poll?.Cancel();
        _poll?.Dispose();
        _poll = null;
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
            return;
        }

        try
        {
            (OpStatus status, IReadOnlyList<AdminMemberSnapshot> members) = await client.ListMembersForAdminAsync(ct).ConfigureAwait(false);
            if (_loads.IsCurrent(ticket) && status == OpStatus.Ok)
            {
                _names = members.ToDictionary(static m => m.MemberId, static m => m.DisplayName);
                _namesStale = false;
            }
            else if (_loads.IsCurrent(ticket) && status is not (OpStatus.Ok or OpStatus.Forbidden))
            {
                this.ErrorKey = ScreenErrors.ForStatus(status);
            }
        }
        catch (Exception ex) when (ScreenErrors.IsForbidden(ex))
        {
            // The requests stay listed without names.
        }
    }
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// State of the <c>/data-requests</c> page: the data-subject request queue (newest first, keyset paging) and the
/// export download action. The download URL is a bearer credential: it is handed to the caller once and never stored.
/// </summary>
public sealed class DataRequestsScreen
{
    private const int PageSize = 50;

    private readonly LoadSequence _loads = new();
    private readonly Func<IComplianceSocketClient?> _client;
    private readonly Func<IMemberSocketClient?> _members;
    private readonly Func<string, bool> _can;
    private readonly TimeProvider _time;
    private List<DataSubjectRequestSnapshot> _items = [];
    private Dictionary<Guid, string> _names = [];
    private bool _namesStale = true;

    /// <summary>Initializes the screen.</summary>
    public DataRequestsScreen(Func<IComplianceSocketClient?> client, Func<IMemberSocketClient?> members, Func<string, bool> can, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(can);
        _client = client;
        _members = members;
        _can = can;
        _time = time ?? TimeProvider.System;
    }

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

    /// <summary>Loads the newest page and always reloads the member names used to label subjects.</summary>
    public Task LoadAsync(CancellationToken ct = default) => this.LoadCoreAsync(alwaysRefreshNames: true, ct);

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
            }).ConfigureAwait(false);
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
            }).ConfigureAwait(false);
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
        catch (Exception ex) when (ScreenErrors.IsTransport(ex))
        {
            this.ErrorKey = ScreenErrors.Network;
            return null;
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

        (OpStatus status, IReadOnlyList<AdminMemberSnapshot> members) = await client.ListMembersForAdminAsync(ct).ConfigureAwait(false);
        if (_loads.IsCurrent(ticket) && status == OpStatus.Ok)
        {
            _names = members.ToDictionary(static m => m.MemberId, static m => m.DisplayName);
            _namesStale = false;
        }
    }
}

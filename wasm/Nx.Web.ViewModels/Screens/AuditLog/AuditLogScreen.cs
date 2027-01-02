// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Socket.Identity;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.Compliance;
using Nx.Socket.Identity.Members;
using Nx.Web.ViewModels.Screens.People;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens.AuditLog;

/// <summary>
/// State of <c>/audit</c>. The page address holds the filters and the place in the list: <see cref="ShowAsync"/> applies one, and a change of
/// filter is a new <see cref="AuditQuery"/> the page navigates to.
/// </summary>
public sealed class AuditLogScreen
{
    /// <summary>Rows per page.</summary>
    public const int PageSize = 50;

    private readonly Func<IComplianceSocketClient?> _client;
    private readonly Func<IMemberSocketClient?> _members;
    private readonly Func<string, bool> _can;
    private readonly TimeProvider _time;
    private readonly TimeZoneInfo _zone;
    private readonly Dictionary<Guid, string> _names = [];
    private string? _address;
    private readonly LoadSequence _loads = new();
    private List<AuditRow> _rows = [];
    // The filters and the place of the shown rows; null while nothing was answered for the asked filters.
    private AuditQuery? _shown;
    private AuditQuery? _asked;
    private bool _hasMore;
    private bool _membersLoaded;

    /// <summary>Initializes the screen with the default filters: the last seven days in <paramref name="zone"/>.</summary>
    public AuditLogScreen(Func<IComplianceSocketClient?> client, Func<IMemberSocketClient?> members, Func<string, bool> can, TimeProvider time, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(can);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(zone);
        _client = client;
        _members = members;
        _can = can;
        _time = time;
        _zone = zone;
        this.FromDate = this.Query.From;
        this.ToDate = this.Query.To;
        this.ActorSearch = new MemberSearch(members, time);
        this.TargetSearch = new MemberSearch(members, time);
    }

    /// <summary>Gets a value indicating whether the screen may be shown.</summary>
    public bool CanView => _can(AdminPermissions.AuditRead);

    /// <summary>
    /// Gets a value indicating whether the one search for a person looks for whom something was done to, not for who
    /// did it. An address that names one side sets it.
    /// </summary>
    public bool IsPickingTarget { get; private set; }

    /// <summary>The shown filters with the person picked on the chosen side.</summary>
    public AuditQuery WithPerson(Guid memberId)
        => this.IsPickingTarget ? this.Query with { TargetMemberId = memberId } : this.Query with { ActorMemberId = memberId };

    /// <summary>
    /// Chooses the side of the person and returns the filters of that choice: a person picked on the other side alone
    /// moves over; with nobody, or with both sides picked, the filters stay as they are.
    /// </summary>
    public AuditQuery WithPersonSide(bool target)
    {
        this.IsPickingTarget = target;
        AuditQuery query = this.Query;
        Guid actor = query.ActorMemberId;
        Guid affected = query.TargetMemberId;
        if (target && actor != Guid.Empty && affected == Guid.Empty)
        {
            return query with { ActorMemberId = Guid.Empty, TargetMemberId = actor };
        }

        return !target && affected != Guid.Empty && actor == Guid.Empty
            ? query with { ActorMemberId = affected, TargetMemberId = Guid.Empty }
            : query;
    }

    /// <summary>Gets today in the browser's time zone.</summary>
    public DateOnly Today => this.DayOf(_time.GetUtcNow());

    /// <summary>
    /// Gets the filters of the shown address. They are resolved against today on every read, so that an address without
    /// dates stays the default view after midnight.
    /// </summary>
    public AuditQuery Query => AuditQuery.Parse(_address, this.Today);

    /// <summary>Gets or sets the first day of the own range being typed.</summary>
    public DateOnly FromDate { get; set; }

    /// <summary>Gets or sets the last day of the own range being typed.</summary>
    public DateOnly ToDate { get; set; }

    /// <summary>Gets a value indicating whether the typed own range was refused.</summary>
    public bool IsRangeInvalid { get; private set; }

    /// <summary>Gets the search of the "done by" filter.</summary>
    public AuditPersonPicker ActorPicker { get; } = new();

    /// <summary>Gets the search of the "affected member" filter.</summary>
    public AuditPersonPicker TargetPicker { get; } = new();

    /// <summary>Gets the "done by" search on the server, used when <see cref="SearchesServer"/>.</summary>
    public MemberSearch ActorSearch { get; }

    /// <summary>Gets the "affected member" search on the server, used when <see cref="SearchesServer"/>.</summary>
    public MemberSearch TargetSearch { get; }

    /// <summary>
    /// Gets a value indicating whether people are searched for on the server: the caller may not read the
    /// administrative list, which the two pickers otherwise search here.
    /// </summary>
    public bool SearchesServer { get; private set; }

    /// <summary>Gets a value indicating whether people can be searched for.</summary>
    public bool CanPickPeople { get; private set; }

    /// <summary>Gets a value indicating whether the member directory could not be loaded.</summary>
    public bool MembersFailed { get; private set; }

    /// <summary>Gets the shown rows, newest first: one page.</summary>
    public IReadOnlyList<AuditRow> Rows => _rows;

    /// <summary>Gets how many entries match the shown filters, wherever in the list one is.</summary>
    public PagedTotal Total { get; private set; }

    /// <summary>Gets a value indicating whether entries newer than the shown ones exist.</summary>
    public bool HasNewer => _shown is { } shown && (shown.BeforeId != Guid.Empty || (shown.AfterId != Guid.Empty && _hasMore));

    /// <summary>Gets a value indicating whether entries older than the shown ones exist.</summary>
    public bool HasOlder => _shown is { } shown && (shown.AfterId != Guid.Empty || _hasMore);

    /// <summary>The place of the page newer than the shown one.</summary>
    public AuditQuery Newer => _rows.Count == 0 ? this.Query.Filters : this.Query.Filters with { AfterId = _rows[0].Entry.Id };

    /// <summary>The place of the page older than the shown one.</summary>
    public AuditQuery Older => _rows.Count == 0 ? this.Query.Filters : this.Query.Filters with { BeforeId = _rows[^1].Entry.Id };

    /// <summary>
    /// Gets a value indicating whether the last load left the asked place for the newest entries, because nothing, or
    /// less than a page of the newest, was there. The page then replaces its address with <see cref="Query"/>.
    /// </summary>
    public bool LeftPlace { get; private set; }

    /// <summary>Gets a value indicating whether a request is in flight for the shown address.</summary>
    public bool IsLoading { get; private set; }

    /// <summary>Gets the localization key of the last error, or null. Rows shown beside it are the ones shown before.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Returns the loaded rows grouped by day, each day once.</summary>
    public List<AuditDay> Days()
    {
        List<AuditDay> days = [];
        Dictionary<DateOnly, List<AuditRow>> byDate = [];
        foreach (AuditRow row in this.Rows)
        {
            DateOnly date = this.DayOf(DateTimeOffset.FromUnixTimeMilliseconds(row.Entry.CreatedAtUnixMs));
            if (!byDate.TryGetValue(date, out List<AuditRow>? rows))
            {
                rows = [];
                byDate.Add(date, rows);
                days.Add(new AuditDay(date, rows));
            }

            rows.Add(row);
        }

        return days;
    }

    /// <summary>The name of a member, from the directory or a loaded row; null when neither knows it.</summary>
    public string? NameOf(Guid memberId) => _names.GetValueOrDefault(memberId);

    /// <summary>Sets <see cref="FromDate"/> from a <c>yyyy-MM-dd</c> value; an invalid value is ignored.</summary>
    public void SetFrom(string? value)
    {
        if (DateOnly.TryParseExact(value, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out DateOnly date))
        {
            this.FromDate = date;
        }
    }

    /// <summary>Sets <see cref="ToDate"/> from a <c>yyyy-MM-dd</c> value; an invalid value is ignored.</summary>
    public void SetTo(string? value)
    {
        if (DateOnly.TryParseExact(value, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out DateOnly date))
        {
            this.ToDate = date;
        }
    }

    /// <summary>The shown filters over the typed dates, or null when the dates cannot be asked for.</summary>
    public AuditQuery? OwnRange()
    {
        this.IsRangeInvalid = !AuditQuery.IsValidRange(this.FromDate, this.ToDate);
        if (this.IsRangeInvalid)
        {
            return null;
        }

        return this.Query with { From = this.FromDate, To = this.ToDate };
    }

    /// <summary>The shown filters with one action from the select (the number, or empty for any).</summary>
    public AuditQuery WithAction(string? value)
        => this.Query with
        {
            Question = AuditQuestion.None,
            Action = byte.TryParse(value, out byte number) ? (AuditAction)number : AuditAction.None,
        };

    /// <summary>The shown filters with a ready question; the one already on is turned off.</summary>
    public AuditQuery WithQuestion(AuditQuestion question)
        => this.Query with
        {
            Question = this.Query.Question == question ? AuditQuestion.None : question,
            Action = AuditAction.None,
        };

    /// <summary>Applies the filters of <paramref name="address"/> and loads their first page.</summary>
    public async Task ShowAsync(string? address, CancellationToken ct = default)
    {
        if (!this.CanView)
        {
            return;
        }

        _address = address;
        AuditQuery query = this.Query;
        this.FromDate = query.From;
        this.ToDate = query.To;
        if (query.ActorMemberId == Guid.Empty != (query.TargetMemberId == Guid.Empty))
        {
            this.IsPickingTarget = query.TargetMemberId != Guid.Empty;
        }

        this.IsRangeInvalid = false;
        this.ActorPicker.Search(string.Empty);
        this.TargetPicker.Search(string.Empty);
        this.CloseSearch(this.ActorSearch);
        this.CloseSearch(this.TargetSearch);
        Task members = this.LoadMembersAsync(ct);
        await this.LoadPageAsync(ct).ConfigureAwait(false);
        await members.ConfigureAwait(false);
        await this.NameFiltersAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Asks for the shown address again, after a reconnect or a failure.</summary>
    public Task ReloadAsync(CancellationToken ct = default) => this.ShowAsync(_address, ct);

    /// <summary>Loads the member directory once; a failed load is tried again by the next call.</summary>
    public async Task LoadMembersAsync(CancellationToken ct = default)
    {
        IMemberSocketClient? directory = _members();
        if (_membersLoaded || !_can(AdminPermissions.MemberRead))
        {
            return;
        }

        this.MembersFailed = false;
        if (directory is null)
        {
            this.MembersFailed = true;
            return;
        }

        // Taken before the await, so that a filter change in the meantime does not ask a second time.
        _membersLoaded = true;
        try
        {
            (OpStatus status, IReadOnlyList<OrganizationMemberSnapshot>? members) = await ListPeopleAsync(directory, ct).ConfigureAwait(false);
            if (members is null)
            {
                this.SearchesServer = true;
                this.CanPickPeople = true;
                return;
            }

            if (status == OpStatus.Ok)
            {
                foreach (OrganizationMemberSnapshot member in members)
                {
                    this.Remember(member.MemberId, member.DisplayName);
                }

                this.ActorPicker.SetMembers(members);
                this.TargetPicker.SetMembers(members);
                this.CanPickPeople = true;
                return;
            }

            this.MembersFailed = status != OpStatus.Forbidden;
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            this.MembersFailed = !ScreenErrors.IsForbidden(ex);
        }

        _membersLoaded = false;
    }

    // The log is mostly about locked accounts when something went wrong, and only the administrative list has them.
    // It needs more rights than the log, so a refusal (null members) falls back to searching the active members.
    private static async Task<(OpStatus Status, IReadOnlyList<OrganizationMemberSnapshot>? Members)> ListPeopleAsync(
        IMemberSocketClient directory,
        CancellationToken ct)
    {
        try
        {
            (OpStatus status, IReadOnlyList<AdminMemberSnapshot> all) = await directory.ListMembersForAdminAsync(ct).ConfigureAwait(false);
            if (status != OpStatus.Forbidden)
            {
                return (status, [.. all.Select(static m => new OrganizationMemberSnapshot(m.MemberId, m.DisplayName, m.Email))]);
            }
        }
        catch (Exception ex) when (ScreenErrors.IsForbidden(ex))
        {
            // Fall back below.
        }

        return (OpStatus.Ok, null);
    }

    // The names of the people picked are kept for the filter chips before the rows go.
    private void CloseSearch(MemberSearch search)
    {
        foreach (OrganizationMemberSnapshot member in search.Results)
        {
            this.Remember(member.MemberId, member.DisplayName);
        }

        search.Close();
    }

    // An address can filter by somebody no loaded row names: that one person is asked for.
    private async Task NameFiltersAsync(CancellationToken ct)
    {
        IMemberSocketClient? directory = _members();
        if (!this.SearchesServer || directory is null)
        {
            return;
        }

        AuditQuery query = this.Query;
        foreach (Guid id in new[] { query.ActorMemberId, query.TargetMemberId })
        {
            if (id == Guid.Empty || _names.ContainsKey(id))
            {
                continue;
            }

            try
            {
                (OpStatus status, MemberProfileSnapshot? profile) = await directory.GetMemberProfileAsync(id, ct).ConfigureAwait(false);
                if (status == OpStatus.Ok && profile is not null)
                {
                    this.Remember(id, profile.DisplayName);
                }
            }
            catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
            {
                return;
            }
        }
    }

    // One request for the page of the address. A change of filter empties the list at once; a move to another place
    // keeps the shown rows until the answer, and a failure leaves them.
    private async Task LoadPageAsync(CancellationToken ct)
    {
        AuditQuery query = this.Query;
        if (_asked?.Filters != query.Filters)
        {
            _rows = [];
            _shown = null;
            this.Total = default;
        }

        _asked = query;
        this.LeftPlace = false;
        await _loads.RunAsync(
            v => this.IsLoading = v,
            k => this.ErrorKey = k,
            async ticket =>
            {
                IComplianceSocketClient? client = _client();
                if (client is null)
                {
                    this.ErrorKey = ScreenErrors.Network;
                    return;
                }

                AuditQuery place = query;
                AuditLogPage page = await client.ReadAuditLogAsync(this.FilterOf(place), ct).ConfigureAwait(false);

                // Nothing at the asked place, or going up a last page that is not full: the newest page says more.
                bool leave = place != place.Filters && page.Status == OpStatus.Ok && _loads.IsCurrent(ticket)
                    && (page.Entries.Count == 0 || (place.AfterId != Guid.Empty && !page.HasMore && page.Entries.Count < PageSize));
                if (leave)
                {
                    place = place.Filters;
                    page = await client.ReadAuditLogAsync(this.FilterOf(place), ct).ConfigureAwait(false);
                }

                // An answer for an address that is no longer shown changes nothing.
                if (!_loads.IsCurrent(ticket))
                {
                    return;
                }

                if (page.Status != OpStatus.Ok)
                {
                    this.ErrorKey = ScreenErrors.ForStatus(page.Status);
                    return;
                }

                if (leave)
                {
                    _address = place.ToAddress(this.Today);
                    _asked = place;
                    this.LeftPlace = true;
                }

                _shown = place;
                _hasMore = page.HasMore;
                this.Total = page.Total;
                _rows = [.. page.Entries.Select(static e => new AuditRow(e))];
                foreach (AuditRow row in _rows)
                {
                    this.Remember(row.Entry.ActorMemberId, row.Entry.ActorDisplayName);
                    this.Remember(row.Entry.TargetMemberId, row.Entry.TargetDisplayName);
                }
            },
            ct).ConfigureAwait(false);
    }

    private AuditLogFilter FilterOf(AuditQuery query) => new()
    {
        ActorMemberId = query.ActorMemberId,
        TargetMemberId = query.TargetMemberId,
        Actions = query.Question != AuditQuestion.None ? AuditQuery.ActionsOf(query.Question)
            : query.Action != AuditAction.None ? [query.Action] : [],
        FromUnixMs = this.StartOfDayMs(query.From),
        ToUnixMs = this.StartOfDayMs(query.To.AddDays(1)),
        BeforeId = query.BeforeId,
        AfterId = query.AfterId,
        Limit = PageSize,
    };

    private void Remember(Guid memberId, string name)
    {
        if (memberId != Guid.Empty && !string.IsNullOrEmpty(name))
        {
            _names[memberId] = name;
        }
    }

    private DateOnly DayOf(DateTimeOffset instant) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, _zone).DateTime);

    private long StartOfDayMs(DateOnly date)
    {
        DateTime local = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, _zone.GetUtcOffset(local)).ToUnixTimeMilliseconds();
    }
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// State of <c>/audit</c>: filters, one page per request (newest first) and "Tải thêm".
/// </summary>
public sealed class AuditLogScreen
{
    /// <summary>Rows per page.</summary>
    public const int PageSize = 50;

    private readonly Func<IComplianceSocketClient?> _client;
    private readonly Func<IMemberSocketClient?> _members;
    private readonly Func<string, bool> _can;
    private readonly TimeZoneInfo _zone;
    private readonly List<AuditRow> _rows = [];
    private static readonly DateOnly s_minDate = new(2000, 1, 1);
    private static readonly DateOnly s_maxDate = new(2100, 12, 31);
    private AuditLogFilter? _applied;

    /// <summary>Initializes the screen with the default filter: the last seven days in <paramref name="zone"/>, today included.</summary>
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
        _zone = zone;
        DateOnly today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), zone).DateTime);
        this.ToDate = today;
        this.FromDate = today.AddDays(-6);
    }

    /// <summary>Gets a value indicating whether the screen may be shown.</summary>
    public bool CanView => _can(AdminPermissions.AuditRead);

    /// <summary>Gets the members offered by the actor and target pickers.</summary>
    public IReadOnlyList<OrganizationMemberSnapshot> Members { get; private set; } = [];

    /// <summary>Gets or sets the actor filter (<see cref="Guid.Empty"/> is any).</summary>
    public Guid ActorMemberId { get; set; }

    /// <summary>Gets or sets the target member filter (<see cref="Guid.Empty"/> is any).</summary>
    public Guid TargetMemberId { get; set; }

    /// <summary>Gets or sets the action filter (<see cref="AuditAction.None"/> is any).</summary>
    public AuditAction Action { get; set; }

    /// <summary>Gets or sets the first day, in the browser's time zone.</summary>
    public DateOnly FromDate { get; set; }

    /// <summary>Gets or sets the last day, in the browser's time zone; the range ends at the end of this day (exclusive).</summary>
    public DateOnly ToDate { get; set; }

    /// <summary>Gets the loaded rows, newest first.</summary>
    public IReadOnlyList<AuditRow> Rows => _rows;

    /// <summary>Gets a value indicating whether the server has older rows than the loaded ones.</summary>
    public bool HasMore { get; private set; }

    /// <summary>Gets a value indicating whether a request is in flight.</summary>
    public bool IsLoading { get; private set; }

    /// <summary>Gets the localization key of the last error, or null.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Sets <see cref="ActorMemberId"/> from a select value.</summary>
    public void SetActor(string? value) => this.ActorMemberId = Guid.TryParse(value, out Guid id) ? id : Guid.Empty;

    /// <summary>Sets <see cref="TargetMemberId"/> from a select value.</summary>
    public void SetTarget(string? value) => this.TargetMemberId = Guid.TryParse(value, out Guid id) ? id : Guid.Empty;

    /// <summary>Sets <see cref="Action"/> from a select value (the numeric action, or empty for any).</summary>
    public void SetAction(string? value)
        => this.Action = byte.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out byte number) ? (AuditAction)number : AuditAction.None;

    /// <summary>Sets <see cref="FromDate"/> from a <c>yyyy-MM-dd</c> value; an invalid value is ignored.</summary>
    public void SetFrom(string? value)
    {
        if (DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly date))
        {
            this.FromDate = date;
        }
    }

    /// <summary>Sets <see cref="ToDate"/> from a <c>yyyy-MM-dd</c> value; an invalid value is ignored.</summary>
    public void SetTo(string? value)
    {
        if (DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly date))
        {
            this.ToDate = date;
        }
    }

    /// <summary>Loads the member pickers (best effort) and the first page.</summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        IMemberSocketClient? directory = _members();
        if (directory is null)
        {
            return;
        }

        try
        {
            (OpStatus memberStatus, IReadOnlyList<OrganizationMemberSnapshot> members) = await directory
                .ListOrganizationMembersAsync(ct).ConfigureAwait(false);
            if (memberStatus == OpStatus.Ok)
            {
                this.Members = members;
            }
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            // The pickers stay empty; the audit request below reports a network failure itself.
        }

        await this.ApplyAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Reloads the first page with the current filter.</summary>
    public Task ApplyAsync(CancellationToken ct = default)
    {
        if (this.FromDate < s_minDate || this.FromDate > s_maxDate
            || this.ToDate < s_minDate || this.ToDate > s_maxDate
            || this.FromDate > this.ToDate)
        {
            this.ErrorKey = "Error_Invalid";
            return Task.CompletedTask;
        }

        // The applied filter is frozen here; "Tải thêm" only changes BeforeId.
        _applied = new AuditLogFilter
        {
            ActorMemberId = this.ActorMemberId,
            Action = this.Action,
            TargetMemberId = this.TargetMemberId,
            FromUnixMs = this.StartOfDayMs(this.FromDate),
            ToUnixMs = this.StartOfDayMs(this.ToDate.AddDays(1)),
            Limit = PageSize,
        };
        return this.FetchAsync(Guid.Empty, replace: true, ct);
    }

    /// <summary>Loads the next (older) page: <c>BeforeId</c> is the id of the last loaded row.</summary>
    public Task LoadMoreAsync(CancellationToken ct = default)
        => _rows.Count == 0 || !this.HasMore || _applied is null
            ? Task.CompletedTask
            : this.FetchAsync(_rows[^1].Entry.Id, replace: false, ct);

    private async Task FetchAsync(Guid beforeId, bool replace, CancellationToken ct)
    {
        IComplianceSocketClient? client = _client();
        if (client is null || this.IsLoading)
        {
            return;
        }

        this.IsLoading = true;
        this.ErrorKey = null;
        try
        {
            AuditLogFilter filter = _applied! with { BeforeId = beforeId };
            (OpStatus status, IReadOnlyList<AuditEntrySnapshot> entries, bool hasMore) = await client
                .ListAuditLogAsync(filter, ct).ConfigureAwait(false);
            if (status != OpStatus.Ok)
            {
                this.ErrorKey = ScreenErrors.ForStatus(status);
                return;
            }

            if (replace)
            {
                _rows.Clear();
            }

            foreach (AuditEntrySnapshot entry in entries)
            {
                _rows.Add(new AuditRow(entry));
            }

            this.HasMore = hasMore;
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            this.ErrorKey = ScreenErrors.ForException(ex);
        }
        finally
        {
            this.IsLoading = false;
        }
    }

    private long StartOfDayMs(DateOnly date)
    {
        DateTime local = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, _zone.GetUtcOffset(local)).ToUnixTimeMilliseconds();
    }
}

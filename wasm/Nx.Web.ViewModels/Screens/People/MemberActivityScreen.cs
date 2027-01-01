// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.Compliance;
using Nx.Web.ViewModels.Screens.AuditLog;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens.People;

/// <summary>The latest audit entries by and about one member, shown on that member's page.</summary>
public sealed class MemberActivityScreen
{
    /// <summary>Entries shown.</summary>
    public const int MaxRows = 10;

    private readonly Func<IComplianceSocketClient?> _client;
    private readonly Func<string, bool> _can;
    private readonly Guid _memberId;
    private readonly LoadSequence _loads = new();

    /// <summary>Initializes the list.</summary>
    /// <param name="client">Accessor of the live compliance client (changes after a reconnect).</param>
    /// <param name="can">Permission check.</param>
    /// <param name="memberId">The member.</param>
    public MemberActivityScreen(Func<IComplianceSocketClient?> client, Func<string, bool> can, Guid memberId)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(can);
        _client = client;
        _can = can;
        _memberId = memberId;
    }

    /// <summary>Gets a value indicating whether the caller may read the audit log.</summary>
    public bool CanView => _can(AdminPermissions.AuditRead);

    /// <summary>Gets the entries, newest first.</summary>
    public IReadOnlyList<AuditRow> Rows { get; private set; } = [];

    /// <summary>Gets a value indicating whether the entries are loading.</summary>
    public bool IsLoading { get; private set; }

    /// <summary>Gets the localization key of the last error, or null.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>
    /// Loads the entries: one request for what the member did and one for what was done to them, because the server's two
    /// filters narrow each other. When one fails the other's entries are still shown, with the error.
    /// </summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        IComplianceSocketClient? client = _client();
        if (client is null || !this.CanView)
        {
            return;
        }

        await _loads.RunAsync(
            v => this.IsLoading = v,
            k => this.ErrorKey = k,
            async ticket =>
            {
                Dictionary<Guid, AuditEntrySnapshot> found = [];
                string? error = null;
                foreach (AuditLogFilter filter in (AuditLogFilter[])
                [
                    new() { ActorMemberId = _memberId, Limit = MaxRows },
                    new() { TargetMemberId = _memberId, Limit = MaxRows },
                ])
                {
                    try
                    {
                        (OpStatus status, IReadOnlyList<AuditEntrySnapshot> entries, bool _) = await client
                            .ListAuditLogAsync(filter, ct).ConfigureAwait(false);
                        if (status != OpStatus.Ok)
                        {
                            error = ScreenErrors.ForStatus(status);
                            continue;
                        }

                        foreach (AuditEntrySnapshot entry in entries)
                        {
                            found[entry.Id] = entry;
                        }
                    }
                    catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
                    {
                        error = ScreenErrors.ForException(ex);
                    }
                }

                if (!_loads.IsCurrent(ticket))
                {
                    return;
                }

                this.ErrorKey = error;
                if (error is null || found.Count > 0)
                {
                    this.Rows =
                    [
                        .. found.Values
                            .OrderByDescending(static e => e.CreatedAtUnixMs)
                            .ThenByDescending(static e => e.Id)
                            .Take(MaxRows)
                            .Select(static e => new AuditRow(e)),
                    ];
                }
            },
            ct).ConfigureAwait(false);
    }
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Application.Access;
using Nx.Application.Identity;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Customers;

namespace Nx.Application.Omnichannel.Customers;

// Import and export of the list. Neither a line nor a row of them is ever logged or audited.
public sealed partial class CustomerBookService
{
    // The one export each member has open. The filters and the place are kept here, so that no page can be asked for that the
    // audit entry of the start does not cover.
    private readonly ConcurrentDictionary<(Guid Organization, Guid Member), Export> _exports = new();

    /// <inheritdoc />
    public async Task<CustomerImportResult> ImportAsync(RequestContext context, IReadOnlyList<CustomerImportLine> lines, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(lines);

        OpStatus gate = await CallerAccess.RequireActivePermissionAsync(_members, context, Permissions.OmnichannelConversationAssign, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new CustomerImportResult(gate, []);
        }

        CustomerImportOutcome[] outcomes = new CustomerImportOutcome[lines.Count];
        List<NewCustomer> customers = [];
        List<int> places = [];
        HashSet<Guid> ids = [];
        for (int i = 0; i < lines.Count; i++)
        {
            CustomerImportLine line = lines[i];
            if (line.Id != Guid.Empty
                && ids.Add(line.Id)
                && this.ReadNewCustomer(line.Id, context, line.DisplayName, line.PhoneNumber, line.Details) is { } customer)
            {
                customers.Add(customer);
                places.Add(i);
            }
            else
            {
                outcomes[i] = CustomerImportOutcome.Invalid;
            }
        }

        if (customers.Count > 0)
        {
            DateTimeOffset now = _time.GetUtcNow();
            IReadOnlyList<CustomerImportOutcome> written = await _book
                .ImportAsync(
                    context.OrganizationId,
                    customers,
                    added => AuditLogEntry.Create(
                        context.OrganizationId,
                        context.MemberId,
                        AuditAction.CustomersImported,
                        now,
                        detailJson: AuditDetail.CustomersImported(added)),
                    ct)
                .ConfigureAwait(false);
            for (int i = 0; i < written.Count; i++)
            {
                outcomes[places[i]] = written[i];
            }
        }

        return new CustomerImportResult(OpStatus.Ok, outcomes);
    }

    /// <inheritdoc />
    public async Task<CustomerExportResult> ExportAsync(RequestContext context, Guid exportId, CustomerBookRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        OpStatus gate = await CallerAccess.RequireActivePermissionAsync(_members, context, Permissions.ComplianceExport, ct).ConfigureAwait(false);
        if (gate == OpStatus.Ok && !context.Permissions.HasPermission(Permissions.OmnichannelConversationAssign))
        {
            gate = OpStatus.Forbidden;
        }

        if (gate != OpStatus.Ok)
        {
            return Refused(gate);
        }

        (Guid, Guid) key = (context.OrganizationId.Value, context.MemberId.Value);
        CustomerBookScope scope = new(context.MemberId.Value, SeesEveryContact: true);
        if (exportId != Guid.Empty)
        {
            return _exports.TryGetValue(key, out Export? open) && open.Id == exportId && open.Until > _time.GetUtcNow()
                ? await this.NextPageAsync(context, key, scope, open, total: 0, ct).ConfigureAwait(false)
                : Refused(OpStatus.NotFound);
        }

        if (!TryReadQuery(request, out CustomerBookQuery? query))
        {
            return Refused(OpStatus.Invalid);
        }

        CustomerBookCount count = await _book
            .CountAsync(context.OrganizationId, scope, query, CustomerBookRules.ExportCap, ct)
            .ConfigureAwait(false);
        if (count.IsMore)
        {
            _ = _exports.TryRemove(key, out _);
            return new CustomerExportResult(OpStatus.Ok, Guid.Empty, [], false, 0, TooMany: true);
        }

        // Before the first number leaves the server; if it cannot be written, none does.
        await _audit
            .AppendAsync(
                context.OrganizationId,
                AuditLogEntry.Create(
                    context.OrganizationId,
                    context.MemberId,
                    AuditAction.CustomerListExported,
                    _time.GetUtcNow(),
                    detailJson: AuditDetail.CustomerListExported(count.Total, FilterKinds(query))),
                ct)
            .ConfigureAwait(false);

        Export started = new(Guid.CreateVersion7(), query, null, 0, _time.GetUtcNow() + CustomerBookRules.ExportIdle);
        _exports[key] = started;
        return await this.NextPageAsync(context, key, scope, started, count.Total, ct).ConfigureAwait(false);
    }

    private static CustomerExportResult Refused(OpStatus status) => new(status, Guid.Empty, [], false, 0, false);

    private static List<string> FilterKinds(CustomerBookQuery query)
    {
        (bool Set, string Kind)[] filters =
        [
            (query.Text.Length > 0, "text"),
            (query.StageId != Guid.Empty, "stage"),
            (query.TagIds.Count > 0, "tags"),
            (query.AssigneeMemberId != Guid.Empty, "assignee"),
            (query.Unassigned, "unassigned"),
            (query.Phone != InboxPhoneFilter.Any, "phone"),
            (query.ChannelAccountIds.Count > 0, "channelAccounts"),
            (query.Bought != CustomerBoughtFilter.Any, "bought"),
            (query.AddedFrom is not null || query.AddedTo is not null, "added"),
        ];
        return [.. filters.Where(static f => f.Set).Select(static f => f.Kind)];
    }

    private async Task<CustomerExportResult> NextPageAsync(
        RequestContext context,
        (Guid, Guid) key,
        CustomerBookScope scope,
        Export export,
        int total,
        CancellationToken ct)
    {
        // The count may have grown since the start; no export reads more than the most one holds.
        int limit = Math.Min(CustomerBookRules.ExportPageSize, CustomerBookRules.ExportCap - export.Served);
        CustomerBookPage page = await _book
            .ListAsync(context.OrganizationId, scope, export.Query, export.After, limit, ct: ct)
            .ConfigureAwait(false);
        IReadOnlyDictionary<Guid, string> phones = await _book
            .ReadPhonesAsync(context.OrganizationId, [.. page.Customers.Select(static c => c.ContactId)], ct)
            .ConfigureAwait(false);

        int served = export.Served + page.Customers.Count;
        bool more = page.HasMore && page.Customers.Count > 0 && served < CustomerBookRules.ExportCap;
        if (more)
        {
            CustomerBookCursor after = new(page.Customers[^1].ContactId, page.NextPosition, page.NextName);
            Export next = export with { After = after, Served = served, Until = _time.GetUtcNow() + CustomerBookRules.ExportIdle };
            _ = _exports.TryUpdate(key, next, export);
        }
        else
        {
            _ = _exports.TryRemove(new KeyValuePair<(Guid, Guid), Export>(key, export));
        }

        CustomerExportRow[] rows = [.. page.Customers.Select(c => new CustomerExportRow(c, phones.GetValueOrDefault(c.ContactId, string.Empty)))];
        return new CustomerExportResult(OpStatus.Ok, export.Id, rows, more, total, false);
    }

    private sealed record Export(Guid Id, CustomerBookQuery Query, CustomerBookCursor? After, int Served, DateTimeOffset Until);
}

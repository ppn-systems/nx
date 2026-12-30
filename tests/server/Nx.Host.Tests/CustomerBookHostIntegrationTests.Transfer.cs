// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Nalix.SDK.Options;
using Npgsql;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Host.Composition;
using Nx.Host.Configuration;
using Nx.Socket.Connection;
using Nx.Socket.Omnichannel;
using Xunit;

namespace Nx.Host.Tests;

public sealed partial class CustomerBookHostIntegrationTests
{
    [Fact]
    public async Task ImportAndExport_GoThroughTheHost_WithTheirNodes_TheirBounds_AndTheirAuditEntries()
    {
        using CancellationTokenSource stop = new(TimeSpan.FromMinutes(3));
        ushort port = FreeTcpPort();
        HostOptions options = new()
        {
            EnvironmentName = "Development",
            WebSocketHost = "127.0.0.1",
            WebSocketPort = port,
            WebSocketPath = "/ws/",
            CertificatePath = Path.Combine(_tempDir, "host.cert"),
            PostgresConnectionString = _postgres.GetConnectionString(),
        };
        await using HostRuntime unused = Startup.BuildHost(options, NullLogger.Instance);
        Task host = PostgresHost.RunAsync(options, NullLoggerFactory.Instance, NullLogger.Instance, stop);
        try
        {
            Uri uri = new($"ws://127.0.0.1:{port}/ws/");
            SocketSession admin = await ConnectAsync(uri, host, stop.Token).ConfigureAwait(true);
            SocketSession agent = await ConnectAsync(uri, host, stop.Token).ConfigureAwait(true);
            await using (admin.ConfigureAwait(true))
            await using (agent.ConfigureAwait(true))
            {
                _ = await this.SeedAsync().ConfigureAwait(true);
                await SignInAsync(admin, "admin@care.vn").ConfigureAwait(true);
                await SignInAsync(agent, "agent@care.vn").ConfigureAwait(true);
                CustomerImportDraft[] lines =
                [
                    Draft("Sentinel Tên", "0987 654 321"),
                    Draft("Trùng số", "0987654321"),
                    Draft(" ", string.Empty),
                    Draft("Không số", string.Empty),
                ];

                // An agent has neither the assign nor the compliance export node.
                Assert.Equal(OpStatus.Forbidden, (await agent.CustomerBook.ImportAsync(lines).ConfigureAwait(true)).Status);
                Assert.Equal(OpStatus.Forbidden, (await agent.CustomerBook.ExportAsync(Guid.Empty, new CustomerBookFilter()).ConfigureAwait(true)).Status);

                CustomerImportResponse imported = await admin.CustomerBook.ImportAsync(lines).ConfigureAwait(true);
                CustomerImportResponse again = await admin.CustomerBook.ImportAsync(lines).ConfigureAwait(true);

                Assert.Equal(OpStatus.Ok, imported.Status);
                Assert.Equal(
                    [CustomerImportOutcome.Added, CustomerImportOutcome.NumberInUse, CustomerImportOutcome.Invalid, CustomerImportOutcome.Added],
                    imported.Lines);
                Assert.Equal(imported.Lines, again.Lines);

                // Out of bounds, as a packet, before any handler.
                _ = await Assert.ThrowsAsync<RequestRejectedException>(() => admin.CustomerBook.ImportAsync([.. Enumerable.Range(0, 51).Select(static _ => Draft("K", string.Empty))])).ConfigureAwait(true);
                _ = await Assert.ThrowsAsync<RequestRejectedException>(() => admin.CustomerBook.ImportAsync([Draft(new string('a', 165), string.Empty)])).ConfigureAwait(true);
                _ = await Assert.ThrowsAsync<RequestRejectedException>(() => admin.CustomerBook.ExportAsync(Guid.Empty, new CustomerBookFilter(new string('a', 165)))).ConfigureAwait(true);

                // One more than an export holds.
                await this.ExecAsync(
                    $"""
                    INSERT INTO omni_contact (organization_id, id, display_name, created_at)
                    SELECT o.id, gen_random_uuid(), 'Nhiều', now() - interval '1 day' FROM organization AS o, generate_series(1, 9995) WHERE o.slug = '{Slug}'
                    """).ConfigureAwait(true);
                CustomerExportPage tooMany = await admin.CustomerBook.ExportAsync(Guid.Empty, new CustomerBookFilter()).ConfigureAwait(true);
                Assert.Equal((OpStatus.Ok, true, 0, false), (tooMany.Status, tooMany.TooMany, tooMany.Customers.Count, tooMany.HasMore));

                await this.ExecAsync("DELETE FROM omni_contact WHERE ctid IN (SELECT ctid FROM omni_contact WHERE display_name = 'Nhiều' LIMIT 9850)").ConfigureAwait(true);
                CustomerBookFilter everyone = new(Order: CustomerBookOrder.Added);
                CustomerExportPage first = await admin.CustomerBook.ExportAsync(Guid.Empty, everyone).ConfigureAwait(true);
                CustomerExportPage second = await admin.CustomerBook.ExportAsync(first.ExportId, new CustomerBookFilter("không ai")).ConfigureAwait(true);
                CustomerExportPage gone = await admin.CustomerBook.ExportAsync(first.ExportId, everyone).ConfigureAwait(true);

                Assert.Equal((OpStatus.Ok, false, 151, 100, true), (first.Status, first.TooMany, first.Total, first.Customers.Count, first.HasMore));
                Assert.Equal((OpStatus.Ok, 51, false), (second.Status, second.Customers.Count, second.HasMore));
                Assert.Equal(OpStatus.NotFound, gone.Status);
                CustomerExportEntry[] all = [.. first.Customers, .. second.Customers];
                Assert.Equal(151, all.Select(static c => c.ContactId).Distinct().Count());
                Assert.Equal("0987654321", Assert.Single(all, static c => c.DisplayName == "Sentinel Tên").PhoneNumber);

                // One entry for the import that added, one for the export that read; neither holds a name or a number.
                Assert.Equal(
                    "79:{\"count\": 2};78:{\"count\": 151, \"filters\": []}",
                    await this.AuditAsync().ConfigureAwait(true));
            }
        }
        finally
        {
            await stop.CancelAsync().ConfigureAwait(true);
            try
            {
                await host.ConfigureAwait(true);
            }
            catch (OperationCanceledException)
            {
                // Stopping is how this test ends the host.
            }
        }
    }

    private static CustomerImportDraft Draft(string name, string phone) => new(Guid.CreateVersion7(), new NewCustomerDraft(name, phone));

    private async Task<string?> AuditAsync()
    {
        using NpgsqlCommand command = _dataSource!.CreateCommand(
            $"SELECT string_agg(action || ':' || detail_json::text, ';' ORDER BY created_at) FROM audit_log WHERE action IN ({(int)AuditAction.CustomersImported}, {(int)AuditAction.CustomerListExported})");
        return await command.ExecuteScalarAsync().ConfigureAwait(false) as string;
    }
}

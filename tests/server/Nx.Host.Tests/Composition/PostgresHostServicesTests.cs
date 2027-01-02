// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Nx.Application.Identity.Sessions;
using Nx.Host.Composition;
using Nx.Host.Configuration;
using Nx.Host.Tests.Fixtures;
using Xunit;

namespace Nx.Host.Tests.Composition;

/// <summary>
/// A service the PostgreSQL host forgets leaves its packets without an answer. The services are composed here as
/// <c>PostgresHost</c> composes them, over a data source that never connects, and none of them may be missing.
/// </summary>
[Collection("NxHostWebSocket")]
public sealed class PostgresHostServicesTests
{
    [Fact]
    public async Task EveryMemberOfHostServices_IsComposedByThePostgresHost()
    {
        string directory = Path.Combine(Path.GetTempPath(), "nx-host-services-tests-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(directory);
        HostOptions options = new()
        {
            EnvironmentName = "Development",
            CertificatePath = Path.Combine(directory, "host.cert"),
        };
        NpgsqlDataSource dataSource = NpgsqlDataSource.Create("Host=127.0.0.1;Port=1;Username=nobody;Database=none");
        using HttpClient sidecar = new();
        try
        {
            PostgresStores stores = PostgresStores.Create(dataSource);
            StorageServices storage = StorageComposition.Create(options, stores, sidecar, NullLogger.Instance);

            HostRuntime runtime = TestHost.Build(
                options,
                NullLogger.Instance,
                realtime => PostgresHost.ComposeServices(
                    realtime,
                    options,
                    stores,
                    storage,
                    pageTokens: null,
                    proxyProtector: null,
                    staffProtector: null,
                    serverCountry: string.Empty,
                    new ConnectionAuthThrottle(),
                    options.DataSubjects.ToSettings(),
                    NullLoggerFactory.Instance,
                    NullLogger.Instance));
            await using (runtime.ConfigureAwait(true))
            {
                string[] missing = [.. typeof(HostServices).GetProperties()
                    .Where(member => member.GetValue(runtime.Services) is null)
                    .Select(member => member.Name)];

                Assert.True(
                    missing.Length == 0,
                    "The PostgreSQL host does not compose: " + string.Join(", ", missing)
                        + ". Build each in the composition file of its area under server/Nx.Host/Composition.");
            }
        }
        finally
        {
            await dataSource.DisposeAsync().ConfigureAwait(true);
            Directory.Delete(directory, recursive: true);
        }
    }
}

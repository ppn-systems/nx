// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Nx.Abstractions.Persistence.Push;
using Nx.Domain.Identifiers;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Structural guard: batched push-device invalidation by session is one organization-scoped statement.</summary>
public sealed class PushDeviceBatchInvalidationStructureTests
{
    [Fact]
    public void Port_HasBatchedSessionInvalidation()
    {
        MethodInfo? method = typeof(IPushDeviceRegistry).GetMethod("InvalidateDevicesForSessionsAsync");

        Assert.NotNull(method);
        Assert.Equal(typeof(IReadOnlyCollection<DeviceSessionId>), method.GetParameters()[1].ParameterType);
    }

    [Fact]
    public void PushSql_BatchStatement_IsOrganizationScopedAndSingleStatement()
    {
        string text = Read("server/Nx.Infrastructure/Persistence/Push/PushSql.cs");
        const string declaration = "const string InvalidateDevicesForSessions =";
        int start = text.IndexOf(declaration, StringComparison.Ordinal);
        Assert.True(start >= 0, "PushSql.InvalidateDevicesForSessions is missing.");
        int end = text.IndexOf("\"\"\";", start, StringComparison.Ordinal);
        Assert.True(end > start);
        string statement = text[start..end];

        Assert.Contains("organization_id = $1", statement, StringComparison.Ordinal);
        Assert.Contains("device_session_id = ANY($2::uuid[])", statement, StringComparison.Ordinal);
        Assert.Equal(1, Count(statement, ";"));
    }

    [Fact]
    public void Store_BatchMethod_UsesOneStatementNoLoop()
    {
        string text = Read("server/Nx.Infrastructure/Persistence/Push/PostgresPushDeliveryStore.cs");
        int start = text.IndexOf("InvalidateDevicesForSessionsAsync(", StringComparison.Ordinal);
        Assert.True(start >= 0, "Store method is missing.");
        int end = text.IndexOf("/// <inheritdoc />", start, StringComparison.Ordinal);
        Assert.True(end > start);
        string body = text[start..end];

        Assert.Equal(1, Count(body, "PushSql.InvalidateDevicesForSessions,"));
        Assert.DoesNotContain("foreach", body, StringComparison.Ordinal);
        Assert.DoesNotContain("for (", body, StringComparison.Ordinal);
        Assert.DoesNotContain("while (", body, StringComparison.Ordinal);
        Assert.DoesNotContain("PushSql.InvalidateDevicesForSession,", body, StringComparison.Ordinal);
    }

    private static int Count(string text, string needle)
    {
        int count = 0;
        int index = 0;
        while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }

        return count;
    }

    private static string Read(string relative)
        => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative.Replace('/', Path.DirectorySeparatorChar)));
}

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

/// <summary>Structural guard: a password change invalidates the revoked sessions' push devices in one batched registry call.</summary>
public sealed class PushDeviceBatchInvalidationStructureTests
{
    private const string BatchCall = "InvalidateDevicesForSessionsAsync(";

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

    [Fact]
    public void MemberAccountService_DoesNotInvalidatePushDevicesPerSession()
    {
        string text = Read("server/Nx.Application/Identity/MemberAccountService.cs");

        Assert.DoesNotContain("InvalidateDevicesForSessionAsync(", text, StringComparison.Ordinal);
        Assert.Equal(1, Count(text, BatchCall));
    }

    [Fact]
    public void MemberAccountService_BatchPushCall_IsOutsideEveryLoop()
    {
        string text = Read("server/Nx.Application/Identity/MemberAccountService.cs");
        int methodStart = text.IndexOf("ChangeOwnPasswordAsync(", StringComparison.Ordinal);
        Assert.True(methodStart >= 0);
        int call = text.IndexOf(BatchCall, methodStart, StringComparison.Ordinal);
        Assert.True(call > methodStart, "Batch call is missing from ChangeOwnPasswordAsync.");
        int firstLoop = text.IndexOf("for (", methodStart, StringComparison.Ordinal);

        Assert.True(firstLoop < 0 || call < firstLoop, "The batch call must precede every loop in ChangeOwnPasswordAsync.");
        Assert.DoesNotContain("foreach (", text[methodStart..call], StringComparison.Ordinal);
    }

    [Fact]
    public void Registry_DoublesImplementTheBatchMethod()
    {
        Assert.Contains("InvalidateDevicesForSessionsAsync", Read("tests/server/Nx.Server.TestDoubles/InMemoryPushDeviceRegistry.cs"), StringComparison.Ordinal);
        Assert.Contains("InvalidateDevicesForSessionsAsync", Read("tests/server/Nx.Application.Tests/SessionResumeCharacterizationTests.cs"), StringComparison.Ordinal);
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

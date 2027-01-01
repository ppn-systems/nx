// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.Sessions;
using Nx.UI.Core.Storage.Abstractions;
using Nx.UI.Core.Workspace.Abstractions;
using Xunit;

namespace Nx.UI.Tests.Fixtures.Disk;

/// <summary>The server's half of the local data key, for tests over the real gateway and key files.</summary>
internal static class LocalDataKey
{
    /// <summary>The value the doubled server gives every account.</summary>
    public static byte[] Share => [.. Enumerable.Range(1, 32).Select(static i => (byte)i)];

    /// <summary>An answer as the socket client gives it; its constructor is internal to the socket library.</summary>
    public static LocalDataKeyShareOutcome Outcome(LocalDataKeyShareResult result, OpStatus status, byte[] value)
        => (LocalDataKeyShareOutcome)typeof(LocalDataKeyShareOutcome)
            .GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic)
            .Single()
            .Invoke([result, status, value]);

    /// <summary>The server answers with <see cref="Share"/>.</summary>
    public static void Answers(IDeviceSessionSocketClient sessions, byte[]? share = null)
        => _ = sessions.GetLocalDataKeyShareAsync(Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(Outcome(LocalDataKeyShareResult.Received, OpStatus.Ok, [.. share ?? Share])));

    /// <summary>Waits until the session opened its store.</summary>
    public static async Task OpenAsync(IWorkspaceSession session)
    {
        using CancellationTokenSource limit = new(TimeSpan.FromSeconds(30));
        Assert.True(await ((ILocalDataWorkspaceSession)session).OpenLocalDataAsync(limit.Token).ConfigureAwait(true));
    }
}

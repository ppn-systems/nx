// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Socket.Sessions;
using Nx.Socket.Sessions.Abstractions;
using Nx.UI.Core.SignIn.Abstractions;
using Nx.UI.Core.Workspace.Abstractions;

namespace Nx.UI.Tests.Fixtures.Disk;

internal static class StoredAccounts
{
    private const string OnlyAccount = "stored-account";

    // A gateway substitute that holds one stored account, restored by the given call.
    public static void HasOneStoredAccount(this ISessionRestoreGateway gateway, Func<Task<IWorkspaceSession?>> restore)
    {
        _ = gateway.ListStoredAccountsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<string>>([OnlyAccount]));
        _ = gateway.RestoreAccountAsync(OnlyAccount, Arg.Any<CancellationToken>()).Returns(_ => AsRestore(restore()));
    }

    // As the real gateway answers: a session, or nothing stored.
    public static async Task<AccountRestore> AsRestore(Task<IWorkspaceSession?> restore)
        => await restore.ConfigureAwait(false) is { } session
            ? new AccountRestore(AccountRestoreStatus.Restored, session)
            : new AccountRestore(AccountRestoreStatus.NoStoredSignIn);

    // What the start restores first when no account is remembered as shown.
    public static async Task<IWorkspaceSession?> RestoreLastSessionAsync(this ISessionRestoreGateway gateway)
    {
        IReadOnlyList<string> accounts = await gateway.ListStoredAccountsAsync().ConfigureAwait(false);
        return accounts.Count > 0 ? (await gateway.RestoreAccountAsync(accounts[0]).ConfigureAwait(false)).Session : null;
    }

    public static async ValueTask<SessionVaultEntry?> ReadMostRecentAsync(this ISessionTokenVault vault)
    {
        IReadOnlyList<SessionVaultEntry> entries = await vault.ReadAllAsync().ConfigureAwait(false);
        return entries.Count > 0 ? entries[0] : null;
    }
}

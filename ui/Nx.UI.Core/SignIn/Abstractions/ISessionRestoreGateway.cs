// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Workspace.Abstractions;

namespace Nx.UI.Core.SignIn.Abstractions;

/// <summary>What came of restoring one stored account.</summary>
public enum AccountRestoreStatus
{
    /// <summary>There is a session.</summary>
    Restored,

    /// <summary>The stored sign-ins were read and hold none that can be resumed for the account.</summary>
    NoStoredSignIn,

    /// <summary>Something that can pass: nothing is known about the stored sign-in, and it is to be tried again.</summary>
    Fault,
}

/// <summary>The outcome of restoring one stored account.</summary>
/// <param name="Status">What came of it.</param>
/// <param name="Session">The session, with <see cref="AccountRestoreStatus.Restored"/>.</param>
/// <param name="Account">With <see cref="AccountRestoreStatus.Fault"/>, the account as far as it is known.</param>
public sealed record AccountRestore(AccountRestoreStatus Status, IWorkspaceSession? Session = null, ServerAccountDescriptor? Account = null);

/// <summary>Optional capability of an <see cref="IServerConnectionGateway"/> that can restore stored accounts.</summary>
public interface ISessionRestoreGateway
{
    /// <summary>The scope keys of the stored accounts, the most recently used first.</summary>
    Task<IReadOnlyList<string>> ListStoredAccountsAsync(CancellationToken ct = default);

    /// <summary>
    /// Restores the session of the stored account <paramref name="scopeKey"/> without waiting for the network. An account
    /// that already has a session is a <see cref="AccountRestoreStatus.Fault"/>: it can be had later.
    /// </summary>
    Task<AccountRestore> RestoreAccountAsync(string scopeKey, CancellationToken ct = default);

    /// <summary>
    /// Removes the stored sign-in of <paramref name="scopeKey"/> from the device, first of all, and then returns a session
    /// of it that is good only for signing out: it stores nothing and opens no data.
    /// </summary>
    Task<AccountRestore> TakeStoredAccountAsync(string scopeKey, CancellationToken ct = default);

    /// <summary>How long to wait before restoring again after the given number of faults, as a reconnect waits.</summary>
    TimeSpan PauseBeforeRetry(int attempt);

    /// <summary>
    /// The session of the most recently used stored account of <paramref name="organizationId"/>, restored without waiting
    /// for the network, or <see langword="null"/> when it cannot be restored or already has a session.
    /// </summary>
    Task<IWorkspaceSession?> RestoreSessionAsync(Guid organizationId, CancellationToken ct = default);
}

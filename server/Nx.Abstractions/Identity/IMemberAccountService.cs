// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;

namespace Nx.Abstractions.Identity;

/// <summary>
/// Segregated application service managing member provisioning and password self-service.
/// </summary>
public interface IMemberAccountService
{
    /// <summary>Pre-provisions a member account inside the caller's organization.</summary>
    Task<ProvisionMemberOutcome> ProvisionMemberAsync(
        RequestContext context,
        ProvisionMemberCommand command,
        CancellationToken ct = default);

    /// <summary>Changes the authenticated caller's own password.</summary>
    Task<OpStatus> ChangeOwnPasswordAsync(
        RequestContext context,
        ChangeOwnPasswordCommand command,
        CancellationToken ct = default);
}

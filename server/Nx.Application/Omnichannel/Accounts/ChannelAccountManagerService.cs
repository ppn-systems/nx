// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel.Accounts;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Application.Chat;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;

namespace Nx.Application.Omnichannel.Accounts;

/// <summary>
/// Appoints the single manager of a channel account. The appointment grants no permission node: it is a per-account
/// exception evaluated by <c>ConversationAssignmentService</c>. The organization always comes from the <see cref="RequestContext"/>.
/// </summary>
public sealed class ChannelAccountManagerService : IChannelAccountManagerService
{
    private readonly IChannelAccountStore _accounts;
    private readonly IMemberDirectoryReader _members;
    private readonly CallerAccessGuard _guard;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    /// <summary>Initializes a new <see cref="ChannelAccountManagerService"/>.</summary>
    public ChannelAccountManagerService(
        IChannelAccountStore accounts,
        IMemberDirectoryReader members,
        CallerAccessGuard guard,
        TimeProvider time,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);

        _accounts = accounts;
        _members = members;
        _guard = guard;
        _time = time;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<OpStatus> SetChannelAccountManagerAsync(
        RequestContext context,
        Guid channelAccountId,
        Guid managerMemberId,
        CancellationToken ct = default)
    {
        OpStatus gate = await _guard.RequirePermissionAsync(context, Permissions.OmnichannelChannelAccountManage, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return gate;
        }

        if (channelAccountId == Guid.Empty)
        {
            return OpStatus.Invalid;
        }

        ChannelAccountRecord? account = await _accounts
            .GetChannelAccountAsync(context.OrganizationId, channelAccountId, ct)
            .ConfigureAwait(false);
        if (account is null)
        {
            return OpStatus.NotFound;
        }

        MemberId? manager = null;
        if (managerMemberId != Guid.Empty)
        {
            manager = new MemberId(managerMemberId);
            (OpStatus validation, List<MemberId> _) = await OrganizationMemberValidator
                .ValidateTargetMembersAsync(_members, context.OrganizationId, [manager.Value], true, ct)
                .ConfigureAwait(false);
            if (validation != OpStatus.Ok)
            {
                return validation == OpStatus.Forbidden ? OpStatus.Invalid : validation;
            }
        }

        ChannelAccountManagerChange change = await _accounts
            .SetChannelAccountManagerAsync(context.OrganizationId, channelAccountId, manager, context.MemberId, _time.GetUtcNow(), ct)
            .ConfigureAwait(false);
        if (change == ChannelAccountManagerChange.NotFound)
        {
            return OpStatus.NotFound;
        }

        if (change == ChannelAccountManagerChange.Applied)
        {
            _logger.ChannelAccountManagerChanged(context.OrganizationId.Value, context.MemberId.Value, channelAccountId, managerMemberId);
        }

        return OpStatus.Ok;
    }
}

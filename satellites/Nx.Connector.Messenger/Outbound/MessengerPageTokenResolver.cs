// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Connector.Messenger.Internal;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Messaging;

namespace Nx.Connector.Messenger.Outbound;

/// <summary>Result of a Page token lookup; <see cref="ToString"/> never prints the token.</summary>
internal readonly record struct PageTokenLookup(string? Token, string? FailureReason)
{
    public override string ToString() => this.Token is null ? $"PageTokenLookup(failure={this.FailureReason})" : "PageTokenLookup(token=present)";
}

/// <summary>
/// Resolves the Page access token of one account: the encrypted database token is the only source. Missing material is
/// <c>page_token_missing</c>; unreadable material (wrong key, tampered blob, key unset) is <c>page_token_unreadable</c>.
/// </summary>
internal sealed class MessengerPageTokenResolver
{
    private readonly IChannelAccountStore _accounts;
    private readonly IPageTokenProtector? _protector;
    private readonly ILogger _logger;

    public MessengerPageTokenResolver(IChannelAccountStore accounts, IPageTokenProtector? protector, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(logger);
        _accounts = accounts;
        _protector = protector;
        _logger = logger;
    }

    public async Task<PageTokenLookup> ResolveAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct)
    {
        if (_protector is null)
        {
            return new PageTokenLookup(null, OutboundFailureCodes.PageTokenUnreadable);
        }

        byte[]? blob = await _accounts.GetSessionMaterialAsync(organizationId, channelAccountId, ct).ConfigureAwait(false);
        if (blob is not { Length: > 0 })
        {
            return new PageTokenLookup(null, OutboundFailureCodes.PageTokenMissing);
        }

        if (_protector.TryUnprotect(organizationId, channelAccountId, blob, out string? stored) && !string.IsNullOrEmpty(stored))
        {
            return new PageTokenLookup(stored, null);
        }

        _logger.PageTokenUnreadable(channelAccountId);
        return new PageTokenLookup(null, OutboundFailureCodes.PageTokenUnreadable);
    }
}

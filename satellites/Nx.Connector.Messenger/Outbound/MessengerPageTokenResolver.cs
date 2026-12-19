// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Messenger.Configuration;
using Nx.Connector.Messenger.Internal;
using Nx.Domain.Identifiers;

namespace Nx.Connector.Messenger.Outbound;

/// <summary>Result of a Page token lookup; <see cref="ToString"/> never prints the token.</summary>
internal readonly record struct PageTokenLookup(string? Token, string? FailureReason)
{
    public override string ToString() => this.Token is null ? $"PageTokenLookup(failure={this.FailureReason})" : "PageTokenLookup(token=present)";
}

/// <summary>
/// Resolves the Page access token of one account: the encrypted database token first, the environment variables only when
/// the account has no stored material. Unreadable material never falls back to a possibly stale environment token.
/// </summary>
internal sealed class MessengerPageTokenResolver
{
    private readonly IChannelAccountStore _accounts;
    private readonly MessengerConnectorOptions _options;
    private readonly IPageTokenProtector? _protector;
    private readonly ILogger _logger;

    public MessengerPageTokenResolver(IChannelAccountStore accounts, MessengerConnectorOptions options, IPageTokenProtector? protector, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        _accounts = accounts;
        _options = options;
        _protector = protector;
        _logger = logger;
    }

    public async Task<PageTokenLookup> ResolveAsync(OrganizationId organizationId, Guid channelAccountId, string pageId, CancellationToken ct)
    {
        if (_protector is not null)
        {
            byte[]? blob = await _accounts.GetSessionMaterialAsync(organizationId, channelAccountId, ct).ConfigureAwait(false);
            if (blob is { Length: > 0 })
            {
                if (_protector.TryUnprotect(organizationId, channelAccountId, blob, out string? stored) && !string.IsNullOrEmpty(stored))
                {
                    return new PageTokenLookup(stored, null);
                }

                _logger.PageTokenUnreadable(channelAccountId);
                return new PageTokenLookup(null, "page_token_unreadable");
            }
        }

        string? env = _options.PageAccessToken(pageId);
        return env is null ? new PageTokenLookup(null, "page_token_missing") : new PageTokenLookup(env, null);
    }
}

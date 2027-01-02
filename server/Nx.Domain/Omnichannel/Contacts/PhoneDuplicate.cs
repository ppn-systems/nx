// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel;

namespace Nx.Domain.Omnichannel.Contacts;

/// <summary>
/// Another contact with the same phone number, and the newest conversation of it that the caller may see. A contact
/// with no conversation has <see cref="Guid.Empty"/> for the conversation and its account, and no channel.
/// </summary>
public sealed record PhoneDuplicate(Guid ContactId, string DisplayName, Guid ConversationId, Guid ChannelAccountId, ChannelKind ChannelKind);

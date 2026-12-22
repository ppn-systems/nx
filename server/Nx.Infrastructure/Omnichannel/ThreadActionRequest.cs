// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Omnichannel.Conversations;

namespace Nx.Infrastructure.Omnichannel;

/// <summary>
/// Request carried in the <c>result</c> column of an ephemeral connector command (typing, seen). Provider identifiers only;
/// never message text.
/// </summary>
/// <param name="ThreadId">Provider thread (the customer uid of a direct thread).</param>
/// <param name="MsgId">For seen: provider id of the latest inbound message; empty for typing. For recall: provider id of the target message.</param>
/// <param name="CliMsgId">For recall: provider client id of the target message.</param>
/// <param name="Kind">Conversation kind; absent in payloads written before prompt 320, which only ever addressed direct threads, so a missing value means <see cref="ChannelConversationKind.Direct"/>.</param>
public sealed record ThreadActionRequest(string ThreadId, string? MsgId = null, string? CliMsgId = null, ChannelConversationKind Kind = ChannelConversationKind.Direct);

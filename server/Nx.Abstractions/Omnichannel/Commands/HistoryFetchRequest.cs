// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Omnichannel.Conversations;

namespace Nx.Abstractions.Omnichannel.Commands;

/// <summary>
/// Request JSON of a <c>LoadOlderHistory</c> connector command: ids and a timestamp only, never message text. Written by the server and
/// parsed by the connector; the connector replaces it with a <see cref="ConnectorCommandResultPayload"/> when it finishes.
/// </summary>
/// <param name="ThreadId">Provider thread (group) identifier.</param>
/// <param name="Kind">Conversation kind.</param>
/// <param name="BeforeMsgId">Provider message id of the lowest stored provider row (the pivot).</param>
/// <param name="BeforeTsMs">Provider timestamp of that row in Unix milliseconds.</param>
public sealed record HistoryFetchRequest(string ThreadId, ChannelConversationKind Kind, string BeforeMsgId, long BeforeTsMs);

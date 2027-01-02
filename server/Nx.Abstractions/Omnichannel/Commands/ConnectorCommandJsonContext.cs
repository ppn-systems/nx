// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Text.Json.Serialization;

namespace Nx.Abstractions.Omnichannel.Commands;

/// <summary>
/// Source-generated JSON of the requests and results of <c>omni_connector_command</c>, written by one process and read by
/// another. A number or a <see langword="false"/> is written: only what is not set is left out.
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(BeginLoginRequest))]
[JsonSerializable(typeof(EgressProxyCommandRequest))]
[JsonSerializable(typeof(ThreadActionRequest))]
[JsonSerializable(typeof(HistoryFetchRequest))]
[JsonSerializable(typeof(PollReadRequest))]
[JsonSerializable(typeof(PollChoiceRequest))]
[JsonSerializable(typeof(PollCreateRequest))]
[JsonSerializable(typeof(FriendCommandRequest))]
[JsonSerializable(typeof(ChannelAccountCommandRequest))]
[JsonSerializable(typeof(ChannelWorkspaceCommandRequest))]
[JsonSerializable(typeof(ChannelOperationItemPayload))]
[JsonSerializable(typeof(ChannelOperationCommandResult))]
[JsonSerializable(typeof(ConnectorCommandResultPayload))]
[JsonSerializable(typeof(FriendCommandResultPayload))]
public sealed partial class ConnectorCommandJsonContext : JsonSerializerContext
{
}

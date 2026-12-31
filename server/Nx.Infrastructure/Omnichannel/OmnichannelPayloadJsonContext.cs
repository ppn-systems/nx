// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Text.Json.Serialization;

namespace Nx.Infrastructure.Omnichannel;

/// <summary>Source-generated JSON metadata for omnichannel connector payloads (AOT-safe, no reflection).</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault)]
[JsonSerializable(typeof(InboundEventPayload))]
[JsonSerializable(typeof(ConnectorCommandResultPayload))]
[JsonSerializable(typeof(ThreadActionRequest))]
[JsonSerializable(typeof(HistoryFetchRequest))]
[JsonSerializable(typeof(PollReadRequest))]
[JsonSerializable(typeof(PollActionRequest))]
[JsonSerializable(typeof(FriendCommandRequest))]
[JsonSerializable(typeof(FriendCommandResultPayload))]
[JsonSerializable(typeof(EgressProxyCommandRequest))]
public sealed partial class OmnichannelPayloadJsonContext : JsonSerializerContext
{
}

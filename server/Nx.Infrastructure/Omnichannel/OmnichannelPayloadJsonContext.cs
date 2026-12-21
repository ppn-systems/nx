// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Text.Json.Serialization;

namespace Nx.Infrastructure.Omnichannel;

/// <summary>Source-generated JSON metadata for omnichannel connector payloads (AOT-safe, no reflection).</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault)]
[JsonSerializable(typeof(ZaloInboundPayload))]
[JsonSerializable(typeof(MessengerInboundPayload))]
[JsonSerializable(typeof(ConnectorCommandResultPayload))]
[JsonSerializable(typeof(ThreadActionRequest))]
[JsonSerializable(typeof(HistoryFetchRequest))]
[JsonSerializable(typeof(FriendCommandRequest))]
[JsonSerializable(typeof(FriendCommandResultPayload))]
public sealed partial class OmnichannelPayloadJsonContext : JsonSerializerContext
{
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Infrastructure.Omnichannel;

/// <summary>
/// Request carried in the <c>result</c> column of an ephemeral connector command (typing, seen). Provider identifiers only;
/// never message text.
/// </summary>
/// <param name="ThreadId">Provider thread (the customer uid of a direct thread).</param>
/// <param name="MsgId">For seen: provider id of the latest inbound message; empty for typing. For recall: provider id of the target message.</param>
/// <param name="CliMsgId">For recall: provider client id of the target message.</param>
public sealed record ThreadActionRequest(string ThreadId, string? MsgId = null, string? CliMsgId = null);

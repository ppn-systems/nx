// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.Core.Messages;

/// <summary>A message only this device holds: what to send, and the row that shows it.</summary>
/// <param name="Message">What "send again" sends.</param>
/// <param name="Row">The timeline row.</param>
/// <param name="Order">Where it stands among the kept messages, lowest first.</param>
/// <param name="ExpiresAtUnixMs">When a disappearing room ends it, or 0 when it never ends.</param>
public sealed record KeptMessage(OutgoingMessage Message, ChatMessageItem Row, long Order, long ExpiresAtUnixMs = 0);

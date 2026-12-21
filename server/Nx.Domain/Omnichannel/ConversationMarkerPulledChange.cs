// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Nx.Domain.Omnichannel;

/// <summary>One marker change read from the provider that is to be written to a conversation.</summary>
/// <param name="ConversationId">The conversation identifier.</param>
/// <param name="Change">The change.</param>
public sealed record ConversationMarkerPulledChange(Guid ConversationId, ConversationMarkerChange Change);

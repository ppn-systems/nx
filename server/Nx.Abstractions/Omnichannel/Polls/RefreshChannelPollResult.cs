// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Common;
using Nx.Domain.Omnichannel.Polls;

namespace Nx.Abstractions.Omnichannel.Polls;

/// <summary>Result of asking for the results of a poll.</summary>
/// <param name="Status">Operation status.</param>
/// <param name="CommandId">Command of the read that is on its way; empty when this call started none.</param>
/// <param name="Poll">The poll as stored now, or <see langword="null"/> when the call was refused.</param>
public readonly record struct RefreshChannelPollResult(OpStatus Status, Guid CommandId, ChannelPollRecord? Poll);

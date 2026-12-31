// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Contracts.Chat.Messages;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Identifiers;

namespace Nx.Handlers.Realtime;

internal sealed record RoomTimelineWorkItem(
    OrganizationId OrganizationId,
    MessageRecord Message,
    MessageHiddenMembers HiddenFrom,
    RoomTimelineEventKind Kind,
    ulong? ExcludeConnectionKey,
    TaskCompletionSource Completion);

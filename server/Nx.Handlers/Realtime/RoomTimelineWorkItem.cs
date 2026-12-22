// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Threading.Tasks;
using Nx.Contracts.Chat.Messages;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;

namespace Nx.Handlers.Realtime;

internal sealed record RoomTimelineWorkItem(
    OrganizationId OrganizationId,
    MessageRecord Message,
    RoomTimelineEventKind Kind,
    ulong? ExcludeConnectionKey,
    TaskCompletionSource Completion);

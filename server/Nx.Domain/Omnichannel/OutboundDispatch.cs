// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel.Conversations;

namespace Nx.Domain.Omnichannel;

/// <summary>Everything a connector needs to deliver one outbound job to the provider.</summary>
/// <param name="JobId">Outbound job identifier.</param>
/// <param name="ChannelAccountId">Channel account that sends the message.</param>
/// <param name="ConversationId">Conversation the message belongs to.</param>
/// <param name="MessageId">Message to deliver.</param>
/// <param name="ProviderThreadId">Provider-side thread (recipient) identifier.</param>
/// <param name="Body">Message text.</param>
/// <param name="AttachmentObjectId">Attached storage object, or <see langword="null"/> for a text-only message.</param>
/// <param name="QuotedMessageId">Quoted message of the same conversation, when the reply quotes one.</param>
/// <param name="Part">Which part of the message this job delivers; <see cref="OutboundPart.Whole"/> for every message that is not split.</param>
/// <param name="Kind">Kind of the conversation the job belongs to; an agent outbound only leaves for a kind that <see cref="ConversationOutboundPolicy"/> accepts.</param>
public sealed record OutboundDispatch(
    Guid JobId,
    Guid ChannelAccountId,
    Guid ConversationId,
    Guid MessageId,
    string ProviderThreadId,
    string Body,
    Guid? AttachmentObjectId,
    Guid? QuotedMessageId = null,
    OutboundPart Part = OutboundPart.Whole,
    ChannelConversationKind Kind = ChannelConversationKind.Direct);

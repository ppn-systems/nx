// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Nx.Domain.Omnichannel.Inbox;

/// <summary>A conversation summary plus the inbox-only fields derived from the contact and the outbound clock.</summary>
/// <param name="Summary">The member-scoped conversation summary.</param>
/// <param name="HasPhone">Whether the contact has a phone number.</param>
/// <param name="LastOutboundAt">UTC time of the latest agent or phone reply, or <see langword="null"/>.</param>
public sealed record OmniInboxRow(OmniConversationSummary Summary, bool HasPhone, DateTimeOffset? LastOutboundAt);

/// <summary>One page of an inbox query.</summary>
/// <param name="Rows">The rows of this page, in sort order.</param>
/// <param name="HasMore">Whether another page exists.</param>
public sealed record OmniInboxPage(System.Collections.Generic.IReadOnlyList<OmniInboxRow> Rows, bool HasMore);

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Avalonia.Data.Converters;
using Nx.UI.Core.Messages;

namespace Nx.UI.Components.Views.Timeline.Rows;

/// <summary>Which messages have their send lines drawn in the error colour, as the details dialog draws them.</summary>
internal static class FailedSend
{
    /// <summary>True when the message, or a part of it, was not sent; an unknown outcome is not that.</summary>
    public static FuncValueConverter<ChatMessageItem?, bool> Converter { get; } = new(static message =>
        message is { DeliveryState: MessageDeliveryState.Failed or MessageDeliveryState.PartiallySent }
        && message.FailureReason != MessageFailureReason.OutcomeUnknown);
}

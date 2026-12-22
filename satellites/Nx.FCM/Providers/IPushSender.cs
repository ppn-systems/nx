// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Push;
using Nx.FCM.Payload;

namespace Nx.FCM.Providers;

/// <summary>Delivers one <see cref="PushMessage"/> to one device through one provider.</summary>
internal interface IPushSender
{
    /// <summary>Provider this sender serves.</summary>
    PushProvider Provider { get; }

    /// <summary>Sends <paramref name="message"/> to <paramref name="device"/>.</summary>
    Task<PushSendResult> SendAsync(PushMessage message, PushDeviceRecord device, CancellationToken ct);
}

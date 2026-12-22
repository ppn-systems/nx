// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.UI.ViewModels.Workspace.Contacts;

/// <summary>Cache lookup and on-demand request seam for contact and group avatar bytes.</summary>
internal sealed class ContactAvatarSource(Action<Guid, Action<byte[]>>? requestAvatar, Func<Guid, byte[]?>? tryGetAvatar)
{
    /// <summary>Returns cached avatar bytes for <paramref name="objectId"/>, or <see langword="null"/>.</summary>
    public byte[]? TryGetCached(Guid objectId)
        => objectId == Guid.Empty ? null : tryGetAvatar?.Invoke(objectId);

    /// <summary>Requests avatar bytes for <paramref name="objectId"/> and calls <paramref name="onReady"/> when loaded.</summary>
    public void RequestInto(Guid objectId, Action<byte[]> onReady)
    {
        if (objectId != Guid.Empty)
        {
            requestAvatar?.Invoke(objectId, onReady);
        }
    }
}

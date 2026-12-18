// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Nx.UI.ViewModels.Workspace;

public sealed partial class WorkspaceViewModel
{
    private readonly AvatarBytesHydrator _avatars;

    private byte[]? TryGetAvatar(Guid objectId)
        => _avatars.TryGet(objectId, out byte[]? bytes) ? bytes : null;

    private void RequestAvatar(Guid objectId, Action<byte[]> onReady)
        => _avatars.Request(objectId, onReady);

    private void ApplyActiveRoomAvatar(Guid roomId, byte[] bytes)
    {
        if (roomId != this.ActiveRoomId)
        {
            return;
        }

        this.ActiveRoomAvatarBytes = bytes;
        if (this.TimelineEntries.Count > 0 && this.TimelineEntries[0] is Timeline.GroupWelcomeEntryViewModel welcome)
        {
            welcome.AvatarBytes = bytes;
        }
    }
}

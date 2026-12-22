// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Workspace;

public sealed partial class WorkspaceViewModel
{
    private void OnSessionMessageReceived(ChatMessageItem message)
        => _dispatcher.Post(() =>
        {
            if (!_disposed)
            {
                this.MessageTimeline.AppendOrReplaceMessage(message.RoomId, message);
            }
        });

    private void OnSessionRoomReadStateUpdated(Guid roomId, long lastReadSeq, int mentionCount)
        => _dispatcher.Post(() =>
        {
            if (!_disposed)
            {
                this.MessageTimeline.UpdateRoomReadStateLocal(roomId, lastReadSeq, mentionCount);
            }
        });
}

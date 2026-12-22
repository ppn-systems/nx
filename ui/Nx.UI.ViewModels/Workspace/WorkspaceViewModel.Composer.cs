// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Workspace;

public sealed partial class WorkspaceViewModel
{
    private RateLimitBannerViewModel? _rateLimit;

    /// <summary>Gets the rate-limit notice child view model.</summary>
    public RateLimitBannerViewModel RateLimit => _rateLimit ??= new(_session, _dispatcher, _time);

    private void AttachSessionEvents() { this.AttachConnection(); _ = this.RateLimit; }

    private void ReleaseSessionSubscriptions()
    {
        _connection?.ConnectionStateChanged -= this.OnConnectionStateChanged;
        _rateLimit?.Dispose();
    }
    private void ApplyOverseeRooms(IReadOnlyList<ConversationRoomItem> rooms) { foreach (ConversationRoomItem r in rooms) { _cache.UpsertRoom(r); } this.RefreshConversationList(); }
}

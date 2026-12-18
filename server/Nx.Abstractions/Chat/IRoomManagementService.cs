// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Abstractions.Chat;

/// <summary>
/// Composite application service interface combining room moderation, preferences/search, and board management.
/// </summary>
public interface IRoomManagementService
    : IRoomModerationService,
      IRoomPreferenceService,
      IRoomBoardService
{
}

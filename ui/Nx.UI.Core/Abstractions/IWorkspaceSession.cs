// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.UI.Core.Abstractions;

/// <summary>
/// Isolated per-scope workspace session abstraction backed either by a live socket or an offline showcase.
/// </summary>
public interface IWorkspaceSession
    : IChatWorkspaceSession,
      IOmnichannelWorkspaceSession,
      IAccountWorkspaceSession,
      IConversationLabelWorkspaceSession,
      IProfileWorkspaceSession,
      IRoomManagementWorkspaceSession,
      IContactWorkspaceSession,
      ILocalCacheWorkspaceSession,
      IChatMessageActionWorkspaceSession
{
}

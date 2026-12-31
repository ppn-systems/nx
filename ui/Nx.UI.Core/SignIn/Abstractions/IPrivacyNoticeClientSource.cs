// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.UI.Core.Workspace.Abstractions;

namespace Nx.UI.Core.SignIn.Abstractions;

/// <summary>Finds the privacy notice client of a live session scope.</summary>
public interface IPrivacyNoticeClientSource
{
    /// <summary>Gets the client for <paramref name="scopeKey"/>, or <see langword="null"/> when the scope has no live session.</summary>
    IPrivacyNoticeClient? Find(string scopeKey);

    /// <summary>Forgets the client registered for <paramref name="session"/>; a newer client of the same scope is kept.</summary>
    void Release(IWorkspaceSession session);
}

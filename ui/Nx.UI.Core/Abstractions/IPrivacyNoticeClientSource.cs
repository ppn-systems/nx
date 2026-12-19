// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.UI.Core.Abstractions;

/// <summary>Finds the privacy notice client of a live session scope.</summary>
public interface IPrivacyNoticeClientSource
{
    /// <summary>Gets the client for <paramref name="scopeKey"/>, or <see langword="null"/> when the scope has no live session.</summary>
    IPrivacyNoticeClient? Find(string scopeKey);

    /// <summary>Forgets the client registered for <paramref name="session"/>; a newer client of the same scope is kept.</summary>
    void Release(IWorkspaceSession session);
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nx.Contracts.Common;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Workspace;

namespace Nx.UI.ViewModels.Abstractions;

/// <summary>The member's omnichannel rights and the one error line, for areas that run omnichannel actions.</summary>
internal interface IOmnichannelActions
{
    OmnichannelPermissionSet Permissions { get; }

    void ClearError();

    void ShowError(string message);

    void Fail(OpStatus status, OmnichannelErrorKind kind);
}

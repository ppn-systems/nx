// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nx.Contracts.Common;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Workspace;

/// <summary>What an omnichannel action was doing when the server refused it; picks the error line.</summary>
internal enum OmnichannelErrorKind
{
    General,
    QuickReply,
    Tag,
    Contact,
}

/// <summary>The member's omnichannel rights and the one error line, for areas that run omnichannel actions.</summary>
internal interface IOmnichannelActions
{
    OmnichannelPermissionSet Permissions { get; }

    void ClearError();

    void ShowError(string message);

    void Fail(OpStatus status, OmnichannelErrorKind kind);
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Common;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Workspace;

namespace Nx.UI.ViewModels.Abstractions;

/// <summary>The inbox actions that can leave an error; a success clears only the error of its own action.</summary>
internal enum OmnichannelAction
{
    Attachment,
    QuickReplySave,
    QuickReplyDelete,
    Tag,
    Pin,
    Unread,
    Assignment,
    Contact,
    Load,
}

/// <summary>The member's omnichannel rights and the one error line, for areas that run omnichannel actions.</summary>
/// <remarks>A room id of <see cref="Guid.Empty"/> means the error is not about one conversation.</remarks>
internal interface IOmnichannelActions
{
    /// <summary>Raised after an error appeared.</summary>
    event Action? ErrorShown;

    OmnichannelPermissionSet Permissions { get; }

    void ClearError(OmnichannelAction action, Guid roomId);

    void ShowError(OmnichannelAction action, Guid roomId, string message);

    void Fail(OmnichannelAction action, Guid roomId, OpStatus status);

    /// <summary>A tag change of the open conversation starts.</summary>
    void ClearError();

    /// <summary>A tag change was refused at once, or the save that started last failed.</summary>
    void Fail(OpStatus status, OmnichannelErrorKind kind);
}

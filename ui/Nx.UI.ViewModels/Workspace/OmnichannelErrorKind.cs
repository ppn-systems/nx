// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.UI.ViewModels.Workspace;

/// <summary>What an omnichannel action was doing when the server refused it; picks the error line.</summary>
internal enum OmnichannelErrorKind
{
    General,
    QuickReply,
    Tag,
    Contact,
}

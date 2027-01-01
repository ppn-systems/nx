// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Domain.Identity.DataSubjects;
using Nx.UI.Core.SignIn;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Architecture.Tests.Client;

/// <summary>The server, the app and the portal each carry the number of the notice text they know.</summary>
public sealed class PrivacyNoticeVersionStructureTests
{
    [Fact]
    public void ServerAppAndPortal_AgreeOnTheNoticeVersion()
    {
        Assert.Equal(PrivacyNoticePolicy.CurrentVersion, PrivacyNoticeContent.CurrentVersion);
        Assert.Equal(PrivacyNoticePolicy.CurrentVersion, PrivacyNoticeText.CurrentVersion);
    }
}

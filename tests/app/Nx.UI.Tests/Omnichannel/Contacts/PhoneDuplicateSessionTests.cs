// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Socket.Omnichannel.Contacts;
using Nx.UI.Core.Omnichannel;
using Xunit;

namespace Nx.UI.Tests.Omnichannel.Contacts;

/// <summary>The session of the app asks the server for the customers with the same phone number.</summary>
public sealed class PhoneDuplicateSessionTests
{
    [Fact]
    public async Task TheSession_AsksTheServer_ForThatContact()
    {
        ChannelSessionFixture f = ChannelSessionFixture.Create(OmnichannelPermissions.Read);
        await using (f.ConfigureAwait(true))
        {
            PhoneDuplicateSnapshot found = new(Guid.CreateVersion7(), "Hoa", Guid.CreateVersion7(), Guid.CreateVersion7(), ChannelKind.ZaloPersonal);
            _ = f.Socket.ChannelContacts.ListPhoneDuplicatesAsync(ChannelSessionFixture.ContactA, Arg.Any<CancellationToken>())
                .Returns(new ListPhoneDuplicatesOutcome(OpStatus.Ok, [found]));

            IReadOnlyList<PhoneDuplicateItem> answer = await f.Session.CustomerContacts.ListPhoneDuplicatesAsync(ChannelSessionFixture.ContactA).ConfigureAwait(true);

            Assert.Equal(found.ContactId, Assert.Single(answer).ContactId);
        }
    }
}

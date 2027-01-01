// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.Contracts.Common.Paging;
using Xunit;

namespace Nx.Contracts.Tests.Wire;

/// <summary>A list read by page number says so through one pair of interfaces.</summary>
public sealed class PagedPacketTests
{
    [Fact]
    public void APacketWithAPage_IsAPagedRequest_AndItsReplyCarriesTheTotal()
    {
        IReadOnlyList<Type> packets = ContractReflection.GetPackets();
        List<Type> paged = [.. ContractReflection.GetC2SPackets().Where(static t => t.GetProperty("Page") is not null)];
        Assert.NotEmpty(paged);

        List<string> problems = [];
        foreach (Type request in paged)
        {
            if (!typeof(IPagedRequest).IsAssignableFrom(request))
            {
                problems.Add($"{request.FullName} has a Page and does not implement IPagedRequest.");
            }

            Type? reply = packets.SingleOrDefault(t => t.Name == request.Name + "Reply");
            if (reply is null || !typeof(IPagedReply).IsAssignableFrom(reply))
            {
                problems.Add($"The reply of {request.FullName} does not implement IPagedReply.");
            }
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }
}

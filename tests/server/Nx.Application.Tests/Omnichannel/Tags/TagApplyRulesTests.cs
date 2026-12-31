// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Domain.Omnichannel.Tags;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Tags;

public sealed class TagApplyRulesTests
{
    private static readonly HashSet<Guid> s_none = [];

    [Fact]
    public void EmptyRequest_IsOk()
        => Assert.Equal(TagApplyCheck.Ok, TagRules.CheckApply([Tag(false)], [], s_none));

    [Fact]
    public void UnknownId_IsUnknownTag()
        => Assert.Equal(TagApplyCheck.UnknownTag, TagRules.CheckApply([Tag(false)], [Guid.CreateVersion7()], s_none));

    [Fact]
    public void ArchivedNotAttached_IsRejected_ButAttachedIsOk()
    {
        TagRecord archived = Tag(true);
        Assert.Equal(TagApplyCheck.ArchivedNotAttached, TagRules.CheckApply([archived], [archived.Id], s_none));
        Assert.Equal(TagApplyCheck.Ok, TagRules.CheckApply([archived], [archived.Id], new HashSet<Guid> { archived.Id }));
    }

    [Fact]
    public void FirstFailureWins()
    {
        TagRecord archived = Tag(true);
        Guid unknown = Guid.CreateVersion7();
        Assert.Equal(TagApplyCheck.UnknownTag, TagRules.CheckApply([archived], [unknown, archived.Id], s_none));
        Assert.Equal(TagApplyCheck.ArchivedNotAttached, TagRules.CheckApply([archived], [archived.Id, unknown], s_none));
    }

    [Fact]
    public void LargeCatalog_TenRequested_IsOk()
    {
        List<TagRecord> catalog = [];
        for (int i = 0; i < 200; i++)
        {
            catalog.Add(Tag(false));
        }

        List<Guid> requested = [];
        for (int i = 0; i < 10; i++)
        {
            requested.Add(catalog[i * 20].Id);
        }

        Assert.Equal(TagApplyCheck.Ok, TagRules.CheckApply(catalog, requested, s_none));
    }

    private static TagRecord Tag(bool archived) => new() { Id = Guid.CreateVersion7(), Name = "t", Archived = archived };
}

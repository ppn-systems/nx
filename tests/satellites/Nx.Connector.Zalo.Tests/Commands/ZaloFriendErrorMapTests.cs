// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Net.Http;
using Nx.Connector.Zalo.Commands;
using Xunit;
using Zalo.Net.Contracts.Exceptions;

namespace Nx.Connector.Zalo.Tests.Commands;

public sealed class ZaloFriendErrorMapTests
{
    [Fact]
    public void Classify_FollowsTheErrorTable()
    {
        Assert.Equal(ZaloFriendOutcome.Blocked, ZaloFriendErrorMap.Classify(new ZaloApiException("x", 227)));
        Assert.Equal(ZaloFriendOutcome.Blocked, ZaloFriendErrorMap.Classify(new ZaloApiException("HTTP 429 Too Many Requests", null)));
        Assert.Equal(ZaloFriendOutcome.Rejected, ZaloFriendErrorMap.Classify(new ZaloApiException("You are BLOCKED", null)));
        Assert.Equal(ZaloFriendOutcome.AlreadyFriends, ZaloFriendErrorMap.Classify(new ZaloApiException("x", 1004)));
        Assert.Equal(ZaloFriendOutcome.AlreadyRequested, ZaloFriendErrorMap.Classify(new ZaloApiException("x", 1005)));
        Assert.Equal(ZaloFriendOutcome.Rejected, ZaloFriendErrorMap.Classify(new ZaloApiException("x", 7)));
        Assert.Equal(ZaloFriendOutcome.Blocked, ZaloFriendErrorMap.Classify(new HttpRequestException("HTTP 429 Too Many Requests")));
        Assert.Equal(ZaloFriendOutcome.Transient, ZaloFriendErrorMap.Classify(new HttpRequestException("429 too many request")));
        Assert.Equal(ZaloFriendOutcome.Transient, ZaloFriendErrorMap.Classify(new HttpRequestException("connection reset")));
        Assert.Equal(ZaloFriendOutcome.Transient, ZaloFriendErrorMap.Classify(new TimeoutException()));
        Assert.Equal(ZaloFriendOutcome.Transient, ZaloFriendErrorMap.Classify(new IOException()));
    }

    [Fact]
    public void ErrorCode_UsesTheFixedSnakeCaseStrings()
    {
        Assert.Equal("not_found", ZaloFriendErrorMap.ErrorCode(ZaloFriendOutcome.NotFound));
        Assert.Equal("already_friends", ZaloFriendErrorMap.ErrorCode(ZaloFriendOutcome.AlreadyFriends));
        Assert.Equal("already_requested", ZaloFriendErrorMap.ErrorCode(ZaloFriendOutcome.AlreadyRequested));
        Assert.Equal("rejected", ZaloFriendErrorMap.ErrorCode(ZaloFriendOutcome.Rejected));
        Assert.Equal("blocked", ZaloFriendErrorMap.ErrorCode(ZaloFriendOutcome.Blocked));
        Assert.Equal("provider_error", ZaloFriendErrorMap.ErrorCode(ZaloFriendOutcome.Transient));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("all fine", false)]
    [InlineData("Rate Limit exceeded", false)]
    [InlineData("too many requests", false)]
    [InlineData("account blocked", false)]
    [InlineData("user 14290 not found", false)]
    [InlineData("error 4291", false)]
    [InlineData("HTTP 429 Too Many Requests", true)]
    public void LooksLikeBlock_ReadsOnlyAnchoredHttp429_NotWordsOrABareNumber(string? text, bool block)
        => Assert.Equal(block, ZaloFriendErrorMap.LooksLikeBlock(text));

    [Fact]
    public void Classify_TakesABlockFromTheCodeOnly_NotFromWords()
    {
        Assert.Equal(ZaloFriendOutcome.Rejected, ZaloFriendErrorMap.Classify(new ZaloApiException("Too many requests", null)));
        Assert.Equal(ZaloFriendOutcome.Transient, ZaloFriendErrorMap.Classify(new HttpRequestException("rate limit")));
        Assert.Equal(ZaloFriendOutcome.Rejected, ZaloFriendErrorMap.Classify(new ZaloApiException("account 42912 unknown", null)));
        Assert.Equal(ZaloFriendOutcome.Blocked, ZaloFriendErrorMap.Classify(new ZaloApiException("x", 429)));
    }
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Domain.Omnichannel.Contacts;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Inbox;

public sealed class VietnamesePhoneDetectorTests
{
    [Theory]
    [InlineData("0912 345 678")]
    [InlineData("+84 912.345.678")]
    [InlineData("84912345678")]
    [InlineData("sdt: 0912-345-678 nhé")]
    [InlineData("Em là Lan, số 0912345678.")]
    [InlineData("+84912345678")]
    public void TryDetect_NormalizesMobileNumbers(string text)
    {
        Assert.True(VietnamesePhoneDetector.TryDetect(text, out string phone));
        Assert.Equal("0912345678", phone);
    }

    [Theory]
    [InlineData("mã đơn 0912345678901")]
    [InlineData("1234567890123")]
    [InlineData("DH 12340912345678")]
    [InlineData("028 3822 1234")]
    [InlineData("0212 345 678")]
    [InlineData("0112345678")]
    [InlineData("84 112345678")]
    [InlineData("giá 150.000đ")]
    [InlineData("")]
    public void TryDetect_IgnoresOrderCodesLandlinesAndOtherDigits(string text)
    {
        Assert.False(VietnamesePhoneDetector.TryDetect(text, out string phone));
        Assert.Equal(string.Empty, phone);
    }

    [Fact]
    public void TryDetect_SeveralNumbers_ReturnsTheFirst()
    {
        Assert.True(VietnamesePhoneDetector.TryDetect("gọi 0988 111 222 hoặc 0912 345 678", out string phone));
        Assert.Equal("0988111222", phone);
    }

    [Fact]
    public void TryDetect_SkipsAnOrderCodeAndFindsALaterNumber()
    {
        Assert.True(VietnamesePhoneDetector.TryDetect("đơn 9990912345678 liên hệ 0377 654 321", out string phone));
        Assert.Equal("0377654321", phone);
    }

    [Theory]
    [InlineData("0912 345 678", "0912345678")]
    [InlineData("+84 912 345 678", "0912345678")]
    [InlineData("84912345678", "0912345678")]
    [InlineData("(028) 3822-1234", "02838221234")]
    [InlineData("+1 415 555 2671", "+14155552671")]
    [InlineData("+442071838750", "+442071838750")]
    public void TryNormalize_AcceptsVietnameseAndE164Numbers(string input, string expected)
    {
        Assert.True(VietnamesePhoneDetector.TryNormalize(input, out string phone));
        Assert.Equal(expected, phone);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("12345")]
    [InlineData("091234")]
    [InlineData("+0123456789")]
    [InlineData("+1234567")]
    [InlineData("+1234567890123456")]
    [InlineData("0912 345 678 x")]
    [InlineData("9123456789")]
    public void TryNormalize_RejectsMalformedNumbers(string input)
        => Assert.False(VietnamesePhoneDetector.TryNormalize(input, out _));
}

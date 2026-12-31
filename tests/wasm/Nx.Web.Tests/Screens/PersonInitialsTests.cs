// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Web.ViewModels.Text;
using Xunit;

namespace Nx.Web.Tests.Screens;

public sealed class PersonInitialsTests
{
    [Theory]
    [InlineData("Nguyễn Văn An", "NA")]
    [InlineData("An", "A")]
    [InlineData("  ", "?")]
    [InlineData(null, "?")]
    // An emoji is two chars and a letter typed with its marks is two or three: each stays whole.
    [InlineData("\U0001F680 Đội bay", "\U0001F680B")]
    [InlineData("E\u0302\u0301ch Ba\u0323n", "E\u0302\u0301B")]
    [InlineData("\U0001F469\u200D\U0001F4BB", "\U0001F469\u200D\U0001F4BB")]
    public void Of_TakesTheFirstWholeCharacterOfTheFirstAndLastWord(string? name, string initials)
        => Assert.Equal(initials, PersonInitials.Of(name));
}

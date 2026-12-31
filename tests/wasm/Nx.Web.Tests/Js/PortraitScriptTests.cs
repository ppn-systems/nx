// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Xunit;

namespace Nx.Web.Tests.Js;

/// <summary><c>js/portraits.js</c>, run by Node against a stand-in browser. smoke.mjs proves it in a real one.</summary>
public sealed class PortraitScriptTests
{
    [Theory]
    [InlineData("eachAcceptedHeaderIsDecodedAsWhatItsFirstBytesSay")]
    [InlineData("whatIsNoPictureOrTooLargeIsNeverDecoded")]
    [InlineData("onePictureIsDecodedAtATime_AndEveryBitmapIsClosed")]
    [InlineData("aCanvasOutOfViewHoldsNoPixels_AndIsDrawnAgainFromTheCopy")]
    [InlineData("copyNumber1001DropsTheLongestUnused")]
    [InlineData("aCircleThatIsNowSomebodyElseIsNotDrawn")]
    [InlineData("rowsAddedRemovedAndChangedAreTold_AndAHeadIsInViewAtOnce")]
    [InlineData("aDecodeStartedBeforeClearingIsWaitedFor")]
    [InlineData("clearingDropsEveryCopy_StopsThePictures_AndALateDecodeDrawsNothing")]
    public void Holds(string scenario)
        => _ = NodeScript.Run("portraits-harness.js", "js/portraits.js", scenario);
}

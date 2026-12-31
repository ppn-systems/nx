// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Diagnostics;
using System.IO;
using Xunit;

namespace Nx.Web.Tests;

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
    {
        string harness = Path.GetFullPath(Path.Combine(
            PortalAssets.WwwrootPath(string.Empty), "..", "..", "..", "tests", "wasm", "Nx.Web.Tests", "Js", "portraits-harness.js"));
        ProcessStartInfo start = new("node") { RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add(harness);
        start.ArgumentList.Add(PortalAssets.WwwrootPath("js/portraits.js"));
        start.ArgumentList.Add(scenario);

        using Process node = Process.Start(start)!;
        string error = node.StandardError.ReadToEnd();
        node.WaitForExit();

        Assert.True(node.ExitCode == 0, error);
    }
}

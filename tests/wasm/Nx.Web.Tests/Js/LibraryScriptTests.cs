// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Xunit;

namespace Nx.Web.Tests.Js;

/// <summary><c>js/library.js</c>, run by Node against a stand-in browser. smoke.mjs proves it in a real one.</summary>
public sealed class LibraryScriptTests
{
    [Theory]
    [InlineData("aSmallPictureIsFetchedInItsOwnGroup_KeptSmall_AndDrawn")]
    [InlineData("aCardThatIsNowAnotherFile_IsNotDrawn")]
    [InlineData("onlyTwoHundredCopiesAreKept")]
    [InlineData("thePictureOfTheDialog_IsDrawnOnlyIntoTheCanvasOfItsFile")]
    [InlineData("aSavedFileGoesThroughTheTransferScript_InItsOwnGroup")]
    [InlineData("clearingStopsItsOwnTransfers_AndNothingLateIsKept")]
    public void TheScript(string scenario) => _ = NodeScript.Run("library-harness.js", "js/library.js", scenario);
}

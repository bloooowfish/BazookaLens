using System.Numerics;
using BazookaLens.Capture;
using BazookaLens.UI;

namespace BazookaLens.Tests;

public sealed class CaptureFeedbackScalePolicyTests
{
    [Fact]
    public void ComputeFontWindowScaleNeverDoubleMultipliesByGlobalScale()
    {
        var now = DateTimeOffset.UtcNow;
        var active2x = new CaptureProgressSnapshot(
            true, false, CaptureProgressStage.WaitingForDofFocus, now, now,
            5120, 2880, 2560, 1440,
            null, "ADOF", 0, 0, 0, 0, null, 0, null, null);

        var viewportScale = CaptureFeedbackScalePolicy.ComputeViewportScale(new Vector2(5120f, 2880f), active2x);
        var fontWindowScale = CaptureFeedbackScalePolicy.ComputeFontWindowScale(viewportScale);
        var geometryScaleAt150Pct = CaptureFeedbackScalePolicy.ComputeGeometryScale(viewportScale, globalScale: 1.5f);

        Assert.Equal(2f, viewportScale, precision: 4);
        Assert.Equal(2f, fontWindowScale, precision: 4);
        Assert.Equal(3f, geometryScaleAt150Pct, precision: 4);
    }

    [Fact]
    public void ComputeViewportScaleClampsToOneThroughFourAndHandlesInactiveOrInvalidInputs()
    {
        var now = DateTimeOffset.UtcNow;
        var active = new CaptureProgressSnapshot(
            true, false, CaptureProgressStage.ResizingTarget, now, now,
            3840, 2160, 1920, 1080,
            null, null, 0, 0, 0, 0, null, 0, null, null);

        Assert.Equal(1f, CaptureFeedbackScalePolicy.ComputeViewportScale(new Vector2(1920f, 1080f), active));
        Assert.Equal(1f, CaptureFeedbackScalePolicy.ComputeViewportScale(new Vector2(960f, 540f), active));
        Assert.Equal(2f, CaptureFeedbackScalePolicy.ComputeViewportScale(new Vector2(3840f, 2160f), active));
        Assert.Equal(4f, CaptureFeedbackScalePolicy.ComputeViewportScale(new Vector2(11520f, 6480f), active));

        // Non-uniform aspect chooses minimum axis scale.
        Assert.Equal(1.5f, CaptureFeedbackScalePolicy.ComputeViewportScale(new Vector2(3840f, 1620f), active), precision: 4);

        var inactive = active with { IsActive = false };
        Assert.Equal(1f, CaptureFeedbackScalePolicy.ComputeViewportScale(new Vector2(3840f, 2160f), inactive));
        Assert.Equal(1f, CaptureFeedbackScalePolicy.ComputeViewportScale(Vector2.Zero, active));
    }

    [Fact]
    public void ComputeGeometryScaleGuardsInvalidGlobalScale()
    {
        Assert.Equal(2f, CaptureFeedbackScalePolicy.ComputeGeometryScale(2f, float.NaN), precision: 4);
        Assert.Equal(2f, CaptureFeedbackScalePolicy.ComputeGeometryScale(2f, float.PositiveInfinity), precision: 4);
        Assert.Equal(1f, CaptureFeedbackScalePolicy.ComputeGeometryScale(2f, 0.1f), precision: 4);
        Assert.Equal(2f, CaptureFeedbackScalePolicy.ComputeFontWindowScale(2f), precision: 4);
        Assert.Equal(1f, CaptureFeedbackScalePolicy.ComputeFontWindowScale(float.NaN), precision: 4);
    }
}

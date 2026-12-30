using BazookaLens.Diagnostics;

namespace BazookaLens.Capture;

internal sealed record CaptureOptions(
    CaptureTiming Timing,
    bool HideGameUi,
    CaptureRegion? Region,
    double Scale = 1.0,
    int ExtraWaitFrames = 0,
    ReShadeWaitPolicy WaitPolicy = ReShadeWaitPolicy.Auto,
    bool SaveRawCopy = false,
    CaptureMetadataPayload? Metadata = null,
    string? ZoneName = null,
    string? PresetName = null);

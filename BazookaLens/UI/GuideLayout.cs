using System;
using System.Collections.Generic;
using System.Numerics;

namespace BazookaLens.UI;

internal sealed class GuideLayout
{
    public const int DefaultGridRows = 3;
    public const int DefaultGridColumns = 3;
    public const int MinGridDivisions = 1;
    public const int MaxGridDivisions = 24;
    public const int GoldenSpiralOrientationCount = 4;

    private const float InversePhi = 0.6180339887498949f;
    private const float OneMinusInversePhi = 1f - InversePhi;
    private const int GoldenSpiralQuarterArcs = 8;
    private const int GoldenSpiralSubdivisionLines = 6;
    private const int GoldenSpiralStepsPerArc = 16;

    private GuideLayout(
        IReadOnlyList<GuideLine>? lines = null,
        IReadOnlyList<GuideSegment>? segments = null,
        IReadOnlyList<GuidePolyline>? polylines = null,
        IReadOnlyList<GuideCircle>? circles = null)
    {
        this.Lines = lines ?? Array.Empty<GuideLine>();
        this.Segments = segments ?? Array.Empty<GuideSegment>();
        this.Polylines = polylines ?? Array.Empty<GuidePolyline>();
        this.Circles = circles ?? Array.Empty<GuideCircle>();
    }

    public IReadOnlyList<GuideLine> Lines { get; }

    public IReadOnlyList<GuideSegment> Segments { get; }

    public IReadOnlyList<GuidePolyline> Polylines { get; }

    public IReadOnlyList<GuideCircle> Circles { get; }

    public bool IsEmpty =>
        this.Lines.Count == 0 &&
        this.Segments.Count == 0 &&
        this.Polylines.Count == 0 &&
        this.Circles.Count == 0;

    public static GuideLayout Create(
        GuideMode mode,
        int columns = DefaultGridColumns,
        int rows = DefaultGridRows,
        int spiralOrientation = 0)
    {
        return mode switch
        {
            GuideMode.None => new GuideLayout(),
            GuideMode.RuleOfThirds => new GuideLayout(
                lines:
                [
                    new GuideLine(GuideLineOrientation.Vertical, 1f / 3f),
                    new GuideLine(GuideLineOrientation.Vertical, 2f / 3f),
                    new GuideLine(GuideLineOrientation.Horizontal, 1f / 3f),
                    new GuideLine(GuideLineOrientation.Horizontal, 2f / 3f),
                ]),
            GuideMode.CenterCross => new GuideLayout(
                lines:
                [
                    new GuideLine(GuideLineOrientation.Vertical, 0.5f),
                    new GuideLine(GuideLineOrientation.Horizontal, 0.5f),
                ]),
            GuideMode.Grid => CreateGrid(columns, rows),
            GuideMode.Golden => new GuideLayout(
                lines:
                [
                    new GuideLine(GuideLineOrientation.Vertical, 0.382f),
                    new GuideLine(GuideLineOrientation.Vertical, 0.618f),
                    new GuideLine(GuideLineOrientation.Horizontal, 0.382f),
                    new GuideLine(GuideLineOrientation.Horizontal, 0.618f),
                ]),
            GuideMode.Diagonals => CreateDiagonals(),
            GuideMode.GoldenSpiral => CreateGoldenSpiral(spiralOrientation),
            GuideMode.CircleSafeArea => new GuideLayout(
                circles: [new GuideCircle(new Vector2(0.5f, 0.5f), 0.5f)]),
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown guide mode."),
        };
    }

    public static int ClampGridDivision(int value)
    {
        return Math.Clamp(value, MinGridDivisions, MaxGridDivisions);
    }

    public static int NormalizeSpiralOrientation(int orientation)
    {
        var normalized = orientation % GoldenSpiralOrientationCount;
        return normalized < 0 ? normalized + GoldenSpiralOrientationCount : normalized;
    }

    private static GuideLayout CreateGrid(int columns, int rows)
    {
        columns = ClampGridDivision(columns);
        rows = ClampGridDivision(rows);

        var lines = new List<GuideLine>((columns - 1) + (rows - 1));
        for (var column = 1; column < columns; column++)
            lines.Add(new GuideLine(GuideLineOrientation.Vertical, (float)column / columns));

        for (var row = 1; row < rows; row++)
            lines.Add(new GuideLine(GuideLineOrientation.Horizontal, (float)row / rows));

        return new GuideLayout(lines: lines);
    }

    private static GuideLayout CreateDiagonals()
    {
        // Main diagonals + baroque/sinister reciprocal diagonals (Dynamic Symmetry armature).
        return new GuideLayout(
            segments:
            [
                new GuideSegment(new Vector2(0f, 0f), new Vector2(1f, 1f)),
                new GuideSegment(new Vector2(1f, 0f), new Vector2(0f, 1f)),
                new GuideSegment(new Vector2(0f, 0f), new Vector2(OneMinusInversePhi, 1f)),
                new GuideSegment(new Vector2(0f, 1f), new Vector2(OneMinusInversePhi, 0f)),
                new GuideSegment(new Vector2(1f, 0f), new Vector2(InversePhi, 1f)),
                new GuideSegment(new Vector2(1f, 1f), new Vector2(InversePhi, 0f)),
            ]);
    }

    private static GuideLayout CreateGoldenSpiral(int spiralOrientation)
    {
        var orientation = NormalizeSpiralOrientation(spiralOrientation);
        var flipX = (orientation & 1) != 0;
        var flipY = (orientation & 2) != 0;

        var points = new List<Vector2>((GoldenSpiralQuarterArcs * GoldenSpiralStepsPerArc) + 1);
        var subdivisions = new List<GuideSegment>(GoldenSpiralSubdivisionLines);

        var x0 = 0f;
        var y0 = 0f;
        var x1 = 1f;
        var y1 = 1f;

        for (var arc = 0; arc < GoldenSpiralQuarterArcs; arc++)
        {
            var width = x1 - x0;
            var height = y1 - y0;
            Vector2 center;
            float rx;
            float ry;
            float startAngle;
            float endAngle;

            switch (arc % 4)
            {
                case 0:
                {
                    // Cut left golden section; arc sweeps from bottom-left to top of split.
                    var splitX = x0 + (width * InversePhi);
                    if (arc < GoldenSpiralSubdivisionLines)
                    {
                        subdivisions.Add(new GuideSegment(
                            TransformSpiralPoint(new Vector2(splitX, y0), flipX, flipY),
                            TransformSpiralPoint(new Vector2(splitX, y1), flipX, flipY)));
                    }

                    center = new Vector2(splitX, y1);
                    rx = splitX - x0;
                    ry = height;
                    startAngle = MathF.PI;
                    endAngle = 1.5f * MathF.PI;
                    x0 = splitX;
                    break;
                }
                case 1:
                {
                    // Cut top golden section; arc sweeps from top-left to right of split.
                    var splitY = y0 + (height * InversePhi);
                    if (arc < GoldenSpiralSubdivisionLines)
                    {
                        subdivisions.Add(new GuideSegment(
                            TransformSpiralPoint(new Vector2(x0, splitY), flipX, flipY),
                            TransformSpiralPoint(new Vector2(x1, splitY), flipX, flipY)));
                    }

                    center = new Vector2(x0, splitY);
                    rx = width;
                    ry = splitY - y0;
                    startAngle = 1.5f * MathF.PI;
                    endAngle = 2f * MathF.PI;
                    y0 = splitY;
                    break;
                }
                case 2:
                {
                    // Cut right golden section; arc sweeps from top-right to bottom of split.
                    var splitX = x1 - (width * InversePhi);
                    if (arc < GoldenSpiralSubdivisionLines)
                    {
                        subdivisions.Add(new GuideSegment(
                            TransformSpiralPoint(new Vector2(splitX, y0), flipX, flipY),
                            TransformSpiralPoint(new Vector2(splitX, y1), flipX, flipY)));
                    }

                    center = new Vector2(splitX, y0);
                    rx = x1 - splitX;
                    ry = height;
                    startAngle = 0f;
                    endAngle = 0.5f * MathF.PI;
                    x1 = splitX;
                    break;
                }
                default:
                {
                    // Cut bottom golden section; arc sweeps from bottom-right to left of split.
                    var splitY = y1 - (height * InversePhi);
                    if (arc < GoldenSpiralSubdivisionLines)
                    {
                        subdivisions.Add(new GuideSegment(
                            TransformSpiralPoint(new Vector2(x0, splitY), flipX, flipY),
                            TransformSpiralPoint(new Vector2(x1, splitY), flipX, flipY)));
                    }

                    center = new Vector2(x1, splitY);
                    rx = width;
                    ry = y1 - splitY;
                    startAngle = 0.5f * MathF.PI;
                    endAngle = MathF.PI;
                    y1 = splitY;
                    break;
                }
            }

            var firstStep = arc == 0 ? 0 : 1;
            for (var step = firstStep; step <= GoldenSpiralStepsPerArc; step++)
            {
                var t = (double)step / GoldenSpiralStepsPerArc;
                var angle = startAngle + ((endAngle - startAngle) * t);
                var cos = step == 0 || step == GoldenSpiralStepsPerArc
                    ? Math.Round(Math.Cos(angle))
                    : Math.Cos(angle);
                var sin = step == 0 || step == GoldenSpiralStepsPerArc
                    ? Math.Round(Math.Sin(angle))
                    : Math.Sin(angle);
                var raw = new Vector2(
                    (float)(center.X + (rx * cos)),
                    (float)(center.Y + (ry * sin)));
                points.Add(TransformSpiralPoint(raw, flipX, flipY));
            }
        }

        return new GuideLayout(
            segments: subdivisions,
            polylines: [new GuidePolyline(points)]);
    }

    private static Vector2 TransformSpiralPoint(Vector2 point, bool flipX, bool flipY)
    {
        var x = Math.Clamp(flipX ? 1f - point.X : point.X, 0f, 1f);
        var y = Math.Clamp(flipY ? 1f - point.Y : point.Y, 0f, 1f);
        return new Vector2(x, y);
    }
}

using System;
using System.Collections.Generic;
using System.Numerics;

namespace BazookaLens.UI;

internal enum GuideLineOrientation
{
    Vertical,
    Horizontal,
}

internal readonly record struct GuideLine
{
    public GuideLine(GuideLineOrientation orientation, float normalizedPosition)
    {
        if (normalizedPosition <= 0f || normalizedPosition >= 1f || float.IsNaN(normalizedPosition) || float.IsInfinity(normalizedPosition))
            throw new ArgumentOutOfRangeException(nameof(normalizedPosition), "Guide line position must be finite and between 0 and 1.");

        this.Orientation = orientation;
        this.NormalizedPosition = normalizedPosition;
    }

    public GuideLineOrientation Orientation { get; }

    public float NormalizedPosition { get; }
}

internal readonly record struct GuideSegment
{
    public GuideSegment(Vector2 start, Vector2 end)
    {
        ValidateNormalizedPoint(start, nameof(start));
        ValidateNormalizedPoint(end, nameof(end));

        this.Start = start;
        this.End = end;
    }

    public Vector2 Start { get; }

    public Vector2 End { get; }

    internal static void ValidateNormalizedPoint(Vector2 point, string paramName)
    {
        if (!float.IsFinite(point.X) || !float.IsFinite(point.Y) ||
            point.X < 0f || point.X > 1f ||
            point.Y < 0f || point.Y > 1f)
        {
            throw new ArgumentOutOfRangeException(paramName, "Guide point coordinates must be finite and within [0, 1].");
        }
    }
}

internal readonly record struct GuidePolyline
{
    public GuidePolyline(IReadOnlyList<Vector2> points)
    {
        ArgumentNullException.ThrowIfNull(points);
        if (points.Count < 2)
            throw new ArgumentException("Guide polyline must contain at least two points.", nameof(points));

        for (var i = 0; i < points.Count; i++)
            GuideSegment.ValidateNormalizedPoint(points[i], nameof(points));

        this.Points = points;
    }

    public IReadOnlyList<Vector2> Points { get; }
}

internal readonly record struct GuideCircle
{
    public GuideCircle(Vector2 center, float normalizedRadius)
    {
        GuideSegment.ValidateNormalizedPoint(center, nameof(center));
        if (!float.IsFinite(normalizedRadius) || normalizedRadius <= 0f || normalizedRadius > 1f)
            throw new ArgumentOutOfRangeException(nameof(normalizedRadius), "Guide circle radius must be finite and within (0, 1].");

        this.Center = center;
        this.NormalizedRadius = normalizedRadius;
    }

    public Vector2 Center { get; }

    public float NormalizedRadius { get; }
}

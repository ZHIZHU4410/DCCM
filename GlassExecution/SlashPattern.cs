using System.Numerics;

namespace GlassExecution;

internal sealed record SlashPattern(SlashPattern.Cut[] Cuts, List<SlashPattern.Piece> Pieces)
{
    private const float VertexTolerance = 0.001f;

    public static SlashPattern Create(Vector2 viewport, Vector2 impact, int cutCount, Random random)
    {
        var center = viewport * 0.5f;
        var anchor = Vector2.Lerp(center, Vector2.Clamp(impact, viewport * 0.15f, viewport * 0.85f), 0.25f);
        float rotation = random.NextSingle() * MathF.PI;
        var bands = Enumerable.Range(0, cutCount).ToArray();
        random.Shuffle(bands.AsSpan());
        var cuts = new Cut[cutCount];
        var pieces = new List<Piece>
        {
            new([new(Vector2.Zero, -1), new(new(viewport.X, 0), -1),
                new(viewport, -1), new(new(0, viewport.Y), -1)], 0)
        };

        for (int i = 0; i < cuts.Length; i++)
        {
            // One shared rotation and a small variation per slash keep the angles distinct.
            float angle = rotation + (i + (random.NextSingle() - 0.5f) * 0.48f) * MathF.PI / cutCount;
            var normal = new Vector2(-MathF.Sin(angle), MathF.Cos(angle));
            // Each slash samples a different offset band, measured against the whole viewport.
            float extent = Vector2.Dot(Vector2.Abs(normal), center);
            float offset = 0.70f * (2 * (bands[i] + 0.12f + random.NextSingle() * 0.76f) / cutCount - 1);
            var cut = new Cut(normal, Vector2.Dot(normal, anchor) + extent * offset);
            cuts[i] = cut;

            var next = new List<Piece>();
            foreach (var piece in pieces)
            {
                var negative = Clip(piece.Vertices, cut, i, -1);
                var positive = Clip(piece.Vertices, cut, i, 1);
                if (negative.Count >= 3)
                    next.Add(new(negative, piece.PositiveSides));
                if (positive.Count >= 3)
                    next.Add(new(positive, piece.PositiveSides | (1 << i)));
            }

            pieces = next;
        }

        return new(cuts, pieces);
    }

    private static List<Vertex> Clip(List<Vertex> polygon, Cut cut, int cutIndex, int side)
    {
        var clipped = new List<Vertex>(polygon.Count + 1);
        var previous = polygon[^1];
        float last = cut.Distance(previous.Position) * side;
        foreach (var point in polygon)
        {
            float distance = cut.Distance(point.Position) * side;
            if ((last >= 0) != (distance >= 0))
            {
                var crossing = Vector2.Lerp(previous.Position, point.Position, last / (last - distance));
                // On entry the incoming edge follows this slash. On exit it is part of the original edge.
                AppendDistinct(clipped, new(crossing, last < 0 ? cutIndex : point.IncomingCut));
            }
            if (distance >= 0)
                AppendDistinct(clipped, point);

            previous = point;
            last = distance;
        }

        if (clipped.Count > 1 && SamePosition(clipped[0], clipped[^1]))
        {
            clipped[0] = clipped[0] with { IncomingCut = clipped[^1].IncomingCut };
            clipped.RemoveAt(clipped.Count - 1);
        }

        return clipped;
    }

    private static void AppendDistinct(List<Vertex> vertices, Vertex point)
    {
        if (vertices.Count == 0 || !SamePosition(vertices[^1], point))
            vertices.Add(point);
    }

    private static bool SamePosition(Vertex a, Vertex b) =>
        Vector2.DistanceSquared(a.Position, b.Position) <= VertexTolerance * VertexTolerance;

    internal readonly record struct Cut(Vector2 Normal, float Offset)
    {
        public float Distance(Vector2 point) => Vector2.Dot(Normal, point) - Offset;
    }

    internal readonly record struct Vertex(Vector2 Position, int IncomingCut);
    internal sealed record Piece(List<Vertex> Vertices, int PositiveSides);
}

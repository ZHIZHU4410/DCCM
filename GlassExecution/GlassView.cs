using System.Diagnostics;
using System.Numerics;
using dc.h2d;
using dc.h3d.mat;
using dc.h3d.pass;
using dc.hl.types;
using dc.light;
using dc.pr;
using Hashlink;
using Hashlink.Marshaling;
using Hashlink.Proxy.Objects;
using Serilog;
using SceneObject = dc.h2d.Object;

namespace GlassExecution;

internal sealed class GlassView(ILogger logger) : IDisposable
{
    private const double MaxCutInterval = 0.06;
    private const double MaxSequenceTime = 0.30;
    private const double HoldAfterLastCut = 0.52;
    private readonly List<Shard> _shards = [];
    private RenderRequest? _pending;
    private Frame? _next;
    private Frame? _playing;
    private SlashPattern? _pattern;
    private SceneObject? _overlay;
    private Bitmap? _backdrop;
    private long _start;
    private bool _warned;

    public void Register() => Hook_LightedLayers.render += Capture;

    public void Request(Level level, double x, double y, int cutCount) => _pending = new(level, x, y, cutCount);

    public void Dispose()
    {
        Hook_LightedLayers.render -= Capture;
        Clear();
    }

    public void Clear()
    {
        _pending = null;
        _next?.Texture?.dispose();
        _next = null;
        StopPlaying();
    }

    private Tile Capture(Hook_LightedLayers.orig_render orig, LightedLayers layers,
        int xmin, int ymin, int width, int height, int renderWidth, int renderHeight)
    {
        var tile = orig(layers, xmin, ymin, width, height, renderWidth, renderHeight);
        if (_pending is not { } request || layers.level != request.Level ||
            layers.getScene() is not { } scene || scene.width <= 0 || scene.height <= 0)
            return tile;

        _pending = null;
        _next?.Texture?.dispose();
        var viewport = new Vector2(scene.width, scene.height);
        var impact = new Vector2((float)(layers.absX + request.X * layers.matA),
            (float)(layers.absY + request.Y * layers.matD));

        // render 的返回值是已经照明和调色的世界画面。复制到私有纹理，避免下帧被游戏重用。
        Texture? snapshot = null;
        try
        {
            var map = tile.innerTex;
            var flags = new ArrayObj { array = new HashlinkArray(HashlinkMarshal.Module.KnownTypes.Dynamic, 0) };
            flags.push(new TextureFlags.Target());
            snapshot = new Texture(map.width, map.height, flags, map.format, null);
            snapshot.set_filter(new Filter.Nearest());
            Copy.Class.run.Invoke(map, snapshot, null, null);
        }
        catch (Exception error)
        {
            snapshot?.dispose();
            snapshot = null;
            Warn(error);
        }

        _next = new Frame(request.Level, scene, snapshot, viewport, impact, request.CutCount,
            new Vector2((float)(layers.absX + xmin * layers.matA), (float)(layers.absY + ymin * layers.matD)),
            new Vector2((float)(tile.width * layers.matA), (float)(tile.height * layers.matD)),
            new Vector2((float)tile.u, (float)tile.v), new Vector2((float)tile.u2, (float)tile.v2));
        return tile;
    }

    public void Update()
    {
        if (_next is { } next)
        {
            _next = null;
            StopPlaying();
            _playing = next;
            try
            {
                CreateShards(next);
                _start = Stopwatch.GetTimestamp();
            }
            catch (Exception error)
            {
                StopPlaying();
                Warn(error);
            }
        }

        if (_playing is not { } frame || _pattern is not { } pattern || _backdrop is null)
            return;

        double elapsed = Stopwatch.GetElapsedTime(_start).TotalSeconds;
        double interval = Math.Min(MaxCutInterval, MaxSequenceTime / Math.Max(1, frame.CutCount - 1));
        double duration = HoldAfterLastCut + (frame.CutCount - 1) * interval;
        if (elapsed >= duration || frame.Level.game?.curLevel != frame.Level ||
            frame.Scene.width != frame.Viewport.X || frame.Scene.height != frame.Viewport.Y)
        {
            StopPlaying();
            return;
        }

        double fade = Math.Clamp((duration - elapsed) / 0.27, 0, 1);
        _backdrop.alpha = (frame.Texture is null ? 0.24 : 0.78) * fade;

        Span<Vector2> pushes = stackalloc Vector2[pattern.Cuts.Length];
        float spread = MathF.Min(frame.Viewport.X, frame.Viewport.Y) * 0.042f;
        for (int i = 0; i < pushes.Length; i++)
        {
            double opening = Math.Clamp((elapsed - i * interval - 0.018) / 0.27, 0, 1);
            pushes[i] = pattern.Cuts[i].Normal * (spread * (float)(opening * (2 - opening)));
        }

        foreach (var shard in _shards)
        {
            var motion = Vector2.Zero;
            for (int i = 0; i < pushes.Length; i++)
                motion += (shard.PositiveSides & (1 << i)) != 0 ? pushes[i] : -pushes[i];

            var position = shard.Center + motion;
            MoveShardLayer(shard.Face, position, fade);
            MoveShardLayer(shard.Strokes, position, fade);

            foreach (var edge in shard.Edges)
            {
                double age = elapsed - edge.CutIndex * interval;
                edge.Node.alpha = age < 0 ? 0 : 0.25 + 0.75 * Math.Clamp(1 - age / 0.19, 0, 1);
            }
        }
    }

    private static void MoveShardLayer(SceneObject node, Vector2 position, double alpha)
    {
        node.x = position.X;
        node.y = position.Y;
        node.alpha = alpha;
        // GameProxy writes x and y directly. Heaps must be told to recompute the transform.
        node.posChanged = true;
    }

    private void CreateShards(Frame frame)
    {
        var overlay = new SceneObject(null);
        _overlay = overlay;
        _backdrop = new Bitmap(Tile.Class.fromColor(0x081220, 1, 1, 1, null), overlay)
        {
            scaleX = frame.Viewport.X,
            scaleY = frame.Viewport.Y,
        };
        var snapshotTile = frame.Texture is null ? null : Tile.Class.fromTexture(frame.Texture);
        var faces = new SceneObject(overlay);
        var strokes = new SceneObject(overlay);
        _pattern = SlashPattern.Create(frame.Viewport, frame.Impact, frame.CutCount, Random.Shared);
        foreach (var piece in _pattern.Pieces)
            AddShard(faces, strokes, frame, snapshotTile, piece);

        frame.Scene.addChild(overlay);
    }

    private void AddShard(SceneObject faces, SceneObject strokes, Frame frame, Tile? snapshot,
        SlashPattern.Piece piece)
    {
        var vertices = piece.Vertices;
        var center = Vector2.Zero;
        foreach (var vertex in vertices)
            center += vertex.Position;
        center /= vertices.Count;

        var face = new SceneObject(faces);
        var slashLayer = new SceneObject(strokes);
        var fill = new Graphics(face);
        if (snapshot is not null)
            fill.tile = snapshot;

        int white = 0xFFFFFF;
        double opacity = snapshot is null ? 0.16 : 1;
        fill.beginFill(ref white, ref opacity);
        foreach (var point in vertices)
            AddVertex(fill, frame, center, point.Position, opacity);
        fill.endFill();

        // The slash is drawn along the exact polygon edge and moves with the cut face.
        var edges = new List<SlashEdge>();
        double scale = Math.Max(1, frame.Viewport.Y / 900);
        var previous = vertices[^1].Position;
        foreach (var vertex in vertices)
        {
            var a = previous - center;
            var b = vertex.Position - center;
            previous = vertex.Position;
            if (vertex.IncomingCut < 0)
                continue;

            var stroke = new SceneObject(slashLayer);
            var graphics = new Graphics(stroke);
            DrawStroke(graphics, a, b, 12 * scale, 0x0068D7, 0.20);
            DrawStroke(graphics, a, b, 5 * scale, 0x00AAFF, 0.60);
            DrawStroke(graphics, a, b, 1.7 * scale, 0xE8FDFF, 1);
            edges.Add(new SlashEdge(stroke, vertex.IncomingCut));
        }

        _shards.Add(new Shard(face, slashLayer, center, piece.PositiveSides, edges));
    }

    private static void DrawStroke(Graphics graphics, Vector2 a, Vector2 b, double width, int color, double alpha)
    {
        var delta = b - a;
        if (delta.LengthSquared() <= 1e-6f)
            return;

        var offset = Vector2.Normalize(new Vector2(-delta.Y, delta.X)) * (float)(width * 0.5);
        double r = ((color >> 16) & 255) / 255.0;
        double g = ((color >> 8) & 255) / 255.0;
        double blue = (color & 255) / 255.0;
        double u = 0;
        double v = 0;
        graphics.beginFill(ref color, ref alpha);
        graphics.addVertex(a.X - offset.X, a.Y - offset.Y, r, g, blue, alpha, ref u, ref v);
        graphics.addVertex(b.X - offset.X, b.Y - offset.Y, r, g, blue, alpha, ref u, ref v);
        graphics.addVertex(b.X + offset.X, b.Y + offset.Y, r, g, blue, alpha, ref u, ref v);
        graphics.addVertex(a.X + offset.X, a.Y + offset.Y, r, g, blue, alpha, ref u, ref v);
        graphics.endFill();
    }

    private static void AddVertex(Graphics graphics, Frame frame, Vector2 center, Vector2 point, double alpha)
    {
        var sample = Vector2.Clamp((point - frame.MapOrigin) / Vector2.Max(frame.MapSize, Vector2.One),
            Vector2.Zero, Vector2.One);
        var uv = frame.UvMin + sample * (frame.UvMax - frame.UvMin);
        double u = uv.X;
        double v = uv.Y;
        graphics.addVertex(point.X - center.X, point.Y - center.Y, 1, 1, 1, alpha, ref u, ref v);
    }

    private void StopPlaying()
    {
        _overlay?.remove();
        _overlay = null;
        _backdrop = null;
        _shards.Clear();
        _pattern = null;
        _playing?.Texture?.dispose();
        _playing = null;
    }

    private void Warn(Exception error)
    {
        if (_warned)
            return;

        _warned = true;
        logger.Warning(error, "地图碎裂特效初始化失败");
    }

    private sealed record RenderRequest(Level Level, double X, double Y, int CutCount);
    private sealed record Frame(Level Level, Scene Scene, Texture? Texture, Vector2 Viewport,
        Vector2 Impact, int CutCount, Vector2 MapOrigin, Vector2 MapSize, Vector2 UvMin, Vector2 UvMax);
    private sealed record Shard(SceneObject Face, SceneObject Strokes, Vector2 Center, int PositiveSides,
        List<SlashEdge> Edges);
    private sealed record SlashEdge(SceneObject Node, int CutIndex);
}

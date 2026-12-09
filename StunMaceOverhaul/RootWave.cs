using dc;
using dc.h2d;
using dc.pr;
using HaxeProxy.Runtime;

namespace StunMaceOverhaul;

internal sealed class RootWave
{
    private const double LifetimeFrames = 26;
    private const int OutlineColor = 0xB6FF75;
    private const int FillColor = 0x489B40;
    private const int CrestColor = 0xEBFFCE;
    private const int CircleSegments = 80;

    private readonly Graphics _graphics;
    private readonly double _radius;
    private double _age;

    public Level Level { get; }

    public RootWave(Level level, double x, double y, double radius)
    {
        Level = level;
        _radius = radius;
        _graphics = new Graphics(null) { x = x, y = y, posChanged = true };
        level.scroller.addChildAt(_graphics, Const.Class.DP_ROOM_FRONT_HERO);
        Draw(0);
    }

    public bool Update(double frames)
    {
        if (frames <= 0)
            return true;
        _age += frames;
        if (_age >= LifetimeFrames)
            return false;

        Draw(_age / LifetimeFrames);
        return true;
    }

    private void Draw(double progress)
    {
        double fade = 1 - progress;
        _graphics.clear();
        _graphics.beginFill(Ref<int>.In(FillColor), Ref<double>.In(0.15 * fade));
        _graphics.lineStyle(Ref<double>.In(2), Ref<int>.In(OutlineColor), Ref<double>.In(0.8 * fade));
        _graphics.drawCircle(0, 0, _radius, Ref<int>.In(CircleSegments));
        _graphics.endFill();

        double crestRadius = _radius * (1 - 0.82 * fade * fade);
        _graphics.lineStyle(Ref<double>.In(8 * fade + 1), Ref<int>.In(OutlineColor), Ref<double>.In(0.28 * fade));
        _graphics.drawCircle(0, 0, crestRadius, Ref<int>.In(CircleSegments));
        _graphics.lineStyle(Ref<double>.In(2), Ref<int>.In(CrestColor), Ref<double>.In(0.95 * fade));
        _graphics.drawCircle(0, 0, crestRadius, Ref<int>.In(CircleSegments));
    }

    public void Remove() => _graphics.remove();
}

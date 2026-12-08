namespace UltiMacro.Engine;

/// <summary>Turns a macro's 0-100 imperfection level into variation in timing, aim and movement. At 0 everything is exact.</summary>
public sealed class Humanizer
{
    private readonly Random _rng;
    private readonly double _level;

    public Humanizer(int imperfection, Random? rng = null)
    {
        _level = Math.Clamp(imperfection, 0, 100) / 100.0;
        _rng = rng ?? Random.Shared;
    }

    public bool Active => _level > 0;

    /// <summary>Varies a duration by up to ±35 % at full imperfection.</summary>
    public int Time(int ms) =>
        !Active || ms <= 0 ? ms : Math.Max(1, (int)Math.Round(ms * (1 + 0.35 * _level * Signed())));

    /// <summary>How long a button or key stays down.</summary>
    public int Hold() => Active ? 10 + (int)(_level * _rng.Next(30, 90)) : 10;

    /// <summary>Shifts a click target by up to 4 px, biased towards the centre.</summary>
    public (int X, int Y) Aim(int x, int y)
    {
        if (!Active) return (x, y);
        double radius = 4 * _level;
        return (x + (int)Math.Round(radius * (Signed() + Signed()) / 2), y + (int)Math.Round(radius * (Signed() + Signed()) / 2));
    }

    /// <summary>Sideways bow of a movement, as a signed fraction of its length.</summary>
    public double Curve() => Active ? 0.18 * _level * Signed() : 0;

    /// <summary>Progress along a movement: constant speed when exact, accelerate-then-settle otherwise.</summary>
    public double Ease(double t) => Active ? t * t * (3 - 2 * t) : t;

    private double Signed() => _rng.NextDouble() * 2 - 1;
}

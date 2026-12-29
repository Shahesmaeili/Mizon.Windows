using System.Numerics;
using Mizon.Windows.Features.Music.Suggestions;

// All state is local to the panel, including the release spring and tear gate.
internal sealed class StartCloudFrame
{
    private readonly MusicCloudActivity activity = new();
    private readonly MusicCloudProjection.Dot[] dots = new MusicCloudProjection.Dot[MusicCloudProjection.Count];
    private MusicCloudTearGate gate;
    private MusicCloudSpring spring;
    private MusicSuggestionPull pull;
    private Vector2 origin, tip, rest, resisted;
    private double burst = -1;
    private bool illuminated;
    private double fadeStart, fadeFrom = .42;
    private int selected = -1;
    private int side;
    private float scale;
    private uint ink;
    private uint[] pixels = [];
    internal double Opacity { get; private set; } = .42;
    internal bool Tracking { get; private set; }
    private const double TearAnimationSeconds = MusicSuggestionPull.CollapseSeconds + MusicSuggestionPull.BurstSeconds;
    internal bool Torn => burst >= 0;
    internal double CardDelay(double now) => Torn ? Math.Max(0, MusicSuggestionPull.CollapseSeconds - (now - burst)) : 0;
    internal float Pan => (tip.X - origin.X) / (float)(MusicSuggestionPull.ActivationDistance * .68);
    internal float Strength => (float)pull.Strength;
    internal float Speed { get; private set; }
    internal float Size { get; private set; }
    internal float ReleaseStrength { get; private set; }
    internal bool Expanded(double now) => Tracking || activity.Motion.IsReturning(now) ||
        (Torn && now - burst < TearAnimationSeconds);

    internal bool Begin(Vector2 point, double now, bool reduced)
    {
        var node = MusicCloudProjection.FindNode(point, reduced ? 0 : now, reduced ? null : activity.Motion);
        if (node < 0) return false;
        selected = node;
        Tracking = true;
        burst = -1;
        pull = default;
        spring = default;
        origin = tip = point;
        gate.Begin(now);
        MusicCloudProjection.Project(dots, now, -1, default, -1, activity.Motion);
        activity.Motion.BeginGrab(node, dots[node].Point, now);
        return true;
    }

    internal void Move(Vector2 point, double now)
    {
        if (!Tracking) return;
        tip = Vector2.Clamp(point, new(-364), new(364));
        if (Torn) return;
        pull = MusicSuggestionPull.FromTranslation(point - origin);
        gate.Update(pull.Strength, now);
        spring.Retarget(pull.Offset, now);
    }

    internal bool Release(double now)
    {
        if (!Tracking) return false;
        TryTear(now, spring.At(now).Offset);
        Tracking = false;
        gate.End();
        ReleaseStrength = Math.Clamp(Strength + spring.At(now).Velocity.Length() / 1000, 0, 1);
        if (!Torn) activity.Motion.Release(now, spring.At(now));
        spring = default;
        pull = default;
        return Torn;
    }

    internal ReadOnlySpan<uint> Draw(double now, int width, int dips, bool dark, bool reduced)
    {
        var motion = activity.Motion;
        Speed = Math.Clamp(spring.At(now).Velocity.Length() / 810, 0, 1);
        Size = (float)((MusicCloudProjection.ProjectionRadius(now, motion.Energy) - 38) / 13);
        var offset = spring.At(now).Offset;
        TryTear(now, offset);
        var age = Torn ? now - burst : -1;
        Span<Vector3> rests = stackalloc Vector3[MusicCloudProjection.Count];
        var computed = !reduced && motion.Advance(now, age is > 0 and < MusicSuggestionPull.CollapseSeconds ? 1 : pull.Strength, offset, rests);
        MusicCloudProjection.Project(dots, reduced ? 0 : now, reduced ? -1 : selected, offset, age,
            reduced ? null : motion, computed ? rests : default);
        if (!reduced) activity.Advance(now, age, rest, resisted, Tracking || Torn ? tip : null, dots, TearAnimationSeconds);
        var compression = reduced ? 0 : MusicCloudRecovery.Compression(age);
        var tension = reduced ? 0 : motion.Tension;
        var energy = reduced ? 0 : Math.Max(tension, motion.Energy);
        var level = energy + (1 - energy) * compression;
        var ambient = (dark ? .058 : .054) * (1 + .52 * Math.Sin((reduced ? 0 : now) * (Math.Tau / 1.4)));
        var lit = Tracking || tension > .01 || age is >= 0 and < MusicSuggestionPull.ExpandedSeconds;
        if (lit != illuminated)
        {
            illuminated = lit;
            fadeStart = now;
            fadeFrom = Opacity;
        }
        var progress = reduced ? 1 : Math.Clamp((now - fadeStart) / (lit ? .2 : .55), 0, 1);
        Opacity = fadeFrom + ((lit ? 1 : .42) - fadeFrom) * MusicCloudRecovery.EaseInOut(progress);
        side = width;
        scale = (float)width / dips;
        ink = dark ? 0x01010101u : 0x01000000u;
        if (pixels.Length != width * width) pixels = new uint[width * width];
        else Array.Clear(pixels);
        Glow(default, (57 + 16 * level) * (1 - .63 * compression),
            ambient + ((dark ? .313 : .263) - ambient) * level + (dark ? .055 : .046) * tension * tension * tension + .32 * compression, level);
        var radius = 3 * (1.065 + .085 * (motion.Grabbed >= 0 ? 1 : Math.Min(1, 2 * level)));
        foreach (var dot in dots) Glow(dot.Point, dot.Radius * radius, dot.Opacity);
        if (reduced) return pixels;
        if (motion.Grabbed >= 0)
        {
            var dot = dots[motion.Grabbed];
            Line(dot.Rest, dot.Point, .45, motion.Phase);
            Glow(dot.Point, 14, .7);
        }
        foreach (var strike in activity.Strikes)
        {
            var elapsed = now - strike.Birth;
            Line(dots[strike.Source].Point, dots[strike.Target].Point, .6 * Math.Exp(-elapsed * 10), strike.Seed);
            if (strike.Echo >= 0 && elapsed >= strike.Echo)
                Line(dots[strike.Target].Point, dots[strike.EchoTarget].Point, .5 * Math.Exp((strike.Echo - elapsed) * 10), strike.Seed + 12);
        }
        foreach (var mote in activity.Motes)
        {
            var t = now - mote.Birth;
            if (t >= 0 && t < mote.Life)
                Glow(mote.PositionAtDecay(Math.Exp(-t * MusicCloudActivity.Mote.Drag)), mote.Radius * 3, mote.Opacity * (1 - t / mote.Life));
        }
        var shock = age - MusicCloudShockwave.Delay;
        if (shock is >= 0 and < MusicCloudShockwave.Duration)
        {
            var radiusNow = (float)MusicCloudShockwave.Radius(shock);
            var gain = MusicCloudShockwave.Gain(shock);
            var steps = (int)(Math.Tau * radiusNow);
            for (var i = 0; i < steps; i++)
            {
                var (sin, cos) = MathF.SinCos(i * MathF.Tau / steps);
                Glow(new(cos * radiusNow, sin * radiusNow), 4, .45 * gain);
            }
        }
        if (activity.Burst is { } wave)
        {
            var alpha = MusicCloudRecovery.BurstOpacity(wave.Age);
            foreach (var mote in wave.Motes)
                if (wave.Age >= mote.Delay && wave.Age < mote.Delay + mote.Life)
                    Glow(mote.Position, mote.Size * 3, alpha * mote.Shade);
            foreach (var trail in wave.Filaments)
                if (!trail.Finished && wave.Age >= trail.Start) Glow(trail.Position, trail.Width * 4, alpha * trail.Shade);
        }
        return pixels;
    }

    private void TryTear(double now, Vector2 offset)
    {
        if (!gate.TrySample(now)) return;
        var motion = activity.Motion;
        MusicCloudProjection.Project(dots, now, selected, offset, -1, motion);
        rest = dots[selected].Rest;
        resisted = dots[selected].Point;
        motion.EndGrab();
        burst = now;
        spring.Retarget(default, now);
        pull = default;
    }

    private void Line(Vector2 start, Vector2 end, double alpha, double phase)
    {
        if (alpha < .01) return;
        var n = Math.Max(1, (int)Vector2.Distance(start, end));
        for (int i = 0; i <= n; i++)
        {
            var p = Vector2.Lerp(start, end, (float)i / n);
            p.Y += (float)(Math.Sin(phase + 8d * i / n) * Math.Sin(Math.PI * i / n) * 2);
            Glow(p, 2, alpha);
        }
    }

    private void Glow(Vector2 p, double radius, double opacity, double field = -1)
    {
        if (opacity <= 0 || radius <= 0) return;
        ReadOnlySpan<float> dot = [1,.78f,.368f,.105f,.018f,.009f,0];
        ReadOnlySpan<float> quiet = [1,1,.98f,.86f,.73f,.60f,.405f,.21f,.07f,0];
        ReadOnlySpan<float> held = [0,.06f,.14f,.14f,.18f,.23f,.225f,.12f,.045f,0];
        var c = p * scale + new Vector2(side * .5f - .5f);
        var r = (float)radius * scale;
        var right = Math.Min(side - 1, (int)(c.X + r));
        var bottom = Math.Min(side - 1, (int)(c.Y + r));
        for (var y = Math.Max(0, (int)(c.Y - r)); y <= bottom; y++)
        for (var x = Math.Max(0, (int)(c.X - r)); x <= right; x++)
        {
            var d = Vector2.Distance(new(x, y), c) / r;
            if (d >= 1) continue;
            var index = field < 0 ? d * 6 : d <= .5f ? d * 10 : d < .78f ? 5 + (d - .5f) / .14f : d < .9f ? 7 + (d - .78f) / .12f : 8 + (d - .9f) * 10;
            var i = Math.Min((int)index, field < 0 ? 5 : 8);
            var f = index - i;
            var gain = field < 0 ? float.Lerp(dot[i], dot[i + 1], f) :
                float.Lerp(float.Lerp(quiet[i], quiet[i + 1], f), float.Lerp(held[i], held[i + 1], f), (float)field);
            ref var pixel = ref pixels[y * side + x];
            var prior = pixel >> 24;
            pixel = ink * (uint)Math.Clamp(prior + (255 - prior) * gain * opacity + .5, 0, 255);
        }
    }
}

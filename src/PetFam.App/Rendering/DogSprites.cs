using System.Diagnostics;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using PetFam.Core.Pets;
using SkiaSharp;

namespace PetFam.Desktop.Rendering;

/// <summary>
/// The dogs as drawn on their character sheets, moved like a paper puppet. Each breed has eleven pictures cut from
/// its sheet by build/cut-dog-sheets.py: standing seen from five sides, sitting, walking, asleep and three faces.
/// The pet's heading picks the side and its animation the picture; the picture is then laid on a grid and the grid
/// is bent every frame, so the legs step, the head nods and tilts, the chest breathes and the tail end wags, all
/// without changing a pixel of the drawing. Changing to another picture is a quick pinch-and-swap, like turning a puppet on its stick.
/// A breed without pictures (and every cat) is drawn by the 3D renderer instead.
/// </summary>
public static class DogSprites
{
    /// <summary>PETFAM_DOGS=3d draws the dogs with the 3D renderer again.</summary>
    private static readonly bool Off = Environment.GetEnvironmentVariable("PETFAM_DOGS") == "3d";

    /// <summary>Every sheet is cut so that its front view is this many pixels tall.</summary>
    private const double FrontHeight = 240;

    /// <summary>The grid laid over a picture.</summary>
    private const int Cols = 40, Rows = 32;

    private static readonly ushort[] Indices = BuildIndices();

    /// <summary>One leg as it stands in the picture: the pixel columns it covers.</summary>
    private readonly record struct Leg(float Left, float Right);

    private sealed class Sprite
    {
        public required string View;
        public required SKShader Shader;
        public required SKPoint[] Tex;
        public required int W, H;
        public required double FootX;
        /// <summary>Where the legs leave the body and where they touch the ground (pixel rows), and the legs.</summary>
        public float LegTop, Bottom;
        public Leg[] Legs = Array.Empty<Leg>();
        /// <summary>Which way the drawing faces: +1 right, -1 left, 0 towards or away from the viewer.</summary>
        public int Dir;
    }

    private static readonly Dictionary<string, Dictionary<string, Sprite>?> Breeds = new();
    private static Dictionary<string, List<(string View, double Foot)>>? _index;

    private sealed class State
    {
        public bool Started;
        public long Ticks;
        public string FaceView = "front";      // the standing view last chosen (for the hysteresis)
        public bool FaceFlip;
        public Sprite? Shown, Before;          // the picture on screen and the one it is fading from
        public bool ShownFlip, BeforeFlip;
        public double Fade = 1;                // 0 → 1 while fading from Before to Shown
        public double Walk;                    // 0 standing … 1 walking, eased
        public double Phase;                   // stride phase, radians
        public double Lean, Sway, Nod, Wag;    // eased targets
    }

    private static readonly ConditionalWeakTable<Pet, State> States = new();

    public static bool Has(Pet pet) => !Off && pet.Species == PetSpecies.Dog && Load(pet.Breed.Id) is not null;

    // ------------------------------------------------------------------ loading

    private static Dictionary<string, Sprite>? Load(string breed)
    {
        lock (Breeds)
        {
            if (Breeds.TryGetValue(breed, out var known)) return known;
            Dictionary<string, Sprite>? set = null;
            try
            {
                _index ??= ReadIndex();
                if (_index.TryGetValue(breed, out var views))
                {
                    set = new Dictionary<string, Sprite>();
                    foreach (var (view, foot) in views)
                    {
                        using var s = AssetLoader.Open(new Uri($"avares://PetFam/Assets/Dogs/{breed}/{view}.png"));
                        using var bitmap = SKBitmap.Decode(s) ?? throw new InvalidDataException(view + ".png is not a picture");
                        set[view] = Rig(view, bitmap, foot);
                    }
                    if (!set.ContainsKey("front")) set = null;
                }
            }
            catch (Exception ex)
            {
                AppLog.Write($"Dog pictures for {breed} could not be loaded, drawing it in 3D: {ex.Message}");
                set = null;
            }
            return Breeds[breed] = set;
        }
    }

    private static Dictionary<string, List<(string, double)>> ReadIndex()
    {
        var index = new Dictionary<string, List<(string, double)>>();
        using var s = AssetLoader.Open(new Uri("avares://PetFam/Assets/Dogs/index.txt"));
        using var reader = new StreamReader(s);
        while (reader.ReadLine() is { } line)
        {
            // breed view width height foot-x (a share of the width)
            var p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (p.Length < 5) continue;
            if (!index.TryGetValue(p[0], out var list)) index[p[0]] = list = new List<(string, double)>();
            list.Add((p[1], double.Parse(p[4], System.Globalization.CultureInfo.InvariantCulture)));
        }
        return index;
    }

    /// <summary>Reads the picture's outline to find its legs, so they can be made to step.</summary>
    private static Sprite Rig(string view, SKBitmap bitmap, double footX)
    {
        int w = bitmap.Width, h = bitmap.Height;
        var image = SKImage.FromBitmap(bitmap);
        var tex = new SKPoint[(Cols + 1) * (Rows + 1)];
        for (var r = 0; r <= Rows; r++)
        for (var c = 0; c <= Cols; c++)
            tex[r * (Cols + 1) + c] = new SKPoint(w * c / (float)Cols, h * r / (float)Rows);
        var sprite = new Sprite
        {
            View = view, Shader = image.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp), Tex = tex, W = w, H = h,
            FootX = footX, Bottom = h, LegTop = h,
            Dir = view switch { "side" or "walk" or "back34" => 1, "front34" => -1, _ => 0 },
        };
        if (view is not ("front" or "front34" or "side" or "back34" or "back")) return sprite;

        // Solid runs of each row, from the ground up. The legs end where one run spans the body.
        List<Leg> Runs(int y)
        {
            var runs = new List<Leg>();
            var start = -1;
            for (var x = 0; x <= w; x++)
            {
                var solid = x < w && bitmap.GetPixel(x, y).Alpha > 128;
                if (solid && start < 0) start = x;
                if (!solid && start >= 0)
                {
                    if (x - start >= 5) runs.Add(new Leg(start, x));
                    start = -1;
                }
            }
            return runs;
        }

        var bottom = h - 1;
        while (bottom > h / 2 && Runs(bottom).Count == 0) bottom--;
        var top = bottom;
        var limit = (int)(h * 0.62);
        while (top > limit)
        {
            var runs = Runs(top);
            if (runs.Count == 1 && runs[0].Right - runs[0].Left > w * 0.4) break;
            top--;
        }
        var legH = bottom - top;
        if (legH < h * 0.05) return sprite;
        var legs = Runs(bottom - (int)(legH * 0.4));
        if (legs.Count == 0) return sprite;
        sprite.Bottom = bottom + 1;
        sprite.LegTop = top;
        sprite.Legs = legs.ToArray();
        return sprite;
    }

    private static ushort[] BuildIndices()
    {
        var idx = new ushort[Cols * Rows * 6];
        var n = 0;
        for (var r = 0; r < Rows; r++)
        for (var c = 0; c < Cols; c++)
        {
            var a = (ushort)(r * (Cols + 1) + c);
            var b = (ushort)(a + 1);
            var d = (ushort)(a + Cols + 1);
            var e = (ushort)(d + 1);
            idx[n++] = a; idx[n++] = b; idx[n++] = d;
            idx[n++] = b; idx[n++] = e; idx[n++] = d;
        }
        return idx;
    }

    /// <summary>Model units per picture pixel: the front view stands as tall as the 3D dog of this breed and age.</summary>
    private static double UnitsPerPixel(Pet pet) => PetRenderer.StandingHeight(pet) * 1.12 / FrontHeight;

    // ------------------------------------------------------------------ the pose

    /// <summary>How the grid is bent this frame. Lengths are picture pixels, angles degrees.</summary>
    private struct Bend
    {
        public double Walk, Phase;          // how much the legs step (0..1.5) and where in the stride they are
        public double Bob;                  // the body rises, the feet stay down
        public double Breath;               // share of the height the chest rises
        public double Sway;                 // the top leans sideways, the feet stay put (pixels at the top)
        public double Nod;                  // the head turns about the neck: down in a side view, a tilt from the front
        public double HeadX, HeadY;         // the head shifts
        public double Wag;                  // the tail end (or the hips) swings
    }

    /// <summary>
    /// Draws the dog with its feet at (footX, footY), in sprite-box model units. <paramref name="squash"/> is the
    /// cartoon squash and stretch the animator worked out (along the body, up, across).
    /// </summary>
    public static void Paint(DrawingContext ctx, Pet pet, double footX, double footY, float[] squash, bool inside)
    {
        var set = Load(pet.Breed.Id)!;
        var st = States.GetValue(pet, _ => new State());
        var now = Stopwatch.GetTimestamp();
        var dt = !st.Started ? 0 : PetRenderer.FixedDt ?? Math.Clamp((now - st.Ticks) / (double)Stopwatch.Frequency, 0, 0.1);
        st.Ticks = now;
        var t = pet.AnimationTime;
        var anim = inside ? "sleep" : pet.Animation;
        var k = UnitsPerPixel(pet);
        var seed = (pet.Name.GetHashCode() & 0xFF) * 0.1;      // so two dogs do not breathe and wag in step

        // Peeking round a window: only the head shows, so draw the face, centred where the 3D head would be.
        if (pet.Peek is not null && pet.Perch is null && !inside && set.TryGetValue("curious", out var face))
        {
            var head = PetRenderer.HeadSpot(pet);
            var size = PetRenderer.DimsFor(pet).HeadR * 2.7 / face.H;
            var tilt = new Bend { Sway = 5 * Math.Sin(t * 1.6 + seed), Breath = 0.012 * Math.Sin(t * 2.4) };
            var m0 = Matrix.CreateTranslation(-face.W / 2.0, -face.H / 2.0) * Matrix.CreateScale(size, size)
                     * Matrix.CreateTranslation(footX + head.X, footY + head.Y);
            ctx.Custom(new Op(new[] { new Layer(face.Shader, Warp(face, tilt), face.Tex, 255) }, m0, null));
            st.Started = true;
            return;
        }

        // Which picture, whether to mirror it, and how it moves.
        var heading = ((pet.Heading % 360) + 360) % 360;
        var left = heading is > 90 and < 270;
        string view;
        bool flip;
        var bend = new Bend();
        double lean = 0, sx = 1, sy = 1, walk = 0, wag = 0, nod = 0, sway = 0;
        var shadow = 1.0;
        var phase = st.Phase;
        switch (anim)
        {
            case "sleep" or "doze" or "lie" or "wrestle" or "submit":
                (view, flip) = ("sleep", left);
                bend.Breath = 0.035 * Math.Sin(t * 1.5 + seed);                 // slow, deep breathing
                if (anim == "wrestle") sway = 6 * Math.Sin(t * 7);
                break;
            case "sit" or "peek" or "pant" or "yawn" or "petted" or "groom" or "scratch" or "knead" or "box":
                (view, flip) = ("sit", false);
                bend.Breath = anim == "pant" ? 0.02 * Math.Sin(t * 13) : 0.014 * Math.Sin(t * 2.2 + seed);
                nod = 2.5 * Math.Sin(t * 0.9 + seed) + 1.2 * Math.Sin(t * 2.3);  // the head never quite keeps still
                wag = 0.35 * Burst(t, seed);
                switch (anim)
                {
                    case "pant": bend.HeadY = 1.5 * Math.Sin(t * 13); wag = 0.6; break;
                    case "petted": nod = 6 * Math.Sin(t * 3.4); bend.HeadY = 3 + 1.5 * Math.Sin(t * 6.8); wag = 1; sy = 0.97; break;
                    case "scratch": nod = 5 + 4 * Math.Sin(t * 22); sway = 2 * Math.Sin(t * 22); break;
                    case "groom": nod = 7 * Math.Sin(t * 3); bend.HeadY = 5 + 2 * Math.Sin(t * 6); break;
                    case "yawn": bend.HeadY = -5 * Math.Sin(Math.Min(t, 2.0) / 2.0 * Math.PI); break;
                    case "knead" or "box": sway = 4 * Math.Sin(t * 8); break;
                }
                break;
            case "carried":
                (view, flip) = ("front", false);
                lean = 8 * Math.Sin(t * 3.2);
                walk = 0.6;
                phase = t * 6;                                                  // the legs dangle and paddle
                shadow = 0;
                break;
            default:
                (view, flip) = Facing(st, heading);
                var side = view == "side";
                var front = view is "front" or "back";
                var moving = anim is "walk" or "run" or "stalk" or "swim";
                bend.Breath = 0.012 * Math.Sin(t * 2.4 + seed);
                if (moving)
                {
                    // Steps come with the ground covered, so the feet do not slide.
                    var run = anim == "run";
                    var stride = PetRenderer.DimsFor(pet).BodyLen * (run ? 0.38 : 0.25) * 2;
                    phase = pet.Motion.Distance > 0 && anim != "swim" ? pet.Motion.Distance / stride * Math.PI : st.Phase + dt * (run ? 15 : 9);
                    walk = run ? 1.45 : anim == "stalk" ? 0.7 : 1;
                    var twice = 0.5 - 0.5 * Math.Cos(phase * 2);                // two footfalls to a stride
                    bend.Bob = twice * (run ? 9 : 4);
                    if (front) sway = (run ? 7 : 5) * Math.Sin(phase);          // a waddle from side to side
                    else lean = (run ? 4 : 0) + 1.3 * Math.Sin(phase * 2 + 0.8);
                    nod = front ? 3 * Math.Sin(phase - 0.5) : -2.2 * Math.Sin(phase * 2 + 1.4);
                    if (run) sx = 1.03;
                    wag = run ? 0.3 : 0.6;
                }
                else
                {
                    nod = 2.2 * Math.Sin(t * 0.8 + seed) + 1.0 * Math.Sin(t * 2.1);
                    wag = 0.7 * Burst(t, seed);
                    switch (anim)
                    {
                        case "shake": sway = 6 * Math.Sin(t * 30); nod = -7 * Math.Sin(t * 30); wag = 1; break;
                        case "wiggle": wag = 1.6; sway = 2 * Math.Sin(t * 15); break;
                        case "dig": walk = 0.9; phase = t * 16; lean = 7; nod = 10 + 3 * Math.Sin(t * 16); wag = 0.8; break;
                        case "eat" or "sniff":
                            nod = front ? 0 : 22 + 4 * Math.Sin(t * 9);
                            bend.HeadY = front ? 9 + 3 * Math.Sin(t * 9) : 0;
                            lean = front ? 0 : 5;
                            wag = 0.8;
                            break;
                        case "playbow" or "stretch": lean = 13; nod = -12; sy = 0.95; wag = anim == "playbow" ? 1.6 : 0; break;
                        case "hiss" or "startle" or "standover": sy = 1.05; wag = 0; nod = -4; break;
                        case "pounce" or "bat": lean = -6; nod = -5; wag = 1; break;
                    }
                }
                break;
        }
        if (!set.TryGetValue(view, out var sprite)) sprite = set["front"];

        // Everything eases to where it is going, so starting, stopping and changing what it does are never a jump.
        var first = !st.Started;
        st.Started = true;
        st.Walk = Ease(st.Walk, walk, 9, dt, first);
        st.Lean = Ease(st.Lean, lean, 10, dt, first);
        st.Sway = Ease(st.Sway, sway, 14, dt, first);
        st.Nod = Ease(st.Nod, nod, 12, dt, first);
        st.Wag = Ease(st.Wag, wag, 6, dt, first);
        st.Phase = phase;
        bend.Walk = st.Walk;
        bend.Phase = phase;
        bend.Sway = st.Sway;
        bend.Nod = st.Nod;
        bend.Wag = st.Wag * 5.5 * Math.Sin(t * 15 + seed);
        if (st.Walk < 0.02) bend.Bob = 0;

        // Changing to another picture: the dog draws in, the picture is swapped at the narrowest moment, and it
        // fills out again, like a paper puppet turned on its stick. The two are mixed only for an instant.
        if (first || st.Shown is null) (st.Shown, st.ShownFlip, st.Fade) = (sprite, flip, 1);
        else if (st.Shown != sprite || st.ShownFlip != flip)
        {
            if (st.Fade >= 0.5 || st.Before is null)
            {
                (st.Before, st.BeforeFlip) = (st.Shown, st.ShownFlip);
                st.Fade = st.Fade < 1 ? 1 - st.Fade : 0;      // turning on while still filling out: no second pinch
            }
            (st.Shown, st.ShownFlip) = (sprite, flip);
        }
        st.Fade = Math.Min(1, st.Fade + dt / 0.2);
        var fading = st.Fade < 1 && st.Before is not null;
        if (fading)
        {
            var pinch = Math.Sin(st.Fade * Math.PI);
            var turn = st.Before!.Legs.Length > 0 && sprite.Legs.Length > 0;    // standing to standing: a turn
            if (turn) sx *= 1 - 0.2 * pinch;
            else sy *= 1 - 0.1 * pinch;
        }
        else st.Before = null;

        // Cartoon squash and stretch from the animator, and a hop into the air.
        sy *= squash[1];
        sx *= (squash[0] + squash[2]) / 2;
        var lift = (double)pet.Lift;
        var swim = anim == "swim";
        if (swim) shadow = 0;

        if (shadow > 0 && !inside)
        {
            // A soft shadow on the ground; it shrinks and fades as the dog leaves the floor.
            var away = Math.Clamp(1 - lift / 60.0, 0.35, 1);
            var rx = sprite.W * k * 0.4 * away;
            ctx.DrawEllipse(new SolidColorBrush(Color.FromArgb((byte)(70 * away), 20, 14, 10)), null,
                new Point(footX, footY + 1), rx, rx * 0.26);
        }

        // Swimming: the water hides everything below the chest.
        Rect? water = swim ? new Rect(footX - 400, footY - 400, 800, 400) : null;
        var sink = swim ? sprite.H * k * 0.42 + 2 * Math.Sin(t * 3) : 0;

        Matrix Place(Sprite s, bool mirrored)
        {
            // Feet at the origin: mirror, size, squash, lean about the feet, then put the feet on the ground.
            var facing = s.Dir == 0 ? 1 : s.Dir * (mirrored ? -1 : 1);
            return Matrix.CreateTranslation(-s.FootX * s.W, -s.Bottom)
                   * Matrix.CreateScale(mirrored ? -k : k, k)
                   * Matrix.CreateScale(sx, sy)
                   * Matrix.CreateRotation(st.Lean * facing * Math.PI / 180)
                   * Matrix.CreateTranslation(footX, footY - lift + sink);
        }

        var ops = new List<(Layer Layer, Matrix At)>(2);
        if (fading)
        {
            var old = (byte)(255 * (1 - Step(0.5, 0.62, st.Fade)));
            var fresh = (byte)(255 * Step(0.38, 0.5, st.Fade));
            if (old > 0) ops.Add((new Layer(st.Before!.Shader, Warp(st.Before, bend), st.Before.Tex, old), Place(st.Before, st.BeforeFlip)));
            if (fresh > 0) ops.Add((new Layer(sprite.Shader, Warp(sprite, bend), sprite.Tex, fresh), Place(sprite, flip)));
        }
        else ops.Add((new Layer(sprite.Shader, Warp(sprite, bend), sprite.Tex, 255), Place(sprite, flip)));
        foreach (var (layer, at) in ops)
            ctx.Custom(new Op(new[] { layer }, at, water));
    }

    /// <summary>Wagging comes in bursts: a few seconds on, a few off.</summary>
    private static double Burst(double t, double seed) => Smooth(Math.Clamp(Math.Sin(t * 0.7 + seed * 3) * 2 + 0.4, 0, 1));

    private static double Ease(double from, double to, double rate, double dt, bool snap) =>
        snap ? to : to + (from - to) * Math.Exp(-rate * dt);

    private static double Smooth(double x) => x <= 0 ? 0 : x >= 1 ? 1 : x * x * (3 - 2 * x);

    private static double Step(double a, double b, double x) => Smooth((x - a) / (b - a));

    /// <summary>The grid's corners for this frame, in picture pixels.</summary>
    private static SKPoint[] Warp(Sprite s, in Bend b)
    {
        var pts = new SKPoint[(Cols + 1) * (Rows + 1)];
        double w = s.W, h = s.H;
        var legs = s.Legs;
        var legH = s.Bottom - s.LegTop;
        var hasLegs = legs.Length > 0 && b.Walk > 0.001;
        var sleeping = s.View == "sleep";

        // How far each leg's foot is from where it stands: forward and back along the way the dog faces, and up.
        Span<double> footX = stackalloc double[legs.Length];
        Span<double> footY = stackalloc double[legs.Length];
        if (hasLegs)
        {
            var reach = Math.Min(legH * 0.5, 17) * (s.Dir == 0 ? 0 : s.View == "side" ? 1 : 0.6);
            var raise = Math.Min(legH * (s.Dir == 0 ? 0.42 : 0.3), 13);
            for (var i = 0; i < legs.Length; i++)
            {
                var p = b.Phase + (i % 2) * Math.PI;                    // neighbouring legs step in turn
                footX[i] = s.Dir * reach * Math.Cos(p) * b.Walk;
                footY[i] = -raise * Math.Max(0, -Math.Sin(p)) * Math.Min(b.Walk, 1.2);
            }
        }

        // The head: where it is in the picture and the neck it turns about.
        var (pivotX, pivotY) = s.View switch
        {
            "side" or "walk" => (0.58 * w, 0.58 * h),
            "front34" => (0.42 * w, 0.6 * h),
            "back34" => (0.55 * w, 0.58 * h),
            _ => (0.5 * w, 0.62 * h),
        };
        var nod = b.Nod * (s.Dir == 0 ? 1 : s.Dir) * Math.PI / 180;
        var (cos, sin) = (Math.Cos(nod) - 1, Math.Sin(nod));

        for (var r = 0; r <= Rows; r++)
        for (var c = 0; c <= Cols; c++)
        {
            var x = w * c / Cols;
            var y = h * r / Rows;
            double u = x / w, v = y / h;
            double dx = 0, dy = 0;

            var head = sleeping ? 0 : s.View switch
            {
                "side" or "walk" => Step(0.36, 0.56, u) * (1 - Step(0.52, 0.72, v)),
                "front34" => (1 - Step(0.6, 0.8, u)) * (1 - Step(0.5, 0.7, v)),
                "back34" => Step(0.25, 0.45, u) * (1 - Step(0.45, 0.65, v)),
                _ => 1 - Step(0.45, 0.68, v),
            };
            // 0 on the body, 1 at the feet.
            var g = legH > 1 ? Smooth((y - s.LegTop) / legH) : 0;
            var up = Math.Max(0, s.Bottom - y);

            // Breathing: the chest rises and the sides draw in a touch; asleep, the middle swells.
            if (sleeping)
            {
                var belly = Math.Sin(Math.Clamp(u, 0, 1) * Math.PI);
                dy -= b.Breath * up * (0.4 + 0.6 * belly);
            }
            else
            {
                dy -= b.Breath * up;
                dx -= b.Breath * 0.5 * (x - w / 2) * (1 - g);
            }

            // The body rides up and down on the legs and leans; the feet stay where they stand.
            dy -= b.Bob * (1 - g);
            dx += b.Sway * (up / h);

            // The head turns about the neck.
            if (head > 0)
            {
                double rx = x - pivotX, ry = y - pivotY;
                dx += head * (cos * rx - sin * ry + b.HeadX);
                dy += head * (sin * rx + cos * ry + b.HeadY);
            }

            // The tail end swings: up and down seen from the side, the hips from side to side seen from the front.
            if (b.Wag != 0 && !sleeping)
            {
                if (s.Dir != 0)
                {
                    var fromTail = s.Dir > 0 ? u : 1 - u;
                    dy += (1 - Step(0.02, 0.3, fromTail)) * (1 - g) * (1 - head) * b.Wag;
                }
                else
                {
                    var hips = Math.Exp(-Math.Pow((v - 0.78) / 0.13, 2));
                    dx += hips * (1 - g * 0.8) * b.Wag * 0.6;
                }
            }

            // The legs step. Between two legs the grid follows both, so the belly between them stretches smoothly.
            if (hasLegs && g > 0)
            {
                double fx, fy;
                var i = 0;
                while (i < legs.Length - 1 && x > legs[i].Right) i++;
                if (x >= legs[i].Left || i == 0) (fx, fy) = (footX[i], footY[i]);
                else
                {
                    var gap = (x - legs[i - 1].Right) / Math.Max(1, legs[i].Left - legs[i - 1].Right);
                    gap = Math.Clamp(gap, 0, 1);
                    fx = footX[i - 1] + (footX[i] - footX[i - 1]) * gap;
                    fy = footY[i - 1] + (footY[i] - footY[i - 1]) * gap;
                }
                dx += fx * g;
                dy += fy * g;
            }

            pts[r * (Cols + 1) + c] = new SKPoint((float)(x + dx), (float)(y + dy));
        }
        return pts;
    }

    /// <summary>The standing view for a heading (degrees: 0 right, 90 towards the viewer, 180 left, 270 away).</summary>
    private static (string View, bool Flip) Facing(State st, double heading)
    {
        // Eight directions; the three-quarter pictures face left in front and right from behind, the side one right.
        // The picture changes a few degrees late, so a dog walking on the border between two does not flicker.
        static (string, bool) Of(int sector) => sector switch
        {
            0 => ("side", false), 1 => ("front34", true), 2 => ("front", false), 3 => ("front34", false),
            4 => ("side", true), 5 => ("back34", true), 6 => ("back", false), _ => ("back34", false),
        };
        var sector = (int)Math.Floor((heading + 22.5) / 45) % 8;
        var now = Of(sector);
        if ((st.FaceView, st.FaceFlip) == now) return now;
        if (st.Started)
            for (var s = 0; s < 8; s++)
            {
                if (Of(s) != (st.FaceView, st.FaceFlip)) continue;
                var off = Math.Abs(((heading - s * 45.0 + 540) % 360) - 180);
                if (off < 22.5 + 7) return (st.FaceView, st.FaceFlip);
            }
        st.FaceFlip = now.Item2;
        st.FaceView = now.Item1;
        return now;
    }

    // ------------------------------------------------------------------ drawing

    private sealed record Layer(SKShader Shader, SKPoint[] Points, SKPoint[] Tex, byte Alpha);

    /// <summary>Draws the bent grids with Skia (the drawing context has no call for a textured mesh).</summary>
    private sealed class Op : ICustomDrawOperation
    {
        private readonly Layer[] _layers;
        private readonly Matrix _at;
        private readonly Rect? _clip;

        public Op(Layer[] layers, Matrix at, Rect? clip) => (_layers, _at, _clip) = (layers, at, clip);

        public Rect Bounds => new(-300, -300, 900, 900);

        public bool HitTest(Point p) => false;

        public bool Equals(ICustomDrawOperation? other) => false;

        public void Dispose() { }

        public void Render(ImmediateDrawingContext context)
        {
            var feature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
            if (feature is null) return;
            using var lease = feature.Lease();
            var canvas = lease.SkCanvas;
            canvas.Save();
            if (_clip is { } clip) canvas.ClipRect(new SKRect((float)clip.X, (float)clip.Y, (float)clip.Right, (float)clip.Bottom));
            var m = new SKMatrix
            {
                ScaleX = (float)_at.M11, SkewY = (float)_at.M12, SkewX = (float)_at.M21, ScaleY = (float)_at.M22,
                TransX = (float)_at.M31, TransY = (float)_at.M32, Persp2 = 1,
            };
            canvas.Concat(ref m);
            using var paint = new SKPaint { IsAntialias = true, FilterQuality = SKFilterQuality.Medium };
            foreach (var layer in _layers)
            {
                paint.Shader = layer.Shader;
                paint.Color = new SKColor(255, 255, 255, layer.Alpha);
                canvas.DrawVertices(SKVertexMode.Triangles, layer.Points, layer.Tex, null, Indices, paint);
            }
            paint.Shader = null;
            canvas.Restore();
        }
    }
}

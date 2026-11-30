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
/// follows the 3D skeleton of the pet every frame (the same animation the cats use), so the legs step, the body
/// sits down and gets up and the head nods and turns, all without changing a pixel of the drawing. Changing to another picture is a quick pinch-and-swap, like turning a puppet on its stick.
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
        public double Sway;                    // eased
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

    /// <summary>
    /// How the grid is bent this frame: where the joints of the 3D skeleton have moved to, in picture pixels (x
    /// right, y down, in the unmirrored picture), plus a few touches the skeleton does not show from the side.
    /// </summary>
    private sealed class Bend
    {
        public Point Shoulder, Hip, Head;
        public double Pitch, Yaw;           // head turn, degrees
        public Point[] Feet = new Point[4];
        public double[] FootX = new double[4], FootNear = new double[4];
        public bool Rigged;                 // false: only the breathing below
        public double Breath;               // share of the height the chest rises
        public double Sway;                 // the top leans sideways, the feet stay put (pixels at the top)
        public double Wag;                  // the tail end (or the hips) swings
    }

    /// <summary>The heading each picture was drawn from (unmirrored).</summary>
    private static double Drawn(string view) => view switch
    {
        "side" or "walk" => 0, "front34" => 135, "back34" => 315, "back" => 270, _ => 90,
    };

    private static double Wrap(double deg) => ((deg + 540) % 360 + 360) % 360 - 180;

    /// <summary>
    /// Draws the dog with its feet at (footX, footY), in sprite-box model units. <paramref name="squash"/> is the
    /// cartoon squash and stretch the animator worked out (along the body, up, across). The 3D skeleton must have
    /// been posed for this frame (PetRenderer.BuildSdf): the picture follows it.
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

        // Which picture, and whether to mirror it. The skeleton says when the dog is down on its haunches.
        var heading = ((pet.Heading % 360) + 360) % 360;
        var left = heading is > 90 and < 270;
        var fold = PetRenderer.PuppetOf(pet, 0, 0, false)?.Fold ?? 0;
        string view;
        bool flip;
        double sx = 1, sy = 1, sway = 0;
        var shadow = 1.0;
        var lying = anim is "sleep" or "doze" or "lie" or "wrestle" or "submit";
        if (lying) (view, flip) = ("sleep", left);
        else if (anim == "carried") (view, flip, shadow) = ("front", false, 0);
        else if (fold > 0.5) (view, flip) = ("sit", false);
        else (view, flip) = Facing(st, heading);
        if (!set.TryGetValue(view, out var sprite)) sprite = set["front"];
        if (anim == "shake") sway = 6 * Math.Sin(t * 30);
        if (anim == "wrestle") sway = 6 * Math.Sin(t * 7);

        var first = !st.Started;
        st.Started = true;
        st.Sway = Ease(st.Sway, sway, 14, dt, first);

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

        // The picture follows the skeleton as it would look from where the picture was drawn, turned as far as the
        // dog has turned past that. So the head, back and feet shift against each other as it turns, as in 3D.
        Bend Follow(Sprite s, bool mirrored)
        {
            var b = new Bend { Sway = st.Sway };
            if (s.View == "sleep")
            {
                b.Breath = 0.035 * Math.Sin(t * 1.5 + seed);                    // slow, deep breathing
                return b;
            }
            var drawn = Drawn(s.View);
            var own = mirrored ? 180 - heading : heading;                       // the heading in the unmirrored picture
            var off = Wrap(own - drawn);
            var seen = s.View == "sit" ? drawn + 20 * Math.Sin(off * Math.PI / 180)
                : anim == "carried" ? drawn : drawn + Math.Clamp(off, -32, 32);
            if (PetRenderer.PuppetOf(pet, seen, drawn, s.View == "sit") is not { } p) return b;
            Point Px(Point m) => new(m.X / k, m.Y / k);
            b.Rigged = true;
            b.Shoulder = Px(p.Shoulder);
            b.Hip = Px(p.Hip);
            b.Head = Px(p.Head);
            b.Pitch = p.Pitch;
            b.Yaw = p.Yaw;
            b.FootX = p.FootX;
            b.FootNear = p.FootNear;
            // The drawn legs are stubbier than the skeleton has them: their steps are scaled down to fit.
            var legs = Math.Clamp((s.Bottom - s.LegTop) * k / (PetRenderer.DimsFor(pet).ShoulderH * 0.8), 0.35, 1);
            for (var i = 0; i < 4; i++) b.Feet[i] = new Point(p.Feet[i].X / k * legs, p.Feet[i].Y / k * legs);
            b.Breath = 0.008 * Math.Sin(t * 2.4 + seed);
            b.Wag = Math.Min(p.TailWag, 4.5) * 1.5 * Math.Sin(t * 15 + seed);
            return b;
        }

        Matrix Place(Sprite s, bool mirrored) =>
            // Feet at the origin: mirror, size, squash, then put the feet on the ground.
            Matrix.CreateTranslation(-s.FootX * s.W, -s.Bottom)
            * Matrix.CreateScale(mirrored ? -k : k, k)
            * Matrix.CreateScale(sx, sy)
            * Matrix.CreateTranslation(footX, footY - lift + sink);

        if (fading)
        {
            var old = (byte)(255 * (1 - Step(0.5, 0.62, st.Fade)));
            var fresh = (byte)(255 * Step(0.38, 0.5, st.Fade));
            if (old > 0)
                ctx.Custom(new Op(new[] { new Layer(st.Before!.Shader, Warp(st.Before, Follow(st.Before, st.BeforeFlip)), st.Before.Tex, old) }, Place(st.Before, st.BeforeFlip), water));
            if (fresh > 0)
                ctx.Custom(new Op(new[] { new Layer(sprite.Shader, Warp(sprite, Follow(sprite, flip)), sprite.Tex, fresh) }, Place(sprite, flip), water));
        }
        else ctx.Custom(new Op(new[] { new Layer(sprite.Shader, Warp(sprite, Follow(sprite, flip)), sprite.Tex, 255) }, Place(sprite, flip), water));
    }

    private static double Ease(double from, double to, double rate, double dt, bool snap) =>
        snap ? to : to + (from - to) * Math.Exp(-rate * dt);

    private static double Smooth(double x) => x <= 0 ? 0 : x >= 1 ? 1 : x * x * (3 - 2 * x);

    private static double Step(double a, double b, double x) => Smooth((x - a) / (b - a));

    /// <summary>The corners of the grid for this frame, in picture pixels.</summary>
    private static SKPoint[] Warp(Sprite s, Bend b)
    {
        var pts = new SKPoint[(Cols + 1) * (Rows + 1)];
        double w = s.W, h = s.H;
        var legs = s.Legs;
        var legH = s.Bottom - s.LegTop;
        var sleeping = s.View == "sleep";
        var sitting = s.View == "sit";

        // Each drawn leg follows the foot of the skeleton that stands nearest to it across the picture; where two
        // feet stand behind one another (seen from the front), the one nearer the viewer.
        Span<Point> foot = stackalloc Point[legs.Length];
        var stepping = b.Rigged && legs.Length > 0;
        if (stepping)
        {
            double lo = legs[0].Left, hi = legs[^1].Right;
            double rlo = b.FootX.Min(), rhi = b.FootX.Max(), nlo = b.FootNear.Min(), nhi = b.FootNear.Max();
            for (var i = 0; i < legs.Length; i++)
            {
                var at = ((legs[i].Left + legs[i].Right) / 2 - lo) / Math.Max(1, hi - lo);
                var best = 0;
                var cost = double.MaxValue;
                for (var j = 0; j < 4; j++)
                {
                    var c = Math.Abs((b.FootX[j] - rlo) / Math.Max(0.01, rhi - rlo) - at)
                            - 0.15 * (b.FootNear[j] - nlo) / Math.Max(0.01, nhi - nlo);
                    if (c < cost) (cost, best) = (c, j);
                }
                // A stubby leg can only reach so far before it is drawn out into a spike.
                foot[i] = new Point(Math.Clamp(b.Feet[best].X, -0.6 * legH, 0.6 * legH), Math.Clamp(b.Feet[best].Y, -0.5 * legH, 0.12 * legH));
            }
        }

        // The head: where it is in the picture and the neck it turns about. It moves a little less than the head of
        // the skeleton (the drawn head is far bigger), and never down through the floor.
        var (pivotX, pivotY) = s.View switch
        {
            "side" or "walk" => (0.58 * w, 0.58 * h),
            "front34" => (0.42 * w, 0.6 * h),
            "back34" => (0.55 * w, 0.58 * h),
            _ => (0.5 * w, 0.62 * h),
        };
        var headX = b.Shoulder.X + Math.Clamp((b.Head.X - b.Shoulder.X) * 0.55, -0.07 * w, 0.07 * w);
        var headY = b.Shoulder.Y + Math.Clamp((b.Head.Y - b.Shoulder.Y) * 0.55, -0.08 * h, 0.11 * h);
        // Seen from the side the head nods about the neck; seen from the front (or behind) it turns, which shows
        // as the face sliding across.
        var nod = s.Dir == 0 ? 0 : Math.Clamp(b.Pitch * 0.4, -12, 14) * s.Dir * Math.PI / 180;
        var (cos, sin) = (Math.Cos(nod) - 1, Math.Sin(nod));
        if (s.Dir == 0) headX += Math.Sin(Math.Clamp(b.Yaw, -50, 50) * Math.PI / 180) * 0.09 * w * (s.View == "back" ? -1 : 1);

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

            // The trunk follows the shoulders at its front end and the hips at its rear.
            if (b.Rigged)
            {
                var front = s.View switch
                {
                    "side" or "walk" => Math.Clamp((u - 0.2) / 0.42, 0, 1),
                    "front34" => Math.Clamp((0.74 - u) / 0.4, 0, 1),
                    "back34" => Math.Clamp((u - 0.25) / 0.4, 0, 1),
                    "back" => 0.25,
                    "sit" => 1 - Step(0.62, 0.92, v),
                    _ => 0.75,
                };
                dx += b.Hip.X + (b.Shoulder.X - b.Hip.X) * front;
                dy += b.Hip.Y + (b.Shoulder.Y - b.Hip.Y) * front;
                if (sitting)
                {
                    // Sitting, the seat stays on the ground.
                    var seat = Step(0.78, 1, v);
                    dx *= 1 - seat;
                    dy *= 1 - seat;
                }
            }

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
            dx += b.Sway * (up / h);

            // The head goes where the head of the skeleton goes, and turns about the neck.
            if (head > 0 && b.Rigged)
            {
                double rx = x - pivotX, ry = y - pivotY;
                dx += head * (headX - dx + cos * rx - sin * ry);
                dy += head * (headY - dy + sin * rx + cos * ry);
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

            // The legs: at the top they go with the body, at the bottom with the feet of the skeleton. Between two
            // legs the grid follows both, so the belly between them stretches smoothly.
            if (stepping && g > 0)
            {
                Point f;
                var i = 0;
                while (i < legs.Length - 1 && x > legs[i].Right) i++;
                if (x >= legs[i].Left || i == 0) f = foot[i];
                else
                {
                    var gap = Math.Clamp((x - legs[i - 1].Right) / Math.Max(1, legs[i].Left - legs[i - 1].Right), 0, 1);
                    f = new Point(foot[i - 1].X + (foot[i].X - foot[i - 1].X) * gap, foot[i - 1].Y + (foot[i].Y - foot[i - 1].Y) * gap);
                }
                dx += (f.X - dx) * g;
                dy += (f.Y - dy) * g;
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

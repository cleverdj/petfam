using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using PetFam.Core.Pets;

namespace PetFam.Desktop.Rendering;

/// <summary>
/// The dogs as drawn on their character sheets. Each breed has eleven pictures cut from its sheet by
/// build/cut-dog-sheets.py: standing seen from five sides, sitting, walking, asleep and three faces. The pet's
/// heading picks the side, its animation the picture, and a little bob, sway and squash make it move.
/// A breed without pictures (and every cat) is drawn by the 3D renderer instead.
/// </summary>
public static class DogSprites
{
    /// <summary>PETFAM_DOGS=3d draws the dogs with the 3D renderer again.</summary>
    private static readonly bool Off = Environment.GetEnvironmentVariable("PETFAM_DOGS") == "3d";

    /// <summary>Every sheet is cut so that its front view is this many pixels tall.</summary>
    private const double FrontHeight = 240;

    private sealed record Sprite(Bitmap Image, double FootX);

    private static readonly Dictionary<string, Dictionary<string, Sprite>?> Breeds = new();
    private static Dictionary<string, List<(string View, double Foot)>>? _index;

    private sealed class State
    {
        public string View = "front";
        public bool Flip;
    }

    private static readonly ConditionalWeakTable<Pet, State> States = new();

    public static bool Has(Pet pet) => !Off && pet.Species == PetSpecies.Dog && Load(pet.Breed.Id) is not null;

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
                        set[view] = new Sprite(new Bitmap(s), foot);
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

    /// <summary>Model units per picture pixel: the front view stands as tall as the 3D dog of this breed and age.</summary>
    private static double UnitsPerPixel(Pet pet) => PetRenderer.StandingHeight(pet) * 1.12 / FrontHeight;

    /// <summary>
    /// Draws the dog with its feet at (footX, footY), in sprite-box model units. <paramref name="squash"/> is the
    /// cartoon squash and stretch the animator worked out (along the body, up, across).
    /// </summary>
    public static void Paint(DrawingContext ctx, Pet pet, double footX, double footY, float[] squash, bool inside)
    {
        var set = Load(pet.Breed.Id)!;
        var st = States.GetValue(pet, _ => new State());
        var t = pet.AnimationTime;
        var anim = inside ? "sleep" : pet.Animation;
        var k = UnitsPerPixel(pet);

        // Peeking round a window: only the head shows, so draw the face, centred where the 3D head would be.
        if (pet.Peek is not null && pet.Perch is null && !inside && set.TryGetValue("curious", out var face))
        {
            var head = PetRenderer.HeadSpot(pet);
            var size = PetRenderer.DimsFor(pet).HeadR * 2.7 / face.Image.Size.Height;
            var w = face.Image.Size.Width * size;
            var h = face.Image.Size.Height * size;
            Draw(ctx, face.Image, new Rect(footX + head.X - w / 2, footY + head.Y - h / 2, w, h), false);
            return;
        }

        // Which picture, and whether to mirror it.
        var heading = ((pet.Heading % 360) + 360) % 360;
        var left = heading is > 90 and < 270;
        string view;
        bool flip;
        double bob = 0, lean = 0, sx = 1, sy = 1;
        var shadow = 1.0;
        switch (anim)
        {
            case "sleep" or "doze" or "lie" or "wrestle" or "submit":
                (view, flip) = ("sleep", left);
                sy = 1 + 0.025 * Math.Sin(t * 1.8);                    // slow breathing
                break;
            case "sit" or "peek" or "pant" or "yawn" or "petted" or "groom" or "scratch" or "knead" or "box":
                (view, flip) = ("sit", false);
                sy = 1 + (anim == "pant" ? 0.03 * Math.Sin(t * 14) : 0.012 * Math.Sin(t * 2.2));
                if (anim == "petted") lean = 4 * Math.Sin(t * 5);
                if (anim == "scratch") lean = 3 * Math.Sin(t * 22);
                break;
            case "carried":
                (view, flip) = ("front", false);
                lean = 9 * Math.Sin(t * 3.2);
                shadow = 0;
                break;
            default:
                (view, flip) = Facing(st, heading);
                var moving = anim is "walk" or "run" or "stalk";
                if (moving)
                {
                    // Steps come with the ground covered, so the feet do not slide.
                    var run = anim == "run";
                    var stride = PetRenderer.DimsFor(pet).BodyLen * (run ? 0.38 : 0.25) * 2;
                    var phase = pet.Motion.Distance > 0 ? pet.Motion.Distance / stride : t * (run ? 5 : 3);
                    var step = Math.Abs(Math.Sin(phase * Math.PI));
                    bob = step * (run ? 5 : 2.5);
                    if (view == "side")
                    {
                        // Seen from the side there is a walking picture: step between it and the standing one.
                        if ((int)Math.Floor(phase) % 2 == 0 && set.ContainsKey("walk")) view = "walk";
                    }
                    else lean = (run ? 5 : 3.5) * Math.Sin(phase * Math.PI);    // a waddle from side to side
                }
                else
                {
                    sy = 1 + 0.014 * Math.Sin(t * 2.4);
                    switch (anim)
                    {
                        case "shake": lean = 7 * Math.Sin(t * 30); break;
                        case "wiggle": lean = 5 * Math.Sin(t * 16); break;
                        case "dig": bob = 2 * Math.Abs(Math.Sin(t * 12)); lean = 6; break;
                        case "eat" or "sniff": lean = view is "side" or "walk" ? 10 : 0; bob = -1.5 * Math.Abs(Math.Sin(t * 8)); break;
                        case "playbow" or "stretch": lean = 14; sy *= 0.94; break;
                        case "hiss" or "startle" or "standover": sy *= 1.04; break;
                    }
                }
                break;
        }
        st.View = view == "walk" ? "side" : view is "sleep" or "sit" ? st.View : view;
        if (!set.TryGetValue(view, out var sprite)) sprite = set["front"];

        // Cartoon squash and stretch from the animator, and a hop into the air.
        sy *= squash[1];
        sx *= (squash[0] + squash[2]) / 2;
        var lift = pet.Lift + bob;
        var swim = anim == "swim";
        if (swim) shadow = 0;

        var wPx = sprite.Image.Size.Width;
        var hPx = sprite.Image.Size.Height;
        var width = wPx * k;
        var height = hPx * k;
        var anchor = (flip ? 1 - sprite.FootX : sprite.FootX) * width;

        if (shadow > 0 && !inside)
        {
            // A soft shadow on the ground; it shrinks and fades as the dog leaves the floor.
            var away = Math.Clamp(1 - lift / 60.0, 0.35, 1);
            var rx = width * 0.4 * away;
            ctx.DrawEllipse(new SolidColorBrush(Color.FromArgb((byte)(70 * away), 20, 14, 10)), null,
                new Point(footX, footY + 1), rx, rx * 0.26);
        }

        // Swimming: the water hides everything below the chest.
        using var water = swim ? ctx.PushClip(new Rect(footX - 400, footY - 400, 800, 400)) : (IDisposable?)null;
        var sink = swim ? height * 0.42 + 2 * Math.Sin(t * 3) : 0;

        // Feet at the origin: mirror, squash, lean about the feet, then put the feet on the ground.
        var m = Matrix.CreateTranslation(-anchor, -height)
                * Matrix.CreateScale(sx, sy)
                * Matrix.CreateRotation((flip ? -lean : lean) * Math.PI / 180)
                * Matrix.CreateTranslation(footX, footY - lift + sink);
        using var placed = ctx.PushTransform(m);
        Draw(ctx, sprite.Image, new Rect(0, 0, width, height), flip);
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
        if ((st.View, st.Flip) == now) return now;
        for (var s = 0; s < 8; s++)
        {
            if (Of(s) != (st.View, st.Flip)) continue;
            var off = Math.Abs(((heading - s * 45.0 + 540) % 360) - 180);
            if (off < 22.5 + 7) return (st.View, st.Flip);
        }
        st.Flip = now.Item2;
        st.View = now.Item1;
        return now;
    }

    private static void Draw(DrawingContext ctx, Bitmap image, Rect dest, bool flip)
    {
        using var quality = ctx.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality });
        if (!flip)
        {
            ctx.DrawImage(image, dest);
            return;
        }
        using var mirror = ctx.PushTransform(Matrix.CreateScale(-1, 1) * Matrix.CreateTranslation(dest.X * 2 + dest.Width, 0));
        ctx.DrawImage(image, dest);
    }
}

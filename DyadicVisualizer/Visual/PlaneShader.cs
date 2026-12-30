using System;
using System.Globalization;
using System.IO;
using System.Numerics;
using Bitwave.Audio;
using SkiaSharp;

namespace Bitwave.Visual
{
    /// <summary>A window on the complex plane: where its centre is on the page, what it shows there, and how it is turned.</summary>
    public readonly struct PlaneWindow
    {
        public readonly Single X;
        public readonly Single Y;
        public readonly Complex Centre;
        public readonly Double Unit;
        public readonly Double Turn;

        public PlaneWindow(Single x, Single y, Complex centre, Double unit, Double turn)
        {
            X = x;
            Y = y;
            Centre = centre;
            Unit = unit;
            Turn = turn;
        }

        public SKPoint At(Complex c)
        {
            return AtTurned((c - Centre) * Complex.FromPolarCoordinates(1.0, Turn));
        }

        /// <summary>For a point that is already turned the way this window is.</summary>
        public SKPoint AtTurned(Complex c)
        {
            return new SKPoint(X + (Single)(c.Real / Unit), Y - (Single)(c.Imaginary / Unit));
        }
    }

    /// <summary>Fills a part of the page with the Mandelbrot set, or the set of another formula, or with a Julia set and the curves of the voices.</summary>
    public sealed class PlaneShader
    {
        public const Int32 Voices = 8;

        /// <summary>What the map needs besides the orbit, in groups of four numbers.</summary>
        private const Int32 Others = 32;

        /// <summary>How much smaller than the set a copy has to be before a round trip in it can be taken in one go.</summary>
        private const Double SmallEnough = 40.0;

        private readonly Single[] _orbit = new Single[MostSteps * 2];
        private readonly SKRuntimeEffect _map;
        private readonly SKRuntimeEffect _julia;
        private readonly SKRuntimeEffect _inner;
        private readonly FormulaShaders _others = new FormulaShaders();
        private readonly Single[] _shape = new Single[10];
        private readonly SKPaint _paint;

        public PlaneShader()
        {
            String shared = Read("Set.sksl");
            _map = Compile("const int Pairs = " + (MostSteps / 2).ToString(CultureInfo.InvariantCulture) + ";\n" + shared + Read("Map.sksl"));
            _julia = Compile(shared + Read("Julia.sksl"));
            _inner = Compile(shared + Read("Inner.sksl"));
            _paint = new SKPaint();
        }

        /// <summary>How many steps the map can count. It reads two at a time.</summary>
        public static Int32 MostSteps { get; private set; } = 640;

        /// <summary>
        /// Some phones have room for only a few numbers in a shader, counted in groups of four. There the map counts fewer
        /// steps. This has to be known before the first picture.
        /// </summary>
        public static void Fit(Int32 room)
        {
            MostSteps = Math.Clamp(room - Others, 64, 320) * 2;
        }

        internal static String Read(String name)
        {
            using Stream stream = typeof(PlaneShader).Assembly.GetManifestResourceStream(name)
                ?? throw new InvalidOperationException(name + " is missing from the build.");
            using StreamReader reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }

        private static SKRuntimeEffect Compile(String source)
        {
            return SKRuntimeEffect.CreateShader(source, out String errors)
                ?? throw new InvalidOperationException("The Mandelbrot shader does not compile: " + errors);
        }

        /// <summary>
        /// The set around c, which has to be a place inside it that is close to what the window shows. The round is how
        /// many steps it takes to come round once in the copy of the set where c is, or 1 in the set itself. Own says how
        /// much that copy is lit like a set of its own. With a disc only that much around the middle of the window shows.
        /// </summary>
        public void DrawMap(SKCanvas canvas, SKRect area, PlaneWindow window, FormulaSet? set, OrbitPoint? frame, Complex c, Int32 round, Single own, Int32 steps, Single pulse, StageLayout layout, Single disc = 0.0f)
        {
            SKRuntimeEffect map = _map;
            SKRuntimeEffectUniforms uniforms;
            Single[] orbit = _orbit;
            if (set == null || set.IsPlain)
            {
                steps = Math.Min(steps, MostSteps);
                FollowOrbit(c, steps);
                uniforms = Place(_map, window, window.Centre - c, c, layout.MapSize, pulse, layout);
                GoRound(c, round, own, uniforms);
            }
            else
            {
                (map, orbit) = _others.MapOf(set);
                steps = Math.Min(steps, orbit.Length / 2);
                Follow(set, c, orbit);
                uniforms = Place(map, window, window.Centre - c, c, layout.MapSize, pulse, layout);
                GoRound(set, frame, c, own, uniforms);
            }

            // Deep in the set the edge is everywhere. It would outshine all the rest.
            Double depth = Math.Max(0.0, -Math.Log10(window.Unit * layout.MapSize) - 1.5);
            uniforms["uRim"] = (Single)(0.55 * Math.Max(0.4, 1.0 - 0.09 * depth));
            FadeOut(uniforms, layout, disc);
            uniforms["uSteps"] = steps * 0.5f;
            uniforms["uWhole"] = window.Unit * layout.MapSize > 0.001 ? 1.0f : 0.0f;
            uniforms["uOrbit"] = orbit;
            Fill(canvas, area, map, uniforms);
        }

        /// <summary>The set inside a bulb, given as a series in powers of its settling number.</summary>
        public void DrawInner(SKCanvas canvas, SKRect area, PlaneWindow window, FormulaSet? set, Complex[] bulb, Single shown, Single pulse, StageLayout layout, Single disc = 0.0f)
        {
            SKRuntimeEffect inner = set == null || set.IsPlain ? _inner : _others.InnerOf(set);
            SKRuntimeEffectUniforms uniforms = new SKRuntimeEffectUniforms(inner);
            SetPlace(uniforms, window, window.Centre - bulb[0], layout.MapSize, pulse, layout);
            Complex into = 1.0 / bulb[1];
            for (Int32 k = 2; k < bulb.Length; k++)
            {
                Complex term = bulb[k] * into;
                _shape[(k - 2) * 2] = (Single)term.Real;
                _shape[(k - 2) * 2 + 1] = (Single)term.Imaginary;
            }

            FadeOut(uniforms, layout, disc);
            uniforms["uInto"] = new Single[] { (Single)into.Real, (Single)into.Imaginary };
            uniforms["uShape"] = _shape;
            uniforms["uShown"] = shown;
            Fill(canvas, area, inner, uniforms);
        }

        /// <summary>
        /// The Julia set of c. Lights holds red, green, blue and potential for each voice. Ring is the potential down to
        /// which spots have flown off so far, and shown is how much of that shows.
        /// </summary>
        public void DrawJulia(SKCanvas canvas, SKRect area, PlaneWindow window, FormulaSet set, Complex c, Single pulse, StageLayout layout, Single[] lights, Single ring, Single shown)
        {
            SKRuntimeEffect julia = set.IsPlain ? _julia : _others.JuliaOf(set);
            SKRuntimeEffectUniforms uniforms = Place(julia, window, window.Centre, c, layout.CurveRadius * 2.0f, pulse, layout);
            uniforms["uFade"] = new Single[] { layout.CurveRadius * 0.86f, area.Width * 0.5f };
            uniforms["uLine"] = layout.Scale;
            uniforms["uVoices"] = lights;
            uniforms["uRing"] = new Single[] { ring, shown };
            Fill(canvas, area, julia, uniforms);
        }

        /// <summary>The map ends softly on the side where the curve is, and a disc at its edge.</summary>
        private static void FadeOut(SKRuntimeEffectUniforms uniforms, StageLayout layout, Single disc)
        {
            if (disc > 0.0f)
            {
                uniforms["uFade"] = new Single[] { disc - layout.Scale, disc };
                uniforms["uAway"] = new Single[] { 0.0f, 0.0f };
                uniforms["uBottom"] = new Single[] { 1e6f, 2e6f };
                uniforms["uHeight"] = disc * 3.0f;
                return;
            }

            uniforms["uFade"] = new Single[] { layout.MapFadeStart, layout.MapFadeEnd };
            uniforms["uAway"] = new Single[] { layout.Upright ? 0.0f : 1.0f, layout.Upright ? 1.0f : 0.0f };
        }

        private static SKRuntimeEffectUniforms Place(SKRuntimeEffect effect, PlaneWindow window, Complex centre, Complex c, Single height, Single pulse, StageLayout layout)
        {
            SKRuntimeEffectUniforms uniforms = new SKRuntimeEffectUniforms(effect);
            SetPlace(uniforms, window, centre, height, pulse, layout);
            uniforms["uC"] = new Single[] { (Single)c.Real, (Single)c.Imaginary };
            return uniforms;
        }

        private static void SetPlace(SKRuntimeEffectUniforms uniforms, PlaneWindow window, Complex centre, Single height, Single pulse, StageLayout layout)
        {
            uniforms["uOrigin"] = new Single[] { window.X, window.Y };
            uniforms["uCentre"] = new Single[] { (Single)centre.Real, (Single)centre.Imaginary };
            uniforms["uTurn"] = new Single[] { (Single)Math.Cos(window.Turn), (Single)Math.Sin(window.Turn) };
            uniforms["uUnit"] = (Single)window.Unit;
            uniforms["uHeight"] = height;
            uniforms["uPulse"] = Math.Clamp(pulse, 0.0f, 1.0f);
            uniforms["uBottom"] = new Single[] { layout.CaptionY - 52.0f * layout.Scale, layout.CaptionY - 14.0f * layout.Scale };
        }

        private void Fill(SKCanvas canvas, SKRect area, SKRuntimeEffect effect, SKRuntimeEffectUniforms uniforms)
        {
            using SKShader shader = effect.ToShader(uniforms);
            _paint.Shader = shader;
            canvas.DrawRect(area, _paint);
            _paint.Shader = null;
        }

        /// <summary>
        /// After one round an orbit that starts at z ends at r + a z^2, and at b times as far when c moves a little. With
        /// w = a z that is w -> w^2 + a r, so the copy is the same set with a b as its enlargement.
        /// </summary>
        private static void GoRound(Complex c, Int32 round, Single own, SKRuntimeEffectUniforms uniforms)
        {
            Complex z = c;
            Complex a = Complex.One;
            Complex b = Complex.One;
            for (Int32 k = 1; k < round; k++)
            {
                a *= 2.0 * z;
                b = 2.0 * z * b + 1.0;
                z = z * z + c;
            }

            Complex place = a * z;
            Complex into = a * b;
            Complex back = 1.0 / a;
            uniforms["uOwn"] = round > 1 ? own : 0.0f;
            uniforms["uSmall"] = a.Magnitude > SmallEnough ? 1.0f : 0.0f;
            uniforms["uCopyC"] = new Single[] { (Single)place.Real, (Single)place.Imaginary };
            uniforms["uIntoC"] = new Single[] { (Single)into.Real, (Single)into.Imaginary };
            uniforms["uOutOfW"] = new Single[] { (Single)back.Real, (Single)back.Imaginary };
        }

        /// <summary>The same for a copy in the set of another formula, which knows its own round.</summary>
        private static void GoRound(FormulaSet set, OrbitPoint? frame, Complex c, Single own, SKRuntimeEffectUniforms uniforms)
        {
            Complex place = Complex.Zero;
            Complex into = Complex.One;
            Complex back = Complex.One;
            Boolean copy = frame != null && !frame.IsHeart && frame.Set == set;
            if (copy)
            {
                (place, into, back) = frame!.RoundAt(c);
            }

            Complex start = set.StartsStill ? Complex.Zero : set.StartSlope(c, set.Start(c));
            uniforms["uOwn"] = copy ? own : 0.0f;
            uniforms["uSmall"] = copy && back.Magnitude * SmallEnough < 1.0 ? 1.0f : 0.0f;
            uniforms["uCopyC"] = new Single[] { (Single)place.Real, (Single)place.Imaginary };
            uniforms["uIntoC"] = new Single[] { (Single)into.Real, (Single)into.Imaginary };
            uniforms["uOutOfW"] = new Single[] { (Single)back.Real, (Single)back.Imaginary };
            uniforms["uStart"] = new Single[] { (Single)start.Real, (Single)start.Imaginary };
        }

        private static void Follow(FormulaSet set, Complex c, Single[] orbit)
        {
            Complex[] exact = set.Orbit(c, orbit.Length / 2);
            for (Int32 i = 0; i < exact.Length; i++)
            {
                // Past this it has left, and the pixels around it have as well.
                Boolean left = !(exact[i].Magnitude < 1e6);
                orbit[i * 2] = left ? 1e6f : (Single)exact[i].Real;
                orbit[i * 2 + 1] = left ? 0.0f : (Single)exact[i].Imaginary;
            }
        }

        /// <summary>The orbit of c in full precision, for the pixels around it to compare theirs with.</summary>
        private void FollowOrbit(Complex c, Int32 steps)
        {
            Double x = 0.0;
            Double y = 0.0;
            for (Int32 i = 0; i < steps; i++)
            {
                Double next = x * x - y * y + c.Real;
                y = 2.0 * x * y + c.Imaginary;
                x = next;
                _orbit[i * 2] = (Single)x;
                _orbit[i * 2 + 1] = (Single)y;
            }
        }
    }
}

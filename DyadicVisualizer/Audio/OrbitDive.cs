using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;

namespace Bitwave.Audio
{
    /// <summary>
    /// The way deeper into the set. Every bulb carries smaller bulbs, and in the threads beyond a bulb lie complete copies
    /// of the whole set, with copies inside those. Going one level deeper replaces every binary digit of the outside angle
    /// by a whole word: a 0 by the lower angle of the copy, a 1 by its upper angle. The orbit nests in the same way. The
    /// steps of the copy are the fast part of the tune, and the orbit inside the copy slowly moves that tune up and down.
    /// </summary>
    public sealed partial class OrbitPoint
    {
        /// <summary>Notes in a scale before it starts again an octave higher.</summary>
        private const Int32 ScaleNotes = 5;
        private const Int32 MostRayLevels = 640;

        private readonly ConcurrentDictionary<Int32, OrbitPoint?> _buds = new ConcurrentDictionary<Int32, OrbitPoint?>();
        private readonly ConcurrentDictionary<OrbitPoint, OrbitPoint?> _inside = new ConcurrentDictionary<OrbitPoint, OrbitPoint?>();
        private OrbitPoint? _frame;
        private OrbitPoint? _copy;

        /// <summary>The bulb is this part of a turn around the edge of the place it grows on. Copies grow on nothing.</summary>
        private OrbitPoint? Stem { get; init; }

        private Int32 Jump { get; init; }

        private Int32 Over { get; init; }

        /// <summary>The numbers of the orbit points for each level, the fastest level first.</summary>
        private Int32[][] Levels { get; init; } = Array.Empty<Int32[]>();

        /// <summary>The copy of the whole set this place belongs to. For most places that is the set itself.</summary>
        public OrbitPoint Frame
        {
            get { return _frame ?? Set.Heart; }
        }

        /// <summary>For a copy: how large it is next to the whole set, and how far it is turned.</summary>
        public Complex Scale { get; private set; } = Complex.One;

        /// <summary>How many copies deep this place lies.</summary>
        public Int32 Depth { get; private init; }

        /// <summary>Steps before the fastest level of the tune starts again.</summary>
        public Int32 Word
        {
            get { return Levels.Length == 0 ? Ranks.Length : Levels[0].Length; }
        }

        /// <summary>How many different notes the orbit has. Notes an octave apart count twice.</summary>
        public Int32 Notes { get; private init; }

        /// <summary>Whether this bulb grows on another bulb or lies inside a copy.</summary>
        public Boolean IsNested
        {
            get { return Levels.Length > 0; }
        }

        /// <summary>Whether this bulb grows on another bulb, and not on the big heart shape of the set or of a copy.</summary>
        public Boolean GrowsOnBulb
        {
            get { return Stem?.Stem != null; }
        }

        /// <summary>Whether this is the middle of a copy of the whole set.</summary>
        public Boolean IsCopy
        {
            get { return Stem == null && Period > 1; }
        }

        /// <summary>The step at which the tune starts in a later bar: a whole number of words further on.</summary>
        public Int32 StepAt(Int32 turn, Int32 notes)
        {
            return First + Words(turn, notes);
        }

        /// <summary>The first beat of a later bar.</summary>
        public Int32 BeatAt(Int32 turn)
        {
            if (Period < 2)
            {
                return FirstBeat;
            }

            Int32 start = Words(turn, Score.BarSteps);
            for (Int32 i = 0; i < Period; i++)
            {
                if (Beat(start + i))
                {
                    return start + i;
                }
            }

            return start;
        }

        private Int32 Words(Int32 turn, Int32 notes)
        {
            Int32 word = Math.Max(1, Word);
            return turn * word * ((notes + word - 1) / word);
        }

        /// <summary>
        /// The place that looks the same from inside another place. A copy of the set holds everything the set holds, and
        /// the bulbs on a bulb are arranged like the bulbs on the big heart shape.
        /// </summary>
        public OrbitPoint? Within(OrbitPoint frame)
        {
            if (frame.IsHeart)
            {
                return this;
            }

            if (IsHeart)
            {
                return frame;
            }

            if (frame._inside.TryGetValue(this, out OrbitPoint? known))
            {
                return known;
            }

            OrbitPoint? place = Stem != null ? Stem.Within(frame)?.Bud(Jump, Over)
                : Other == null ? frame.Into(this)
                : Other.Base.Twin(this, Sector) is OrbitPoint twin ? frame.IntoCopy(twin) : null;
            return frame._inside.GetOrAdd(this, place);
        }

        /// <summary>
        /// The largest copy of the whole set in the threads beyond this bulb. Its orbit has one step more. When this place
        /// is a copy itself, that is the one.
        /// </summary>
        public OrbitPoint? Copy()
        {
            if (Stem == null)
            {
                return this;
            }

            if (_copy == null)
            {
                _copy = Other != null ? Stem.IsHeart ? FindCopyBeyond() : null : OnNeedle ? RealCopy() : Stem == Heart ? FindCopy(Jump, Over) : null;
            }

            return _copy;
        }

        private static OrbitPoint? FindCopy(Int32 jump, Int32 over)
        {
            UInt64 whole = (1ul << over) - 1ul;
            Int32 period = over + 1;
            UInt64 angle = Digits(jump, over) * ((1ul << period) - 1ul) / whole + 1ul;
            Boolean[] lower = Spell(angle, period);
            Complex[] ray = TraceRay(lower, period * 14, Complex.Zero, 0.0);
            Complex c = Centre(ray[^1], period);
            Complex scale = ScaleOf(c, period);
            Complex root = (ray[^1] - c) / scale;
            if (!((root - 0.25).Magnitude < 0.12))
            {
                return null;
            }

            Complex[] cycle = Orbit(c, period);
            return new OrbitPoint(period, c, scale.Magnitude, lower, Spell(angle + 1ul, period), cycle, Number(Around(cycle, c, 0.0)), "copy " + jump + "/" + over)
            {
                Scale = scale,
                LimbJump = jump,
                LimbOver = over,
                Way = new Complex[] { c }
            };
        }

        /// <summary>
        /// Close to 0 the orbit of a copy comes back once every Period steps, and that round trip is again squaring and
        /// adding a number. This finds the c for which that number is the c of the place we want to see in there.
        /// </summary>
        private OrbitPoint? Into(OrbitPoint inner)
        {
            Complex scale = Period == 1 ? Complex.One : Stem == null ? Scale : ScaleOf(C, Period);
            Complex c = C + scale * inner.C;
            for (Int32 round = 0; round < 40; round++)
            {
                Complex z = Complex.Zero;
                Complex slope = Complex.Zero;
                Complex stretch = Complex.One;
                Complex growth = Complex.Zero;
                for (Int32 k = 1; k < Period; k++)
                {
                    Follow(c, ref z, ref slope, 1);
                    stretch *= 2.0 * z;
                    growth += slope / z;
                }

                slope = 2.0 * z * slope + 1.0;
                z = z * z + c;
                Complex move = (stretch * z - inner.C) / (stretch * (slope + z * growth));
                c -= move;
                if (move.Magnitude < 1e-16)
                {
                    break;
                }
            }

            Int32 period = Period * inner.Period;
            Complex centre = Centre(c, period);
            Complex size = ScaleOf(centre, period);

            // The round trip is not exactly a square, so the copy lies a few of its own sizes further on. Its size gives it away.
            if (!((size / (scale * inner.Scale) - 1.0).Magnitude < 0.3))
            {
                return null;
            }

            Boolean real = Math.Abs(C.Imaginary) < 1e-13 && Math.Abs(inner.C.Imaginary) < 1e-13;
            return Nest(inner.Lower, inner.Upper, real ? centre.Real : centre, size.Magnitude, inner.OwnLevels(), Name + " > " + inner.Name, this, null, 0, 0, size);
        }

        /// <summary>The bulb that grows on the edge of this place, at jump/over of a turn.</summary>
        public OrbitPoint? Bud(Int32 jump, Int32 over)
        {
            if (IsHeart)
            {
                return Set.Bulb(jump, over, 0);
            }

            Int32 key = over * 100 + jump;
            return _buds.TryGetValue(key, out OrbitPoint? known) ? known : _buds.GetOrAdd(key, Other != null ? GrowBud(jump, over) : Grow(jump, over));
        }

        private OrbitPoint? Grow(Int32 jump, Int32 over)
        {
            const Double Near = 0.001;
            Complex turn = Complex.FromPolarCoordinates(1.0, Math.Tau * jump / over);
            Complex[] across = Inwards(new Complex[] { turn * 0.3, turn * 0.6, turn * 0.85, turn * (1.0 - Near), turn });
            Complex edge = across[^1];
            Complex outward = (edge - across[^2]) / Near / (over * over);
            Complex c = Centre(edge + outward, Period * over);
            if (!((c - edge - outward).Magnitude < outward.Magnitude * 0.7))
            {
                return null;
            }

            Boolean real = Math.Abs(C.Imaginary) < 1e-13 && over == 2;
            UInt64 angle = Digits(jump, over);
            Int32[] around = new Int32[over];
            for (Int32 k = 0; k < over; k++)
            {
                around[k] = k * jump % over;
            }

            OrbitPoint bud = Nest(Spell(angle, over), Spell(angle + 1ul, over), real ? c.Real : c, (c - edge).Magnitude, new Int32[][] { around }, Name + " + " + jump + "/" + over, Stem == null ? this : Frame, this, jump, over, Complex.One);
            List<Complex> way = new List<Complex>(Way);
            way.AddRange(across);
            way.AddRange(bud.Inwards(new Complex[] { 0.9, 0.5 }));
            way.Add(bud.C);
            bud.Way = way.ToArray();
            return bud;
        }

        /// <summary>Puts a place inside this one together: its digits spelled in the two words of this place, its tune on top of the one here.</summary>
        private OrbitPoint Nest(Boolean[] lower, Boolean[] upper, Complex c, Double size, Int32[][] tune, String name, OrbitPoint frame, OrbitPoint? stem, Int32 jump, Int32 over, Complex scale, Boolean? real = null, Complex edge = default)
        {
            Int32[][] levels = new Int32[OwnLevels().Length + tune.Length][];
            OwnLevels().CopyTo(levels, 0);
            tune.CopyTo(levels, OwnLevels().Length);
            Int32 period = Period * lower.Length;
            Int32 slowest = 0;
            for (Int32 i = 1; i < levels.Length; i++)
            {
                slowest += levels[i].Length - 1;
            }

            (Complex leadC, Complex leadZ) = Other == null ? default : LeadOf(Other, c, period, stem == null ? scale : edge - c);
            OrbitPoint point = new OrbitPoint(period, c, size, Write(lower), Write(upper), Other == null ? Orbit(c, period) : Other.Orbit(c, period), Combine(levels, period), name, real)
            {
                Other = Other,
                Leaves = Other == null ? 1 : Other.Fold - 1,
                LeadC = leadC,
                LeadZ = leadZ,
                Edge = edge,
                Sector = Sector,
                LimbJump = LimbJump,
                LimbOver = LimbOver,
                Levels = levels,
                Notes = levels[0].Length + Math.Min(ScaleNotes - 1, slowest),
                Stem = stem,
                Jump = jump,
                Over = over,
                Scale = scale,
                Depth = frame.Depth + (frame.IsHeart ? 0 : 1),
                Way = new Complex[] { c }
            };
            point._frame = frame;
            return point;
        }

        private Int32[][] OwnLevels()
        {
            return Levels.Length > 0 ? Levels : new Int32[][] { Ranks };
        }

        private static Int32[] Combine(Int32[][] levels, Int32 period)
        {
            Int32[] ranks = new Int32[period];
            for (Int32 k = 0; k < period; k++)
            {
                Int32 rest = k / levels[0].Length;
                Int32 slow = 0;
                for (Int32 i = 1; i < levels.Length; i++)
                {
                    slow += levels[i][rest % levels[i].Length];
                    rest /= levels[i].Length;
                }

                ranks[k] = levels[0][k % levels[0].Length] + slow % ScaleNotes;
            }

            return ranks;
        }

        private Boolean[] Write(Boolean[] digits)
        {
            Boolean[] words = new Boolean[digits.Length * Period];
            for (Int32 i = 0; i < digits.Length; i++)
            {
                (digits[i] ? Upper : Lower).CopyTo(words, i * Period);
            }

            return words;
        }

        /// <summary>The digits of a whole number, highest first.</summary>
        private static Boolean[] Spell(UInt64 number, Int32 length)
        {
            Boolean[] digits = new Boolean[length];
            for (Int32 i = 0; i < length; i++)
            {
                digits[i] = (number >> (length - 1 - i) & 1ul) != 0ul;
            }

            return digits;
        }

        /// <summary>How large the copy around the middle c is and how far it is turned, next to the whole set.</summary>
        private static Complex ScaleOf(Complex c, Int32 period)
        {
            Complex z = Complex.Zero;
            Complex stretch = Complex.One;
            Complex sum = Complex.One;
            for (Int32 k = 1; k < period; k++)
            {
                z = z * z + c;
                stretch *= 2.0 * z;
                sum += 1.0 / stretch;
            }

            return 1.0 / (sum * stretch * stretch);
        }

        /// <summary>
        /// Follows the line of equal outside angle inwards. Every squaring doubles the angle, which moves its
        /// binary digits one place, so each level needs only the digits from there on.
        /// </summary>
        private static Complex[] TraceRay(Boolean[] digits, Int32 least, Complex end, Double close, Int32 most = MostRayLevels)
        {
            List<Complex> ray = new List<Complex>();
            Complex c = Complex.Zero;
            for (Int32 level = 0; level < least || (level < most && (c - end).Magnitude > close); level++)
            {
                Double turned = 0.0;
                for (Int32 k = 52; k >= 0; k--)
                {
                    turned = (turned + (digits[(level + k) % digits.Length] ? 1.0 : 0.0)) * 0.5;
                }

                for (Int32 step = 0; step < RaySteps; step++)
                {
                    Double radius = Math.Pow(2.0, 8.0 * Math.Pow(2.0, -(Double)step / RaySteps));
                    Complex target = Complex.FromPolarCoordinates(radius, Math.Tau * turned);
                    if (level == 0 && step == 0)
                    {
                        c = target;
                    }

                    for (Int32 round = 0; round < 12; round++)
                    {
                        Complex z = c;
                        Complex slope = Complex.One;
                        Follow(c, ref z, ref slope, level);
                        Complex move = (z - target) / slope;
                        c -= move;
                        if (move.Magnitude < 1e-14)
                        {
                            break;
                        }
                    }

                    ray.Add(c);
                }
            }

            return ray.ToArray();
        }
    }
}

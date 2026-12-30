using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;

namespace Bitwave.Audio
{
    /// <summary>
    /// One place in the Mandelbrot set and what it sounds like. Its orbit z -> z^2 + c repeats after Period steps.
    /// The points of the orbit are numbered in the order they lie around. Those numbers are the notes, from low to high,
    /// so the order in which the orbit visits them is the tune. The binary digits of its outside angle are its rhythm.
    /// </summary>
    public sealed partial class OrbitPoint
    {
        private const Int32 RayLevels = 18;
        private const Int32 RaySteps = 6;

        private OrbitPoint(Int32 period, Complex c, Double size, Boolean[] lower, Boolean[] upper, Complex[] cycle, Int32[] ranks, String name, Boolean? real = null)
        {
            Period = period;
            C = c;
            Size = size;
            Lower = lower;
            Upper = upper;
            Cycle = cycle;
            Ranks = ranks;
            Name = name;
            Notes = period;
            _ray = new Ahead<Complex[]>(TraceOwnRay(), false);
            _real = real == true;
            _mirrored = period > 1 && !(real ?? Math.Abs(c.Imaginary) <= 1e-13) && Array.FindAll(lower, new Predicate<Boolean>(static digit => digit)).Length * 2 > period;
            while (period > 0 && ranks[First] != 0)
            {
                First++;
            }

            while (period > 1 && FirstBeat < period && !Beat(FirstBeat))
            {
                FirstBeat++;
            }
        }

        private readonly Boolean _mirrored;

        /// <summary>In the set of another formula: whether this place has the order of one on the needle.</summary>
        private readonly Boolean _real;
        private readonly Ahead<Complex[]> _ray;
        private OrbitPoint? _doubled;

        /// <summary>Steps before the orbit repeats, or 0 when it never does.</summary>
        public Int32 Period { get; }

        public Complex C { get; }

        /// <summary>Rough radius of the part of the set around C.</summary>
        public Double Size { get; }

        /// <summary>The binary digits of the outside angle. After Period digits they start again.</summary>
        public Boolean[] Lower { get; }

        /// <summary>The digits of the second ray that ends at the same place.</summary>
        public Boolean[] Upper { get; }

        /// <summary>From the gate in the big heart shape to C, always inside the set. Empty when nobody asked for it.</summary>
        public Complex[] Way { get; private set; } = Array.Empty<Complex>();

        /// <summary>The orbit of 0, starting at 0.</summary>
        public Complex[] Cycle { get; }

        public Int32[] Ranks { get; }

        public String Name { get; }

        /// <summary>The outside ray that lands here, from far away inwards, RaySteps points for every binary digit.</summary>
        public Complex[] Ray
        {
            get { return _ray.Value; }
        }

        /// <summary>Follows the ray a little further. Says whether there was anything left to do.</summary>
        public Boolean FollowRay()
        {
            return _ray.Step();
        }

        public static Int32 PointsPerDigit
        {
            get { return RaySteps; }
        }

        private IEnumerable<Complex[]> TraceOwnRay()
        {
            if (Other != null)
            {
                foreach (Complex[] ray in TraceOutwards())
                {
                    yield return ray;
                }

                yield break;
            }

            yield return Period == 0 ? Array.Empty<Complex>() : TraceRay(Lower, RayLevels, C, IsNested ? Size * 1.2 : 10.0);
        }

        /// <summary>
        /// Where the way into this place leaves the big heart shape, as the number m in c = m/2 - m^2/4.
        /// Everything with m inside the unit circle belongs to the heart.
        /// </summary>
        public Complex Gate { get; private init; }

        /// <summary>How far c may circle around the middle without leaving this part of the set.</summary>
        public Double Sway
        {
            get { return Period > 1 ? Size * 0.45 : 0.0; }
        }

        public static Complex InHeart(Complex m)
        {
            return m / 2.0 - m * m / 4.0;
        }

        /// <summary>The points the orbit of c returns to, in the order of the tune. For c in the middle this is Cycle.</summary>
        public void Settle(Complex c, Complex[] points)
        {
            if (Period < 1)
            {
                Cycle.CopyTo(points, 0);
                return;
            }

            Complex z = Complex.Zero;
            if (Other != null)
            {
                z = Other.Start(c);
                FormulaRun run = Other.Run;
                run.C = c;
                for (Int32 k = 0; k < Period * 121; k++)
                {
                    points[k % Period] = z;
                    z = run.Step(z);
                }

                return;
            }

            for (Int32 k = 0; k < Period * 120; k++)
            {
                z = z * z + c;
            }

            for (Int32 k = 0; k < Period; k++)
            {
                points[k] = z;
                z = z * z + c;
            }
        }

        /// <summary>The step of the orbit with the lowest note. Every tune starts there.</summary>
        public Int32 First { get; }

        /// <summary>The first beat in the outside angle. Every rhythm starts there.</summary>
        public Int32 FirstBeat { get; }

        /// <summary>The note at one step of the orbit, counted from 0 for the lowest.</summary>
        public Int32 Rank(Int32 step)
        {
            return Ranks[step % Ranks.Length];
        }

        /// <summary>One binary digit of the outside angle, counted from the point. They repeat after Period digits.</summary>
        public Boolean Digit(Int32 index)
        {
            return Period == 1 || (Period > 1 && Lower[index % Period]);
        }

        /// <summary>
        /// Whether something sounds on this digit. That is every 1. The lower half of the set is the mirror image of the
        /// upper half with all digits swapped, so there it is every 0.
        /// </summary>
        public Boolean Beat(Int32 index)
        {
            return Digit(index) != _mirrored;
        }

        /// <summary>Whether something sounds on this digit in either of the two rays that end here. That gives about twice the beats.</summary>
        public Boolean BeatOnEither(Int32 index)
        {
            return Beat(index) || (Period > 1 && Upper[index % Period] != _mirrored);
        }

        public Boolean OnNeedle
        {
            get { return Period != 1 && (Other != null ? _real : Math.Abs(C.Imaginary) < 1e-9); }
        }

        /// <summary>
        /// The place that belongs to a point on the rim. The bulbs on the big heart shape divide the whole rim among
        /// them, and p/q gets a part of 1/(2^q - 1). Returns null for the few points that lead to chaos or to a bulb
        /// with more than 12 steps.
        /// </summary>
        public static OrbitPoint? At(Double turn)
        {
            Double fold = Math.Min(turn, 1.0 - turn);
            if (fold > 1.0 / 3.0)
            {
                OrbitPoint two = Primary(1, 2);
                return fold < 6.0 / 15.0 ? two
                    : fold < 105.0 / 255.0 ? two.Doubled()
                    : fold < 0.412454 ? two.Doubled()?.Doubled()
                    : fold < 3.0 / 7.0 ? null
                    : RealCopy();
            }

            for (Int32 period = 3; period <= 12; period++)
            {
                Double whole = (1ul << period) - 1ul;
                for (Int32 jump = 1; jump < period; jump++)
                {
                    if (BigInteger.GreatestCommonDivisor(jump, period) != 1)
                    {
                        continue;
                    }

                    UInt64 angle = Digits(jump, period);
                    if (turn > angle / whole && turn < (angle + 1ul) / whole)
                    {
                        return Primary(jump, period);
                    }
                }
            }

            return null;
        }

        /// <summary>The bulb on the big heart shape at this part of a turn.</summary>
        internal static OrbitPoint Primary(Int32 jump, Int32 period)
        {
            return Known.GetOrAdd(period * 100 + jump, new Func<Int32, OrbitPoint>(static key =>
                Settled(key == 201 ? Real(-1.0, 2, 0b01, 0.25, "1/2") : Bulb(key % 100, key / 100))));
        }

        /// <summary>The largest copy of the whole set on the needle.</summary>
        private static OrbitPoint RealCopy()
        {
            return Known.GetOrAdd(3, new Func<Int32, OrbitPoint>(static _ => Settled(Real(-1.75488, 3, 0b011, 0.019, "copy"))));
        }

        private static readonly ConcurrentDictionary<Int32, OrbitPoint> Known = new ConcurrentDictionary<Int32, OrbitPoint>();

        /// <summary>The middle of the big heart shape, where c = 0: the curve is a circle and the sound a pure sine.</summary>
        public static readonly OrbitPoint Heart = Settled(Real(0.0, 1, 0, 0.5, "heart"));

        /// <summary>
        /// A place on the needle where the orbit never repeats. Between those are small windows where it does, so this
        /// takes the first place further on where two orbits that start close together move apart.
        /// </summary>
        public static OrbitPoint Needle(Double part)
        {
            Double c = -1.55 - 0.19 * part;
            while (Spread(c) < 0.12)
            {
                c += c < -1.6 ? 0.0013 : -0.0013;
            }

            return Settled(Chaos(c, 32));
        }

        /// <summary>A place near the tip of the needle, where an orbit is so wild that it sounds like noise.</summary>
        public static Double Noise(Double part)
        {
            Double c = -1.86 - 0.13 * part;
            while (Spread(c) < 0.4)
            {
                c -= 0.0013;
            }

            return Math.Max(c, -1.9995);
        }

        /// <summary>How fast two orbits that start close together move apart, per step, as a power of e.</summary>
        private static Double Spread(Double c)
        {
            const Int32 Steps = 2000;
            Double z = c;
            Double sum = 0.0;
            for (Int32 i = 0; i < Steps; i++)
            {
                sum += Math.Log(Math.Max(1e-12, Math.Abs(2.0 * z)));
                z = z * z + c;
            }

            return sum / Steps;
        }

        /// <summary>
        /// The bulbs on the way to this one: each time the largest bulb between the two last ones. For 3/8 that is
        /// 1/2, 1/3, 2/5, 3/8, so the number of notes keeps growing.
        /// </summary>
        public List<OrbitPoint> Ancestors()
        {
            if (Other != null)
            {
                return AncestorsHere();
            }

            List<OrbitPoint> list = new List<OrbitPoint>();
            if (Math.Abs(C.Imaginary) < 1e-9)
            {
                for (OrbitPoint? point = At(0.35); point != null && point.C.Real > C.Real - 1e-9 && list.Count < 3; point = point.Doubled())
                {
                    list.Add(point);
                }
            }
            else
            {
                (Int32 low, Int32 lowPeriod, Int32 high, Int32 highPeriod) = (0, 1, 1, 1);
                Double turn = ((Gate.Phase / Math.Tau) + 1.0) % 1.0;
                for (Int32 period = 2; period <= Period && period <= 12; period = lowPeriod + highPeriod)
                {
                    Int32 jump = low + high;
                    Double middle = (Digits(jump, period) + 0.5) / ((1ul << period) - 1ul);
                    OrbitPoint? point = period == 2 ? At(0.35) : At(middle);
                    if (point != null)
                    {
                        list.Add(point);
                    }

                    if (Math.Abs(turn - (Double)jump / period) < 1e-9)
                    {
                        break;
                    }

                    if (turn < (Double)jump / period)
                    {
                        (high, highPeriod) = (jump, period);
                    }
                    else
                    {
                        (low, lowPeriod) = (jump, period);
                    }
                }
            }

            if (list.Count == 0 || list[^1] != this)
            {
                list.Add(this);
            }

            return list;
        }

        /// <summary>
        /// The bulb on the far side of this one. There every step of the orbit splits in two, so the tune has twice as
        /// many notes. Its outside angle is made of the two angles of this one, written one after the other.
        /// </summary>
        public OrbitPoint? Doubled()
        {
            if (_doubled != null || Period < 2 || Period > 12)
            {
                return _doubled;
            }

            if (Other != null)
            {
                _doubled = FindDoubled();
                return _doubled;
            }

            Complex[] across = Inwards(new Complex[] { -0.3, -0.6, -0.85, -1.0 });
            Complex edge = across[^1];
            Complex outward = (edge - across[^2]) / (edge - across[^2]).Magnitude;
            Double radius = (edge - C).Magnitude;
            Complex c = Centre(edge + outward * radius * 0.24, Period * 2);
            Boolean real = Math.Abs(C.Imaginary) < 1e-9;
            if (real)
            {
                c = c.Real;
            }

            Complex[] cycle = Orbit(c, Period * 2);
            if (cycle[Period].Magnitude < 1e-7 || (c - edge).Magnitude > radius)
            {
                return null;
            }

            Double[] order = real ? LeftToRight(cycle) : Around(cycle, c, Math.PI / Period);
            Boolean[] lower = Write(new Boolean[] { false, true });
            Boolean[] upper = Write(new Boolean[] { true, false });
            OrbitPoint point = new OrbitPoint(Period * 2, c, (c - edge).Magnitude, lower, upper, cycle, Number(order), Name + " x 2")
            {
                Gate = Gate,
                Stem = this,
                Jump = 1,
                Over = 2
            };
            List<Complex> way = new List<Complex>(Way);
            way.AddRange(across);
            way.AddRange(point.Inwards(new Complex[] { 0.9, 0.5 }));
            way.Add(c);
            point.Way = way.ToArray();
            _doubled = point;
            return point;
        }

        private static OrbitPoint Settled(OrbitPoint point)
        {
            List<Complex> way = new List<Complex> { InHeart(point.Gate) };
            if (point.Period > 1 && Math.Abs(point.C.Imaginary) > 1e-9)
            {
                way.Add(InHeart(point.Gate / point.Gate.Magnitude));
                way.AddRange(point.Inwards(new Complex[] { 0.9, 0.6, 0.3 }));
            }

            if (point.Period != 1)
            {
                way.Add(point.C);
            }

            point.Way = way.ToArray();
            return point;
        }

        /// <summary>
        /// The places in this bulb where a small push against the orbit shrinks by the given factor each round. The
        /// factor is 0 in the middle and has size 1 at the edge, where the orbit takes forever to settle.
        /// </summary>
        public Complex[] Inwards(Complex[] factors)
        {
            if (Other != null)
            {
                return Inwards(factors, out _);
            }

            Complex z = Complex.Zero;
            Complex c = C;
            Complex last = Complex.Zero;
            Complex[] places = new Complex[factors.Length];
            for (Int32 i = 0; i < factors.Length; i++)
            {
                Int32 steps = Math.Max(1, (Int32)Math.Ceiling((factors[i] - last).Magnitude / 0.08));
                for (Int32 step = 1; step <= steps; step++)
                {
                    Solve(ref z, ref c, last + (factors[i] - last) * step / steps);
                }

                last = factors[i];
                places[i] = Math.Abs(c.Imaginary) < 1e-12 ? c.Real : c;
            }

            return places;
        }

        /// <summary>One round through this bulb where every push shrinks by the same factor each time.</summary>
        public Complex[] Ring(Double factor)
        {
            Complex[] ring = Array.Empty<Complex>();
            foreach (Complex[]? found in RingInSteps(factor))
            {
                ring = found ?? ring;
            }

            return ring;
        }

        /// <summary>The same in small steps. The last one gives the ring.</summary>
        public IEnumerable<Complex[]?> RingInSteps(Double factor)
        {
            if (Period < 2)
            {
                yield return Array.Empty<Complex>();
                yield break;
            }

            factor = RingSize(factor);

            Complex[] factors = new Complex[RingPoints];
            for (Int32 i = 0; i < RingPoints; i++)
            {
                factors[i] = Complex.FromPolarCoordinates(factor, Math.Tau * i / RingPoints);
            }

            if (Leaves < 8)
            {
                yield return Inwards(factors);
                yield break;
            }

            Walk walk = new Walk(this);
            Complex[] places = new Complex[RingPoints];
            for (Int32 i = 0; i < RingPoints; i++)
            {
                places[i] = walk.To(factors[i]);
                yield return null;
            }

            yield return places;
        }

        /// <summary>How large the settling number is on that round.</summary>
        public Double RingSize(Double factor)
        {
            return Leaves == 1 ? factor : Math.Pow(factor, 1.0 / Leaves);
        }

        private const Int32 RingPoints = 48;

        /// <summary>Newton's method for the z and c where the orbit closes and shrinks a push by exactly this factor.</summary>
        private void Solve(ref Complex z, ref Complex c, Complex factor)
        {
            for (Int32 round = 0; round < 30; round++)
            {
                Bend(c, z, out Complex w, out Complex byZ, out Complex byC, out Complex byZZ, out Complex byZC);
                Complex open = w - z;
                Complex off = byZ - factor;
                Complex size = (byZ - 1.0) * byZC - byC * byZZ;
                Complex moveZ = (open * byZC - byC * off) / size;
                Complex moveC = ((byZ - 1.0) * off - byZZ * open) / size;
                z -= moveZ;
                c -= moveC;
                if (moveZ.Magnitude + moveC.Magnitude < 1e-14)
                {
                    break;
                }
            }
        }

        /// <summary>
        /// Where z is after one round, how that changes with z and with c, and how the first of those changes with both.
        /// In plain numbers for the same reason as in Follow: slope of c times z, slope of z squared, and so on.
        /// </summary>
        private void Bend(Complex c, Complex z, out Complex w, out Complex byZ, out Complex byC, out Complex byZZ, out Complex byZC)
        {
            (Double cx, Double cy, Double x, Double y) = (c.Real, c.Imaginary, z.Real, z.Imaginary);
            (Double zx, Double zy, Double px, Double py) = (1.0, 0.0, 0.0, 0.0);
            (Double ax, Double ay, Double bx, Double by) = (0.0, 0.0, 0.0, 0.0);
            for (Int32 k = 0; k < Period; k++)
            {
                Double next = 2.0 * (px * zx - py * zy + (x * bx - y * by));
                by = 2.0 * (py * zx + px * zy + (y * bx + x * by));
                bx = next;
                next = 2.0 * (zx * zx - zy * zy + (x * ax - y * ay));
                ay = 2.0 * (zy * zx + zx * zy + (y * ax + x * ay));
                ax = next;
                Double dx = 2.0 * x;
                Double dy = 2.0 * y;
                next = dx * px - dy * py + 1.0;
                py = dy * px + dx * py;
                px = next;
                next = dx * zx - dy * zy;
                zy = dy * zx + dx * zy;
                zx = next;
                next = x * x - y * y + cx;
                y = y * x + x * y + cy;
                x = next;
            }

            w = new Complex(x, y);
            byZ = new Complex(zx, zy);
            byC = new Complex(px, py);
            byZZ = new Complex(ax, ay);
            byZC = new Complex(bx, by);
        }

        /// <summary>
        /// The bulb on the edge of the big heart shape where orbits turn jump/period of a circle per step.
        /// </summary>
        public static OrbitPoint Bulb(Int32 jump, Int32 period)
        {
            Complex turn = Complex.FromPolarCoordinates(1.0, Math.Tau * jump / period);
            Complex root = turn / 2.0 - turn * turn / 4.0;
            Complex outward = turn / 2.0 - turn * turn / 2.0;
            Double size = Math.Sin(Math.PI * jump / period) / (period * period);
            Complex c = Centre(root + outward / outward.Magnitude * size, period);

            Complex[] cycle = Orbit(c, period);
            UInt64 angle = Digits(jump, period);
            return new OrbitPoint(period, c, size, Spell(angle, period), Spell(angle + 1ul, period), cycle, Number(Around(cycle, c, 0.0)), jump + "/" + period)
            {
                Gate = turn * 0.97,
                Stem = Heart,
                Jump = jump,
                Over = period
            };
        }

        /// <summary>Turning by jump/period and noting when it passes the start gives the digits, evenly spread like a Euclidean rhythm.</summary>
        private static UInt64 Digits(Int32 jump, Int32 period)
        {
            UInt64 angle = 0;
            for (Int32 k = 1; k <= period; k++)
            {
                Int32 place = k * jump % period;
                angle = angle << 1 | (place == 0 || place > period - jump ? 1ul : 0ul);
            }

            return angle;
        }

        /// <summary>How far around the resting point every step of the orbit lies, from the first step on.</summary>
        private static Double[] Around(Complex[] cycle, Complex c, Double slack)
        {
            Complex middle = (1.0 - Complex.Sqrt(1.0 - 4.0 * c)) / 2.0;
            Double from = (cycle[0] - middle).Phase;
            Double[] order = new Double[cycle.Length];
            for (Int32 k = 1; k < cycle.Length; k++)
            {
                Double around = Math.IEEERemainder((cycle[k] - middle).Phase - from, Math.Tau);
                order[k] = around < -slack ? around + Math.Tau : around;
            }

            return order;
        }

        private static Double[] LeftToRight(Complex[] cycle)
        {
            Double[] order = new Double[cycle.Length];
            for (Int32 k = 0; k < cycle.Length; k++)
            {
                order[k] = cycle[k].Real;
            }

            return order;
        }

        /// <summary>A place on the real axis. Here the points of the orbit are ordered from left to right.</summary>
        public static OrbitPoint Real(Double near, Int32 period, UInt64 angle, Double size, String name)
        {
            Complex c = period == 1 ? Complex.Zero : Centre(near, period);
            Complex[] cycle = Orbit(c, period);
            return new OrbitPoint(period, c, size, Spell(angle, period), Spell(angle + 1ul, period), cycle, Number(LeftToRight(cycle)), name)
            {
                Gate = period == 1 ? Complex.Zero : -0.97,
                Stem = period == 2 ? Heart : null,
                Jump = period == 2 ? 1 : 0,
                Over = period == 2 ? 2 : 0,
                LimbJump = 1,
                LimbOver = 2,
                Scale = period == 2 ? Complex.One : ScaleOf(c, period)
            };
        }

        /// <summary>A place whose orbit never repeats. Its points are sorted into eight notes.</summary>
        public static OrbitPoint Chaos(Double c, Int32 length)
        {
            Complex[] cycle = Orbit(c, length);
            Int32[] ranks = new Int32[length];
            Double low = c;
            Double high = c * c + c;
            for (Int32 k = 0; k < length; k++)
            {
                ranks[k] = Math.Clamp((Int32)((cycle[k].Real - low) / (high - low) * 8.0), 0, 7);
            }

            return new OrbitPoint(0, c, 0.12, Array.Empty<Boolean>(), Array.Empty<Boolean>(), cycle, ranks, "Chaos") { Gate = -0.97 };
        }

        /// <summary>Newton's method for the c whose orbit comes back to exactly 0.</summary>
        private static Complex Centre(Complex c, Int32 period)
        {
            for (Int32 round = 0; round < 40; round++)
            {
                Complex z = Complex.Zero;
                Complex slope = Complex.Zero;
                Follow(c, ref z, ref slope, period);
                Complex move = z / slope;
                c -= move;
                if (move.Magnitude < 1e-15)
                {
                    break;
                }
            }

            return c;
        }

        /// <summary>
        /// Follows an orbit for a number of steps, together with how much z moves when c moves a little. Written out in
        /// plain numbers, because a browser takes many times longer over complex ones.
        /// </summary>
        private static void Follow(Complex c, ref Complex z, ref Complex slope, Int32 steps)
        {
            Double cx = c.Real;
            Double cy = c.Imaginary;
            Double x = z.Real;
            Double y = z.Imaginary;
            Double sx = slope.Real;
            Double sy = slope.Imaginary;
            for (Int32 k = 0; k < steps; k++)
            {
                Double dx = 2.0 * x;
                Double dy = 2.0 * y;
                Double next = dx * sx - dy * sy + 1.0;
                sy = dy * sx + dx * sy;
                sx = next;
                next = x * x - y * y + cx;
                y = y * x + x * y + cy;
                x = next;
            }

            z = new Complex(x, y);
            slope = new Complex(sx, sy);
        }

        private static Complex[] Orbit(Complex c, Int32 length)
        {
            Complex[] orbit = new Complex[length];
            for (Int32 k = 1; k < length; k++)
            {
                orbit[k] = orbit[k - 1] * orbit[k - 1] + c;
            }

            return orbit;
        }

        private static Int32[] Number(Double[] order)
        {
            Int32[] ranks = new Int32[order.Length];
            for (Int32 i = 0; i < order.Length; i++)
            {
                for (Int32 j = 0; j < order.Length; j++)
                {
                    ranks[i] += order[j] < order[i] ? 1 : 0;
                }
            }

            return ranks;
        }
    }

    /// <summary>
    /// The way between two places that belong to different copies of the set. Both can be tiny next to the distance between
    /// them, so the view first opens up and then closes in again, and c moves as fast as the view is wide. There is no way
    /// inside the set, so c crosses the outside, where the Julia set falls apart into dust.
    /// </summary>
    public sealed class OrbitTrip
    {
        private const Double Least = 0.35;

        private readonly Complex _from;
        private readonly Complex _to;
        private readonly Double _opening;
        private readonly Double _closing;
        private readonly Double _split;
        private readonly Double _total;

        public OrbitTrip(OrbitPoint from, OrbitPoint to)
        {
            _from = from.C;
            _to = to.C;
            Distance = (_to - _from).Magnitude;
            _opening = Math.Max(Least, Math.Log(Distance / RoomAt(from)));
            _closing = Math.Max(Least, Math.Log(Distance / RoomAt(to)));
            _split = Math.Clamp(_opening / (_opening + _closing), 0.15, 0.85);
            _total = Travelled(1.0);
        }

        public Double Distance { get; }

        /// <summary>The part of the way after which the view starts to close in.</summary>
        public Double Split
        {
            get { return _split; }
        }

        private static Double RoomAt(OrbitPoint point)
        {
            return Math.Max(point.Size, point.Frame.Scale.Magnitude * 0.05);
        }

        private Double Travelled(Double part)
        {
            Double first = Math.Min(1.0, part / _split);
            Double second = Math.Max(0.0, (part - _split) / (1.0 - _split));
            return _split * (Math.Exp(_opening * (first - 1.0)) - Math.Exp(-_opening)) / _opening
                + (1.0 - _split) * (1.0 - Math.Exp(-_closing * second)) / _closing;
        }

        public Complex At(Double part)
        {
            return part >= 1.0 ? _to : _from + (_to - _from) * (Travelled(part) / _total);
        }

        /// <summary>How wide the view is on the way, between how wide it was and how wide it has to become.</summary>
        public Double Span(Double part, Double before, Double after, Double widest)
        {
            Double open = Math.Log(Math.Min(widest, Math.Max(Distance * 2.0, Math.Max(before, after))));
            return Math.Exp(part < _split
                ? Math.Log(before) + (open - Math.Log(before)) * (part / _split)
                : open + (Math.Log(after) - open) * ((part - _split) / (1.0 - _split)));
        }
    }

    public sealed class OrbitStop
    {
        public OrbitStop(OrbitPoint point, Int64 start, Int64 end)
        {
            Point = point;
            Start = start;
            End = end;
        }

        /// <summary>The move to the next stop takes the last bit of this one.</summary>
        public Double GlideSeconds { get; set; }

        /// <summary>The way to the next stop when that is in another copy of the set.</summary>
        public OrbitTrip? Trip { get; set; }

        public OrbitPoint Point { get; }

        public Int64 Start { get; }

        public Int64 End { get; }

        /// <summary>The round c makes here, or empty for a plain circle.</summary>
        public Complex[] Ring { get; init; } = Array.Empty<Complex>();

        /// <summary>Where on that round c starts, as a part of a turn.</summary>
        public Double Turn { get; init; }

        /// <summary>The way to the next stop. It stays inside the set, because outside it the curve falls apart.</summary>
        public Complex[] Route { get; set; } = Array.Empty<Complex>();
    }

    /// <summary>The walk through the set: where a piece is at any moment and which step of the orbit sounds.</summary>
    public sealed class OrbitPath
    {
        private readonly List<OrbitStop> _stops = new List<OrbitStop>();
        private readonly List<Int64> _markTimes = new List<Int64>();
        private readonly List<Int32> _markSteps = new List<Int32>();

        /// <summary>Length of a sixteenth note.</summary>
        public Int32 StepSamples { get; init; } = Score.StepSamples;

        /// <summary>The move to the next place inside the same copy of the set takes the last bit of a stop.</summary>
        public Double GlideSeconds { get; init; } = 0.5;

        /// <summary>The size of the settling number on the rings where c goes round.</summary>
        public Double Settling { get; set; }

        /// <summary>The set inside the bulb where the music is, or null when the music does not follow one.</summary>
        public InnerSet? Inner { get; set; }

        /// <summary>The set that this is a walk through.</summary>
        public FormulaSet Set { get; init; } = FormulaSet.Plain;

        /// <summary>One round inside a bulb takes two bars.</summary>
        private Double SwaySeconds
        {
            get { return 32.0 * StepSamples / Bits.SampleRate; }
        }

        public void Add(OrbitPoint point, Int64 start, Int64 end)
        {
            Add(point, start, end, Array.Empty<Complex>());
        }

        public void Add(OrbitPoint point, Int64 start, Int64 end, Complex[] ring, Double turn = 0.0)
        {
            if (_stops.Count > 0 && _stops[^1].Point != point)
            {
                OrbitStop last = _stops[^1];
                if (last.Point.Frame == point.Frame && !last.Point.IsLoose && !point.IsLoose)
                {
                    last.Route = Travel(last.Point, point);
                }
                else
                {
                    last.Trip = new OrbitTrip(last.Point, point);
                    last.GlideSeconds = Math.Min(TripSeconds, (Double)(last.End - last.Start) / Bits.SampleRate);
                }
            }

            _stops.Add(new OrbitStop(point, start, end) { Ring = ring, Turn = turn, GlideSeconds = GlideSeconds });
        }

        /// <summary>The way into a copy or out of it takes a bar.</summary>
        private Double TripSeconds
        {
            get { return (Double)Score.BarSteps * StepSamples / Bits.SampleRate; }
        }

        /// <summary>
        /// A copy of the walk up to a moment, so that it can go on from there in any direction while the picture still
        /// reads the old one.
        /// </summary>
        public OrbitPath Until(Int64 end)
        {
            OrbitPath path = new OrbitPath { StepSamples = StepSamples, GlideSeconds = GlideSeconds, Settling = Settling, Inner = Inner, Set = Set };
            foreach (OrbitStop stop in _stops)
            {
                if (stop.Start < end)
                {
                    path._stops.Add(stop);
                }
            }

            if (path._stops.Count > 0)
            {
                OrbitStop last = path._stops[^1];
                path._stops[^1] = new OrbitStop(last.Point, last.Start, Math.Min(last.End, end)) { Ring = last.Ring, Turn = last.Turn, GlideSeconds = GlideSeconds };
            }

            for (Int32 i = 0; i < _markTimes.Count && _markTimes[i] < end; i++)
            {
                path.Mark(_markTimes[i], _markSteps[i]);
            }

            return path;
        }

        /// <summary>The place in the set at a moment: circling slowly within its bulb, then on to the next one.</summary>
        public Complex PlaceAt(Double seconds)
        {
            OrbitStop stop = StopAt(seconds);
            Double glide = stop.Route.Length == 0 && stop.Trip == null ? 0.0 : GlideAt(seconds);
            Double age = seconds - (Double)stop.Start / Bits.SampleRate;
            Double left = (Double)stop.End / Bits.SampleRate - seconds;
            if (glide > 0.0 && stop.Trip != null)
            {
                return stop.Trip.At(glide);
            }

            // The circling has to end before the move starts: some ways out are only a line wide.
            Double size = Math.Clamp(age, 0.0, 1.0) * Math.Clamp((left - stop.GlideSeconds) * 4.0, 0.0, 1.0);
            Complex place = stop.Point.C + size * AroundMiddle(stop, stop.Turn + age / SwaySeconds);
            if (glide <= 0.0)
            {
                return place;
            }

            Complex[] route = stop.Route;
            Double total = 0.0;
            for (Int32 i = 1; i < route.Length; i++)
            {
                total += (route[i] - route[i - 1]).Magnitude;
            }

            Double way = total * glide;
            for (Int32 i = 1; i < route.Length; i++)
            {
                Double length = (route[i] - route[i - 1]).Magnitude;
                if (way <= length || i == route.Length - 1)
                {
                    return route[i - 1] + (route[i] - route[i - 1]) * Math.Min(1.0, way / Math.Max(length, 1e-12));
                }

                way -= length;
            }

            return place;
        }

        /// <summary>
        /// What is left of a small push against the orbit after one round, and how far it has turned. In the middle of a
        /// bulb that is 0. While c circles, the size stays the same and the angle goes round with it.
        /// </summary>
        public Complex SettlingAt(Double seconds)
        {
            OrbitStop stop = StopAt(seconds);
            Double age = seconds - (Double)stop.Start / Bits.SampleRate;
            Double left = (Double)stop.End / Bits.SampleRate - seconds;
            Double size = Math.Clamp(age, 0.0, 1.0) * Math.Clamp((left - stop.GlideSeconds) * 4.0, 0.0, 1.0);
            return stop.Ring.Length == 0 ? Complex.Zero : Complex.FromPolarCoordinates(size * stop.Point.RingSize(Settling), Math.Tau * (stop.Turn + age / SwaySeconds));
        }

        /// <summary>
        /// A bulb as a series in powers of the settling number: its middle, and then what each next power adds. The round
        /// through the bulb is a circle of settling numbers, so its overtones are the terms. Empty when there is no bulb.
        /// </summary>
        public Complex[] ShapeOf(OrbitStop stop)
        {
            Complex[] shape = new Complex[ShapeTerms];
            if (stop.Point.IsHeart)
            {
                return stop.Point.Set.HeartShape;
            }

            Complex[] ring = stop.Ring;
            if (ring.Length == 0 || Settling <= 0.0)
            {
                return Array.Empty<Complex>();
            }

            Complex middle = stop.Point.C;
            Double size = stop.Point.RingSize(Settling);
            for (Int32 k = 1; k < ShapeTerms; k++)
            {
                for (Int32 i = 0; i < ring.Length; i++)
                {
                    shape[k] += (ring[i] - middle) * Complex.FromPolarCoordinates(1.0, -Math.Tau * i * k / ring.Length);
                }

                shape[k] /= ring.Length * Math.Pow(size, k);
            }

            shape[0] = middle;
            return shape;
        }

        private const Int32 ShapeTerms = 7;

        private static Complex AroundMiddle(OrbitStop stop, Double turns)
        {
            Complex[] ring = stop.Ring;
            if (ring.Length == 0)
            {
                return stop.Point.Sway * Complex.FromPolarCoordinates(1.0, Math.Tau * turns);
            }

            Double at = (turns - Math.Floor(turns)) * ring.Length;
            Int32 whole = (Int32)at % ring.Length;
            return ring[whole] + (ring[(whole + 1) % ring.Length] - ring[whole]) * (at - Math.Floor(at)) - stop.Point.C;
        }

        /// <summary>
        /// Bulbs only touch the big heart shape in one point each, so the way from one to the next leads through
        /// that point, along the inside of the heart, and out through the other point.
        /// </summary>
        private static Complex[] Travel(OrbitPoint from, OrbitPoint to)
        {
            if (from.Set.IsPlain && from.C.Imaginary == 0.0 && to.C.Imaginary == 0.0)
            {
                return new Complex[] { from.C, to.C };
            }

            List<Complex> route = new List<Complex>();
            if (from.Way.Length == 0 || to.Way.Length == 0)
            {
                route.Add(from.C);
                AlongHeart(route, from.Set, from.Gate, to.Gate, from.Gate.Phase);
                route.Add(to.C);
                return route.ToArray();
            }

            // Back along the way in, up to where both ways are still the same.
            Int32 same = 0;
            while (same < from.Way.Length && same < to.Way.Length && from.Way[same] == to.Way[same])
            {
                same++;
            }

            for (Int32 i = from.Way.Length - 1; i >= Math.Max(0, same - 1); i--)
            {
                route.Add(from.Way[i]);
            }

            if (same == 0)
            {
                AlongHeart(route, from.Set, from.Gate, to.Gate, from.Gate == Complex.Zero ? to.Gate.Phase : from.Gate.Phase);
            }

            for (Int32 i = same; i < to.Way.Length; i++)
            {
                route.Add(to.Way[i]);
            }

            return route.ToArray();
        }

        private static void AlongHeart(List<Complex> route, FormulaSet set, Complex from, Complex to, Double phase)
        {
            const Int32 Steps = 48;
            List<Complex> factors = new List<Complex>();
            Double radius = from.Magnitude;
            Double turn = to == Complex.Zero ? 0.0 : to.Phase - phase;
            turn -= Math.Tau * Math.Round(turn / Math.Tau);
            for (Int32 i = 0; i <= Steps; i++)
            {
                Double part = (Double)i / Steps;
                Complex m = Complex.FromPolarCoordinates(radius + (to.Magnitude - radius) * part, phase + turn * part);
                if (!set.IsPlain)
                {
                    factors.Add(m);
                    continue;
                }

                Complex c = OrbitPoint.InHeart(m);

                // On the needle even a rounding error sideways would end up outside the set.
                route.Add(Math.Abs(c.Imaginary) < 1e-12 ? c.Real : c);
            }

            if (factors.Count > 0)
            {
                // Next to a root of c a part of the body can be missing. Then the way goes straight across.
                Complex[] places = set.Heart.Inwards(factors.ToArray());
                route.AddRange(Array.FindAll(places, new Predicate<Complex>(static c => Complex.IsFinite(c))));
            }
        }

        /// <summary>Remembers which step of the orbit the leading part plays from here on.</summary>
        public void Mark(Int64 start, Int32 step)
        {
            _markTimes.Add(start);
            _markSteps.Add(step);
        }

        public OrbitStop StopAt(Double seconds)
        {
            Int64 sample = (Int64)(seconds * Bits.SampleRate);
            Int32 at = 0;
            while (at + 1 < _stops.Count && _stops[at + 1].Start <= sample)
            {
                at++;
            }

            return _stops[at];
        }

        public Int32 StepAt(Double seconds)
        {
            Int32 at = _markTimes.BinarySearch((Int64)(seconds * Bits.SampleRate));
            at = at >= 0 ? at : ~at - 1;
            return at < 0 ? 0 : _markSteps[at];
        }

        /// <summary>The stop after this one, or the same one at the end of the piece.</summary>
        public OrbitStop After(OrbitStop stop)
        {
            return _stops[Math.Min(_stops.IndexOf(stop) + 1, _stops.Count - 1)];
        }

        /// <summary>The stop before this one, or the same one at the start of the piece.</summary>
        public OrbitStop Before(OrbitStop stop)
        {
            return _stops[Math.Max(_stops.IndexOf(stop) - 1, 0)];
        }

        /// <summary>How far the move to the next stop is, from 0 to 1.</summary>
        public Double GlideAt(Double seconds)
        {
            OrbitStop stop = StopAt(seconds);
            Double left = (Double)stop.End / Bits.SampleRate - seconds;
            Double part = Math.Clamp(1.0 - left / stop.GlideSeconds, 0.0, 1.0);
            return part * part * (3.0 - 2.0 * part);
        }
    }
}

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;

namespace Bitwave.Audio
{
    /// <summary>
    /// The set of a formula: every c for which the orbit that starts at the critical point stays near. Without a formula
    /// it is the Mandelbrot set, which has its own exact ways to find places. For any other formula the places are found
    /// with only its slopes. The middle is where the critical point stays put. From there the edge follows, and on the edge
    /// the bulbs.
    /// </summary>
    public sealed class FormulaSet
    {
        /// <summary>The Mandelbrot set.</summary>
        public static readonly FormulaSet Plain = new FormulaSet();

        private const Int32 GridSize = 80;

        private readonly ThreadLocal<FormulaRun>? _run;
        private readonly Boolean _still;
        private readonly Complex _start;
        private readonly OrbitPoint? _heart;
        private readonly ConcurrentDictionary<Int32, OrbitPoint?> _bulbs = new ConcurrentDictionary<Int32, OrbitPoint?>();
        private readonly Lazy<Complex[]> _heartShape;

        private FormulaSet()
        {
            Degree = 2;
            Fold = 2;
            Middle = new Complex(-0.68, 0.0);
            Span = 2.7;
            InnerMiddle = -0.7;
            InnerReach = 1.35;
            Room = 0.5;
            OrbitSize = 1.0;
            _heartShape = new Lazy<Complex[]>(new Func<Complex[]>(static () => new Complex[] { 0.0, 0.5, -0.25, 0.0, 0.0, 0.0, 0.0 }));
        }

        public FormulaSet(Formula formula)
        {
            Formula = formula;
            Degree = formula.Degree;
            EdgeBits = Degree < 8 ? 8 : Math.Min(6, Formula.HighestPower / Degree);
            _run = new ThreadLocal<FormulaRun>(new Func<FormulaRun>(() => new FormulaRun(formula)));
            _heartShape = new Lazy<Complex[]>(new Func<Complex[]>(FindHeartShape));
            (_start, _still) = FindStart();
            Fold = FindFold();
            if (Degree > 8 && !LeadCounts())
            {
                throw new FormulaException("With a power this high, the numbers in front of the other powers of z have to be smaller.");
            }

            _heart = OrbitPoint.FindHeart(this);
            if (_heart == null)
            {
                throw new FormulaException("In this set I can't find a place where the orbit comes to rest, so there is nowhere for a song to start.");
            }

            Room = MeasureHeart();
            (Middle, Span, InnerMiddle, InnerReach) = Measure();
            OrbitSize = MeasureOrbits() / 0.62;
            _heart.Widen(Span / Plain.Span);

            // A song needs a bulb to live in and others to go to.
            Int32 homes = 0;
            for (Int32 over = 3; over <= 5; over++)
            {
                homes += Bulb(1, over, 0) == null ? 0 : 1;
                homes += Bulb(over - 1, over, 0) == null ? 0 : 1;
            }

            if (homes < 3)
            {
                throw new FormulaException("The body of this set has no bulbs that I can find, so there are no tunes in it.");
            }
        }

        /// <summary>The set for a formula. Whatever way z^2 + c is written, that is the Mandelbrot set.</summary>
        public static FormulaSet Of(String formula)
        {
            Formula read = Formula.Read(formula);
            return read.IsPlain ? Plain : new FormulaSet(read);
        }

        /// <summary>The formula, or null for z^2 + c.</summary>
        public Formula? Formula { get; }

        public Boolean IsPlain
        {
            get { return Formula == null; }
        }

        /// <summary>Far out the formula is this power of z. After one step a point runs this many times as fast.</summary>
        public Int32 Degree { get; }

        /// <summary>
        /// Beyond 2 to this power only the highest power of z counts. There the rings of tiles around the set begin. From
        /// z^8 up it is less, because the next step after that still has to fit in the numbers of a graphics chip.
        /// </summary>
        public Int32 EdgeBits { get; } = 8;

        /// <summary>Close to the critical point the formula is this power of z. The copies in the set are those of z to this power, plus c.</summary>
        public Int32 Fold { get; }

        public String Text
        {
            get { return Formula?.Text ?? "z^2 + c"; }
        }

        /// <summary>The equation of the curve, for on the page.</summary>
        public String Caption
        {
            get { return Formula?.Caption ?? "~z~(2~\u03B8~) = ~z~(~\u03B8~)^{2} + ~c~"; }
        }

        /// <summary>The middle of the largest body, where the sound is closest to a pure sine.</summary>
        public OrbitPoint Heart
        {
            get { return _heart ?? OrbitPoint.Heart; }
        }

        /// <summary>The middle of the whole set on the map, and how much of the plane it takes.</summary>
        public Complex Middle { get; }

        public Double Span { get; }

        /// <summary>The disc that just holds the whole set.</summary>
        public Complex InnerMiddle { get; }

        public Double InnerReach { get; }

        /// <summary>How far the largest body stretches from its middle.</summary>
        public Double Room { get; }

        /// <summary>How far orbits usually go from the critical point, next to those of the Mandelbrot set.</summary>
        public Double OrbitSize { get; }

        /// <summary>The set that the copies in this set are copies of.</summary>
        public FormulaSet Base
        {
            get { return Fold == 2 ? Plain : Bases.GetOrAdd(Fold, new Func<Int32, FormulaSet>(static fold => new FormulaSet(Formula.Read("z^" + fold + " + c")))); }
        }

        private static readonly ConcurrentDictionary<Int32, FormulaSet> Bases = new ConcurrentDictionary<Int32, FormulaSet>();

        /// <summary>The largest body as a series in powers of its settling number.</summary>
        public Complex[] HeartShape
        {
            get { return _heartShape.Value; }
        }

        internal FormulaRun Run
        {
            get { return _run!.Value!; }
        }

        /// <summary>The place that belongs to a point on the rim, or null for the few points that lead to chaos.</summary>
        public OrbitPoint? At(Double turn)
        {
            if (IsPlain)
            {
                return OrbitPoint.At(turn);
            }

            // Going round the rim once can mean going round the largest body several times.
            Double parts = turn * Heart.Leaves;
            Int32 sector = Math.Clamp((Int32)parts, 0, Heart.Leaves - 1);
            OrbitPoint? place = OrbitPoint.At(parts - sector);
            return place == null ? null : Twin(place, sector);
        }

        /// <summary>The place at this part of the rim, on the same side of the largest body as another place.</summary>
        public OrbitPoint? At(Double turn, OrbitPoint beside)
        {
            OrbitPoint? place = OrbitPoint.At(turn);
            return IsPlain || place == null ? place : Twin(place, beside.Side);
        }

        /// <summary>A place where the orbit never repeats, or at least not within the time of a song part.</summary>
        public OrbitPoint? Needle(Double part, OrbitPoint beside)
        {
            return IsPlain ? OrbitPoint.Needle(part) : OrbitPoint.FindNeedle(this, part, beside.Side);
        }

        /// <summary>The bulb on the largest body where orbits turn jump/over of a circle per step.</summary>
        internal OrbitPoint? Bulb(Int32 jump, Int32 over, Int32 sector)
        {
            if (IsPlain)
            {
                return OrbitPoint.Primary(jump, over);
            }

            Int32 key = (sector * 100 + over) * 100 + jump;
            return _bulbs.TryGetValue(key, out OrbitPoint? known) ? known : _bulbs.GetOrAdd(key, OrbitPoint.FindBulb(this, jump, over, sector));
        }

        /// <summary>The place in this set that lies where the given one lies in its own set.</summary>
        internal OrbitPoint? Twin(OrbitPoint place, Int32 sector)
        {
            return place.TwinIn(this, sector % Heart.Leaves);
        }

        /// <summary>How the curve is turned so that both speakers are equally loud.</summary>
        public Double TurnOf(Complex c)
        {
            if (IsPlain)
            {
                return JuliaWave.TurnOf(c);
            }

            FormulaCurve curve = new FormulaCurve(Formula!, 4);
            curve.MoveTo(c, 4);
            return curve.Turn;
        }

        /// <summary>The critical point: the only place that f does not turn or stretch but folds. Every orbit starts there.</summary>
        public Complex Start(Complex c)
        {
            return IsPlain ? Complex.Zero : _still ? _start : StartFrom(_start, c);
        }

        private Complex StartFrom(Complex z, Complex c)
        {
            FormulaRun run = Run;
            run.C = c;
            Complex before = Complex.NaN;
            for (Int32 round = 0; round < 60; round++)
            {
                run.Look(z, Formula.ByZZ);
                Complex bend = run.Get(Formula.ByZZ);
                Complex slope = run.Get(Formula.ByZ);
                if (slope == Complex.Zero || bend == Complex.Zero)
                {
                    break;
                }

                Complex move = slope / bend;

                // Where f folds many times this creeps up in steps that shrink evenly. Then it goes to the end of them at once.
                Double left = move.Magnitude / before.Magnitude;
                Boolean creeps = Degree > 8 && round > 3 && left is > 0.6 and < 0.995 && (move / before - left).Magnitude < 0.01;
                before = creeps ? Complex.NaN : move;
                z -= creeps ? move / (1.0 - left) : move;
                if (move.Magnitude < 1e-15)
                {
                    break;
                }
            }

            return z;
        }

        /// <summary>How the critical point moves when c moves a little.</summary>
        public Complex StartSlope(Complex c, Complex start)
        {
            if (_still)
            {
                return Complex.Zero;
            }

            FormulaRun run = Run;
            run.C = c;
            run.Look(start, Formula.ByZC);
            return -run.Get(Formula.ByZC) / run.Get(Formula.ByZZ);
        }

        public Boolean StartsStill
        {
            get { return _still; }
        }

        /// <summary>From where the critical point is searched when it moves with c.</summary>
        public Complex StartNear
        {
            get { return _start; }
        }

        /// <summary>Whether the highest power of z has just 1 in front of it. Then the outside needs no correction.</summary>
        public Boolean LeadIsOne
        {
            get
            {
                Boolean one = true;
                Double far = Math.Pow(10.0, Math.Min(6.0, 280.0 / Degree));
                foreach (Complex c in new Complex[] { new Complex(0.31, 0.17), new Complex(-0.42, 0.55) })
                {
                    FormulaRun run = Run;
                    run.C = c;
                    one &= (run.Step(far) / Math.Pow(far, Degree) - 1.0).Magnitude < 1e-4;
                }

                return one;
            }
        }

        /// <summary>Whether almost only the highest power of z counts where the tiles begin. One step makes the rest this many times smaller.</summary>
        private Boolean LeadCounts()
        {
            Double near = Math.ScaleB(1.0, EdgeBits);
            Double far = Math.Pow(10.0, Math.Min(6.0, 280.0 / Degree));
            foreach (Complex c in new Complex[] { new Complex(0.31, 0.17), new Complex(-0.42, 0.55) })
            {
                FormulaRun run = Run;
                run.C = c;
                Complex lead = run.Step(far) / Math.Pow(far, Degree);
                for (Int32 i = 0; i < 16; i++)
                {
                    Complex way = Complex.FromPolarCoordinates(1.0, Math.Tau * (i + 0.3) / 16.0);
                    Complex apart = run.Step(way * near) / Math.Pow(near, Degree) * Complex.FromPolarCoordinates(1.0, -Math.IEEERemainder(way.Phase * Degree, Math.Tau)) / lead;
                    if (!(Complex.Log(apart).Magnitude < 0.06 * Degree))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        /// <summary>Looks for the critical point closest to 0. For most formulas it is the same for every c.</summary>
        private (Complex Start, Boolean Still) FindStart()
        {
            Complex[] places = { new Complex(0.31, 0.17), new Complex(-0.42, 0.55), new Complex(0.9, -0.63) };
            Complex[] tries = { Complex.Zero, new Complex(0.05, 0.02), new Complex(0.4, 0.1), new Complex(-0.4, 0.1), new Complex(0.1, 0.8), new Complex(0.1, -0.8), new Complex(1.2, 0.3), new Complex(-1.2, 0.3), new Complex(2.5, -0.4) };
            Complex best = Complex.Zero;
            Boolean found = false;
            FormulaRun run = Run;
            foreach (Complex from in tries)
            {
                Complex first = StartFrom(from, places[0]);
                Boolean same = Complex.IsFinite(first);
                foreach (Complex c in places)
                {
                    run.C = c;
                    run.Look(first, Formula.ByZ);
                    same &= run.Get(Formula.ByZ).Magnitude < 1e-9;
                }

                // Several critical points can lie equally far out. Then the one on the right, or else the upper one, counts.
                if (same && (!found || first.Magnitude < best.Magnitude - 1e-6 || (first.Magnitude < best.Magnitude + 1e-6 && first.Real + first.Imaginary * 0.01 > best.Real + best.Imaginary * 0.01 + 1e-6)))
                {
                    best = first;
                    found = true;
                }
            }

            if (found)
            {
                best = new Complex(Tidy(best.Real), Tidy(best.Imaginary));
            }

            return found ? (best, true) : (new Complex(0.23, 0.11), false);
        }

        private static Double Tidy(Double value)
        {
            Double rounded = Math.Round(value * 64.0) / 64.0;
            return Math.Abs(value - rounded) < 1e-5 ? rounded : value;
        }

        /// <summary>How often f folds at the critical point: twice for z^2, three times for z^3.</summary>
        private Int32 FindFold()
        {
            Complex c = new Complex(0.2371, 0.1183);
            Complex start = Start(c);
            FormulaRun run = Run;
            run.C = c;
            Double near = 0.0;
            Double far = 0.0;
            for (Int32 i = 0; i < 16; i++)
            {
                Complex way = Complex.FromPolarCoordinates(0.01, Math.Tau * i / 16.0);
                run.Look(start + way, Formula.ByZ);
                near += Math.Log(run.Get(Formula.ByZ).Magnitude);
                run.Look(start + way * 2.0, Formula.ByZ);
                far += Math.Log(run.Get(Formula.ByZ).Magnitude);
            }

            return Math.Clamp((Int32)Math.Round((far - near) / 16.0 / Math.Log(2.0)) + 1, 2, Degree);
        }

        /// <summary>The number in front of that fold: f is its value at the critical point plus this times the distance to the power Fold.</summary>
        internal Complex FoldStrength(Complex c, Complex start)
        {
            FormulaRun run = Run;
            run.C = c;
            if (Fold == 2)
            {
                run.Look(start, Formula.ByZZ);
                return run.Get(Formula.ByZZ) * 0.5;
            }

            // A high power of something small is nothing, so then the circle is wider.
            Int32 Points = Fold <= 8 ? 24 : 2 * Degree + 8;
            Double Size = Fold <= 8 ? 0.25 : 0.9;
            Complex sum = Complex.Zero;
            for (Int32 i = 0; i < Points; i++)
            {
                Complex way = Complex.FromPolarCoordinates(1.0, Math.Tau * i / Points);
                sum += run.Step(start + way * Size) * Complex.FromPolarCoordinates(1.0, -Math.Tau * i * Fold / Points);
            }

            return sum / (Points * Math.Pow(Size, Fold));
        }

        /// <summary>Follows the critical orbit for a number of steps, with how much its end moves when c moves a little.</summary>
        internal void Follow(Complex c, Int32 steps, out Complex z, out Complex slope)
        {
            z = Start(c);
            slope = StartSlope(c, z);
            FormulaRun run = Run;
            run.C = c;
            for (Int32 k = 0; k < steps; k++)
            {
                run.Look(z, Formula.ByC);
                slope = run.Get(Formula.ByZ) * slope + run.Get(Formula.ByC);
                z = run.Get(Formula.Next);
            }
        }

        public Complex[] Orbit(Complex c, Int32 length)
        {
            Complex[] orbit = new Complex[length];
            orbit[0] = Start(c);
            FormulaRun run = Run;
            run.C = c;
            for (Int32 k = 1; k < length; k++)
            {
                orbit[k] = run.Step(orbit[k - 1]);
            }

            return orbit;
        }

        /// <summary>
        /// Where z is after some steps, how that changes with z and with c, and how the first of those changes with both.
        /// </summary>
        private void Bend(FormulaRun run, Complex z, Int32 steps, out Complex w, out Complex byZ, out Complex byC, out Complex byZZ, out Complex byZC)
        {
            w = z;
            byZ = Complex.One;
            byC = Complex.Zero;
            byZZ = Complex.Zero;
            byZC = Complex.Zero;
            for (Int32 k = 0; k < steps; k++)
            {
                run.Look(w, Formula.ByZC);
                Complex slope = run.Get(Formula.ByZ);
                Complex bend = run.Get(Formula.ByZZ);
                byZC = (bend * byC + run.Get(Formula.ByZC)) * byZ + slope * byZC;
                byZZ = bend * byZ * byZ + slope * byZZ;
                byC = slope * byC + run.Get(Formula.ByC);
                byZ = slope * byZ;
                w = run.Get(Formula.Next);
            }
        }

        /// <summary>Newton's method for the z and c where the orbit closes and shrinks a push by exactly this factor.</summary>
        internal Boolean Solve(ref Complex z, ref Complex c, Complex factor, Int32 period)
        {
            FormulaRun run = Run;
            Double last = 1.0;
            for (Int32 round = 0; round < 40; round++)
            {
                run.C = c;
                Bend(run, z, period, out Complex w, out Complex byZ, out Complex byC, out Complex byZZ, out Complex byZC);
                Complex open = w - z;
                Complex off = byZ - factor;
                Complex size = (byZ - 1.0) * byZC - byC * byZZ;
                Complex moveZ = (open * byZC - byC * off) / size;
                Complex moveC = ((byZ - 1.0) * off - byZZ * open) / size;
                if (!Complex.IsFinite(moveZ) || !Complex.IsFinite(moveC))
                {
                    return false;
                }

                z -= moveZ;
                c -= moveC;
                last = moveZ.Magnitude + moveC.Magnitude;
                if (last < 1e-14 * (1.0 + c.Magnitude))
                {
                    break;
                }
            }

            return last < 1e-8 * (1.0 + c.Magnitude);
        }

        /// <summary>Newton's method for the c whose orbit comes back to exactly the critical point. Says whether it settled.</summary>
        internal Boolean Centre(ref Complex c, Int32 period)
        {
            Complex move = Complex.One;
            for (Int32 round = 0; round < 60 && move.Magnitude >= 1e-15; round++)
            {
                Follow(c, period, out Complex z, out Complex slope);
                Complex start = Start(c);
                move = (z - start) / (slope - StartSlope(c, start));
                if (!Complex.IsFinite(move))
                {
                    return z == start;
                }

                c -= move;
            }

            return move.Magnitude < 1e-7;
        }

        /// <summary>
        /// The same for a middle where a root of c starts. There the root makes every step as large as the one before. With
        /// c = s^2 the root is gone.
        /// </summary>
        internal Boolean CentreAtRoot(ref Complex c)
        {
            Complex root = Complex.Sqrt(c);
            Complex move = Complex.One;
            for (Int32 round = 0; round < 60 && move.Magnitude >= 1e-15; round++)
            {
                c = root * root;
                if (c == Complex.Zero)
                {
                    return true;
                }

                Follow(c, 1, out Complex z, out Complex slope);
                Complex start = Start(c);
                move = (z - start) / ((slope - StartSlope(c, start)) * 2.0 * root);
                if (!Complex.IsFinite(move))
                {
                    return false;
                }

                root -= move;
            }

            c = root * root;
            return move.Magnitude < 1e-7 && c.Magnitude < 1e-9;
        }

        /// <summary>The z that stays put for a c, found from one close by.</summary>
        internal Complex Rest(Complex z, Complex c)
        {
            FormulaRun run = Run;
            run.C = c;
            for (Int32 round = 0; round < 30; round++)
            {
                run.Look(z, Formula.ByZ);
                Complex move = (run.Get(Formula.Next) - z) / (run.Get(Formula.ByZ) - 1.0);
                if (!Complex.IsFinite(move))
                {
                    break;
                }

                z -= move;
                if (move.Magnitude < 1e-15)
                {
                    break;
                }
            }

            return z;
        }

        internal Complex SlopeAt(Complex z, Complex c)
        {
            FormulaRun run = Run;
            run.C = c;
            run.Look(z, Formula.ByZ);
            return run.Get(Formula.ByZ);
        }

        /// <summary>After how many steps the critical orbit is on its way out, or the most when it stays.</summary>
        internal Int32 Stays(Complex c, Int32 most)
        {
            const Double Far = 1e6;
            Complex z = Start(c);
            FormulaRun run = Run;
            run.C = c;
            for (Int32 k = 0; k < most; k++)
            {
                z = run.Step(z);
                if (!(z.Real * z.Real + z.Imaginary * z.Imaginary < Far))
                {
                    return k;
                }
            }

            return most;
        }

        /// <summary>The potential of the critical point. The curve breaks apart exactly there. Inside the set this is 0.</summary>
        internal Double Potential(Complex c)
        {
            const Int32 Most = 1 << 11;
            Double far = Math.Pow(10.0, Math.Min(12.0, 280.0 / Degree / 2.0));
            Complex z = Start(c);
            FormulaRun run = Run;
            run.C = c;
            for (Int32 k = 1; k <= Most; k++)
            {
                Complex next = run.Step(z);
                Double size = next.Magnitude;
                if (size > far)
                {
                    Double lead = Math.Log(size) - Degree * Math.Log(z.Magnitude);
                    return (Math.Log(size) + lead / (Degree - 1)) * Math.Pow(Degree, -k);
                }

                z = next;
            }

            return 0.0;
        }

        private Double MeasureHeart()
        {
            const Int32 Points = 24;
            Complex[] factors = new Complex[Points];
            for (Int32 i = 0; i < Points; i++)
            {
                factors[i] = Complex.FromPolarCoordinates(0.95, Math.Tau * (i + 0.5) / Points);
            }

            // Next to a root a part of the body can be missing.
            Double sum = 0.0;
            Int32 found = 0;
            foreach (Complex factor in factors)
            {
                Complex c = Heart.Inwards(new Complex[] { factor })[0];
                if (Complex.IsFinite(c))
                {
                    sum += (c - Heart.C).Magnitude;
                    found++;
                }
            }

            return sum / Math.Max(1, found);
        }

        /// <summary>
        /// Looks where the set is with two grids, a coarse one around the largest body and a fine one around what that
        /// found. Threads are thinner than any grid, so places where the orbit stays for a while count as well.
        /// </summary>
        private (Complex Middle, Double Span, Complex InnerMiddle, Double InnerReach) Measure()
        {
            const Int32 Long = 13;
            Complex middle = Heart.C;
            Double half = Room * 7.0;
            Complex low = middle;
            Complex high = middle;
            List<Complex> inside = new List<Complex>();
            for (Int32 pass = 0; pass < 2; pass++)
            {
                inside.Clear();
                (low, high) = (new Complex(1e9, 1e9), new Complex(-1e9, -1e9));
                Double cell = half * 2.0 / GridSize;
                for (Int32 i = 0; i < GridSize * GridSize; i++)
                {
                    Complex c = middle + new Complex((i % GridSize + 0.5) * cell - half, (i / GridSize + 0.5) * cell - half);
                    if (Stays(c, Long) >= Long)
                    {
                        inside.Add(c);
                        low = new Complex(Math.Min(low.Real, c.Real), Math.Min(low.Imaginary, c.Imaginary));
                        high = new Complex(Math.Max(high.Real, c.Real), Math.Max(high.Imaginary, c.Imaginary));
                    }
                }

                if (inside.Count == 0 || inside.Count > GridSize * GridSize * (pass == 0 ? 0.6 : 0.95))
                {
                    throw new FormulaException("For almost every c this formula never runs away, so its set has no edge to walk along.");
                }

                middle = (low + high) * 0.5;
                half = Math.Max(high.Real - low.Real, high.Imaginary - low.Imaginary) * 0.5 + cell;
            }

            Double reach = 0.0;
            foreach (Complex c in inside)
            {
                reach = Math.Max(reach, (c - middle).Magnitude);
            }

            return (middle, half * 2.0 * 1.08, middle, reach * 1.04);
        }

        private Double MeasureOrbits()
        {
            const Int32 Points = 16;
            Complex[] factors = new Complex[Points];
            for (Int32 i = 0; i < Points; i++)
            {
                factors[i] = Complex.FromPolarCoordinates(0.9, Math.Tau * (i + 0.5) / Points);
            }

            Double sum = 0.0;
            Int32 found = 0;
            foreach (Complex factor in factors)
            {
                Complex c = Heart.Inwards(new Complex[] { factor })[0];
                if (!Complex.IsFinite(c))
                {
                    continue;
                }

                found++;
                Double most = 0.0;
                Complex[] orbit = Orbit(c, 12);
                foreach (Complex z in orbit)
                {
                    most = Math.Max(most, (z - orbit[0]).Magnitude);
                }

                sum += most;
            }

            return sum / Math.Max(1, found);
        }

        private Complex[] FindHeartShape()
        {
            const Int32 Points = 48;
            const Double Radius = 0.6;
            Complex[] factors = new Complex[Points];
            for (Int32 i = 0; i < Points; i++)
            {
                factors[i] = Complex.FromPolarCoordinates(Radius, Math.Tau * i / Points);
            }

            Complex[] ring = Heart.Inwards(factors);
            if (Array.Exists(ring, new Predicate<Complex>(static c => !Complex.IsFinite(c))))
            {
                return Array.Empty<Complex>();
            }

            Complex[] shape = new Complex[7];
            shape[0] = Heart.C;
            for (Int32 k = 1; k < shape.Length; k++)
            {
                for (Int32 i = 0; i < Points; i++)
                {
                    shape[k] += (ring[i] - Heart.C) * Complex.FromPolarCoordinates(1.0, -Math.Tau * i * k / Points);
                }

                shape[k] /= Points * Math.Pow(Radius, k);
            }

            return shape;
        }
    }
}

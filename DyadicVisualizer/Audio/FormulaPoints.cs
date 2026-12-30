using System;
using System.Collections.Generic;
using System.Numerics;

namespace Bitwave.Audio
{
    /// <summary>
    /// Places in the set of any formula. They have the same order as those in the Mandelbrot set, because every edge has
    /// a bulb at each part p/q of a turn, and copies lie in the threads beyond those. Only where they are, how large, and
    /// what their orbits look like is the formula's own.
    /// </summary>
    public sealed partial class OrbitPoint
    {
        /// <summary>How far along the edge two places are compared to find the way out of it.</summary>
        private const Double NearEdge = 0.001;

        /// <summary>The set of the formula this place belongs to, or null in the Mandelbrot set.</summary>
        private FormulaSet? Other { get; init; }

        /// <summary>How c and z start to move when the settling number leaves 0.</summary>
        internal Complex LeadC { get; init; }

        private Complex LeadZ { get; init; }

        /// <summary>Where this place touches the one it grows on, and the resting point of f there.</summary>
        private Complex Edge { get; init; }

        private Complex EdgeRest { get; init; }

        /// <summary>The bulb on the largest body that this place belongs to.</summary>
        private Int32 LimbJump { get; init; }

        private Int32 LimbOver { get; init; }

        /// <summary>With several rounds in one, which of them this place is on.</summary>
        private Int32 Sector { get; init; }

        internal Int32 Side
        {
            get { return Sector; }
        }

        /// <summary>
        /// How many bulbs p/q there are for each p and q. In the set of z^3 + c every body has two of each. The settling
        /// number to this power is what is left of a push after one round.
        /// </summary>
        public Int32 Leaves { get; private init; } = 1;

        /// <summary>
        /// Close to the middle c moves with this power of the settling number. It is only more than 1 when the formula has a
        /// root or a broken power of c in it, and c in the middle is where that starts.
        /// </summary>
        internal Int32 Bends { get; init; } = 1;

        /// <summary>The binary digit that the first point of the ray belongs to.</summary>
        public Int32 RayDigit { get; private set; }

        public FormulaSet Set
        {
            get { return Other ?? FormulaSet.Plain; }
        }

        public Boolean IsHeart
        {
            get { return this == Set.Heart; }
        }

        /// <summary>A place where the orbit never repeats, in the set of another formula. No way inside the set leads there.</summary>
        public Boolean IsLoose
        {
            get { return Other != null && Period == 0; }
        }

        internal void Widen(Double scale)
        {
            Scale = scale;
        }

        /// <summary>Looks for the largest body: the c in its middle is where the critical point stays put.</summary>
        internal static OrbitPoint? FindHeart(FormulaSet set)
        {
            OrbitPoint? best = null;
            List<Complex> seen = new List<Complex>();
            for (Int32 i = 0; i < 41; i++)
            {
                Double size = i == 0 ? 0.0 : 0.25 * Math.Pow(2.0, (i - 1) / 8);
                Complex c = new Complex(0.003, 0.002) + Complex.FromPolarCoordinates(size, Math.Tau * i / 8.0);
                set.Follow(c, 1, out Complex once, out _);
                if ((once - set.Start(c)).Magnitude < 1e-13 || !(set.Centre(ref c, 1) || set.CentreAtRoot(ref c)) || seen.Exists(new Predicate<Complex>(other => (other - c).Magnitude < 1e-4)))
                {
                    continue;
                }

                seen.Add(c);
                OrbitPoint? heart = MeasureBody(set, c);
                if (heart != null && (best == null || heart.Size > best.Size * 1.01 || (heart.Size > best.Size * 0.99 && heart.C.Magnitude < best.C.Magnitude - 1e-6)))
                {
                    best = heart;
                }
            }

            return best;
        }

        private static OrbitPoint? MeasureBody(FormulaSet set, Complex c)
        {
            const Int32 Points = 16;
            const Double Small = 1e-3;

            // A root has a cut in one direction, so there one measurement on the other side has to do.
            Complex safe = Complex.FromPolarCoordinates(Small, 0.2);
            Double power = Math.Log2(LeavingAt(set, c + safe * 2.0).Magnitude / LeavingAt(set, c + safe).Magnitude);
            if (Math.Abs(power - 0.5) < 0.05 || Math.Abs(power - 1.5) < 0.05)
            {
                Int32 whole = (Int32)Math.Round(power * 2.0);
                Complex root = Complex.Pow(Complex.Pow(LeavingAt(set, c + safe) / Complex.Pow(safe, power), -1.0 / whole), 2.0);
                OrbitPoint bent = new OrbitPoint(1, c, root.Magnitude, Spell(0ul, 1), Spell(1ul, 1), set.Orbit(c, 1), new Int32[] { 0 }, "heart", true)
                {
                    Other = set,
                    Leaves = whole,
                    Bends = 2,
                    LeadC = root,
                    Way = new Complex[] { c }
                };
                return bent.HasBody(3) ? bent : null;
            }

            Double near = 0.0;
            Double far = 0.0;
            Complex[] slopes = new Complex[Points];
            Complex moves = Complex.Zero;
            for (Int32 i = 0; i < Points; i++)
            {
                Complex way = Complex.FromPolarCoordinates(Small, Math.Tau * i / Points);
                Complex rest = set.Rest(set.Start(c + way), c + way);
                slopes[i] = set.SlopeAt(rest, c + way);
                moves += rest / way;
                near += Math.Log(slopes[i].Magnitude);
                far += Math.Log(set.SlopeAt(set.Rest(set.Start(c + way * 2.0), c + way * 2.0), c + way * 2.0).Magnitude);
            }

            Double rise = (far - near) / Points / Math.Log(2.0);
            if (!Double.IsFinite(rise) || Math.Abs(rise - Math.Round(rise)) > 0.1 || rise < 0.5 || rise > Formula.HighestPower)
            {
                return null;
            }

            Int32 leaves = (Int32)Math.Round(rise);
            Complex strength = Complex.Zero;
            for (Int32 i = 0; i < Points; i++)
            {
                strength += slopes[i] * Complex.FromPolarCoordinates(1.0 / Points, -Math.Tau * i * leaves / Points);
            }

            Complex lead = Root(strength / Math.Pow(Small, leaves), leaves, Complex.One);
            OrbitPoint heart = new OrbitPoint(1, c, lead.Magnitude, Spell(0ul, 1), Spell(1ul, 1), set.Orbit(c, 1), new Int32[] { 0 }, "heart", true)
            {
                Other = set,
                Leaves = leaves,
                LeadC = lead,
                LeadZ = moves / Points * lead,
                Way = new Complex[] { c }
            };

            return heart.HasBody(5) ? heart : null;
        }

        /// <summary>What is left of a push after one step, for a c next to the middle of the largest body.</summary>
        private static Complex LeavingAt(FormulaSet set, Complex c)
        {
            return set.SlopeAt(set.Rest(set.Start(c), c), c);
        }

        /// <summary>Whether the edge can be reached in at least this many out of eight directions.</summary>
        private Boolean HasBody(Int32 least)
        {
            Int32 found = 0;
            for (Int32 i = 0; i < 8; i++)
            {
                found += Complex.IsFinite(Inwards(new Complex[] { Complex.FromPolarCoordinates(0.9, Math.Tau * (i + 0.37) / 8.0) })[0]) ? 1 : 0;
            }

            return found >= least;
        }

        /// <summary>The number that gives 1 over strength when raised to a power, out of all of those the one that points most the way asked for.</summary>
        private static Complex Root(Complex strength, Int32 power, Complex towards)
        {
            Complex first = Complex.FromPolarCoordinates(Math.Pow(strength.Magnitude, -1.0 / power), -strength.Phase / power);
            Complex best = first;
            Double most = Double.MinValue;
            for (Int32 i = 0; i < power; i++)
            {
                Complex root = first * Complex.FromPolarCoordinates(1.0, Math.Tau * i / power);
                Double along = (root * Complex.Conjugate(towards)).Real + (root * Complex.Conjugate(towards)).Imaginary * 1e-6;
                if (along > most)
                {
                    most = along;
                    best = root;
                }
            }

            return best;
        }

        /// <summary>
        /// Close to the critical point a round of the orbit is again z to a power plus a number. This gives how large z is
        /// next to that, how fast the number moves with c, and where the round ends.
        /// </summary>
        private static Complex RoundTrip(FormulaSet set, Complex c, Int32 period, Complex towards, out Complex grows, out Complex end)
        {
            Complex start = set.Start(c);
            Complex z = start;
            Complex slope = set.StartSlope(c, start);
            Complex stretch = set.FoldStrength(c, start);
            FormulaRun run = set.Run;
            run.C = c;
            for (Int32 k = 0; k < period; k++)
            {
                run.Look(z, Formula.ByC);
                Complex byZ = run.Get(Formula.ByZ);
                stretch *= k == 0 ? Complex.One : byZ;
                slope = byZ * slope + run.Get(Formula.ByC);
                z = run.Get(Formula.Next);
            }

            grows = slope - set.StartSlope(c, start);
            end = z - start;
            return Root(stretch, set.Fold - 1, towards * grows);
        }

        /// <summary>
        /// One round in this copy, for a c in it: w -> w to the power Fold + place, where w is the distance to the critical
        /// point divided by back. A c next to it has a place that is into times as far away.
        /// </summary>
        public (Complex Place, Complex Into, Complex Back) RoundAt(Complex c)
        {
            Complex size = RoundTrip(Other!, c, Period, Scale, out Complex grows, out Complex end);
            return (end / size, grows / size, size);
        }

        /// <summary>How large the copy around the middle c is and how far it is turned.</summary>
        private static Complex ScaleIn(FormulaSet set, Complex c, Int32 period, Complex towards)
        {
            Complex size = RoundTrip(set, c, period, towards, out Complex grows, out _);
            return size / grows;
        }

        /// <summary>How c and z leave the middle of a body when the settling number leaves 0.</summary>
        private static (Complex C, Complex Z) LeadOf(FormulaSet set, Complex c, Int32 period, Complex towards)
        {
            Complex size = RoundTrip(set, c, period, towards, out Complex grows, out _);
            Complex lead = size / grows * Math.Pow(set.Fold, -1.0 / (set.Fold - 1));
            return (lead, (grows + set.StartSlope(c, set.Start(c))) * lead);
        }

        /// <summary>The places that belong to these settling numbers, one after the other.</summary>
        private Complex[] Inwards(Complex[] factors, out Complex rest)
        {
            Walk walk = new Walk(this);
            Complex[] places = new Complex[factors.Length];
            for (Int32 i = 0; i < factors.Length; i++)
            {
                places[i] = walk.To(factors[i]);
            }

            rest = walk.Rest;
            return places;
        }

        /// <summary>
        /// The same as in the Mandelbrot set. Every step starts where the last ones point to, because with several leaves
        /// the middle is flat.
        /// </summary>
        private sealed class Walk
        {
            private readonly OrbitPoint _body;
            private readonly Double _straight;
            private Complex _c;
            private Complex _z;
            private Complex _at;
            private Complex _wayC;
            private Complex _wayZ;
            private Double _leap;

            public Walk(OrbitPoint body)
            {
                _body = body;
                _c = body.C;
                _z = body.Cycle[0];
                _wayC = body.LeadC;
                _wayZ = body.LeadZ;

                // With many leaves the way is almost straight until close to the edge, so there it can go in large steps.
                _straight = 1.0 - 3.0 / body.Leaves;
                _leap = body.Leaves >= 8 ? _straight : 0.0;
            }

            /// <summary>The point that stays put, for the place where this is now.</summary>
            public Complex Rest
            {
                get { return _z; }
            }

            public Complex To(Complex factor)
            {
                FormulaSet set = _body.Other!;
                Int32 leaves = _body.Leaves;

                // With more leaves the edge has sharper corners, so there the steps are smaller. One that fails is halved.
                Double most = Math.Min(0.08, 0.16 / leaves);
                Double least = most / 40.0;
                while (_at != factor)
                {
                    Complex left = factor - _at;
                    Boolean leaps = _leap > 4.0 * most && left.Magnitude > 4.0 * most && _at.Magnitude < _straight - 4.0 * most;
                    Complex next = left.Magnitude <= most * 1.0001 ? factor : _at + left / Math.Ceiling(left.Magnitude / most);
                    if (leaps)
                    {
                        next = _at + left * Math.Min(1.0, _leap / left.Magnitude);
                        next *= Math.Min(1.0, _straight / next.Magnitude);
                    }

                    Complex move = next - _at;
                    Complex nextC = _body.Bends > 1 && _at == Complex.Zero ? _c + _wayC * move * move : _c + _wayC * move;
                    Complex nextZ = _body.Period == 1 && _at == Complex.Zero ? set.Rest(set.Start(nextC), nextC) : _z + _wayZ * move;
                    Complex guess = nextC;
                    Double slack = _body.LeadC.Magnitude * (leaps ? next.Magnitude / leaves : 0.5);
                    if (!set.Solve(ref nextZ, ref nextC, leaves == 1 ? next : Complex.Pow(next, leaves), _body.Period) || (nextC - guess).Magnitude > slack)
                    {
                        if (leaps)
                        {
                            _leap *= 0.5;
                            continue;
                        }

                        if (most > least)
                        {
                            most *= 0.5;
                            continue;
                        }

                        // There is no such place in this body.
                        nextC = new Complex(Double.NaN, Double.NaN);
                    }

                    _wayC = (nextC - _c) / move;
                    _wayZ = (nextZ - _z) / move;
                    _c = nextC;
                    _z = nextZ;
                    _at = next;
                }

                return _c;
            }
        }

        /// <summary>
        /// The way out through the edge at jump/over of a turn, and the middle of the bulb that grows there. With a high power
        /// the edge is so rough that the bulbs are much smaller than its slope says.
        /// </summary>
        private Boolean Sprout(Int32 jump, Int32 over, Int32 sector, out Complex turn, out Complex[] across, out Complex rest, out Complex middle)
        {
            turn = Complex.FromPolarCoordinates(1.0, Math.Tau * ((Double)jump / over + sector) / Leaves);
            across = Inwards(new Complex[] { turn * 0.3, turn * 0.6, turn * 0.85, turn * (1.0 - NearEdge), turn }, out rest);
            Complex edge = across[^1];
            Complex outward = (edge - across[^2]) / NearEdge / (Leaves * over * over) * (Other!.Fold <= 8 ? Other.Fold - 1 : 1.25 * Math.Log(Other.Fold));
            middle = edge + outward;
            if (!Other.Centre(ref middle, Period * over) || !((middle - edge - outward).Magnitude < outward.Magnitude * 0.7))
            {
                return false;
            }

            return !ReturnsEarly(Other, middle, Period * over);
        }

        private static Boolean ReturnsEarly(FormulaSet set, Complex c, Int32 period)
        {
            Complex[] orbit = set.Orbit(c, period);
            for (Int32 k = 1; k < period; k++)
            {
                if (!((orbit[k] - orbit[0]).Magnitude > 1e-9))
                {
                    return true;
                }
            }

            return false;
        }

        internal static OrbitPoint? FindBulb(FormulaSet set, Int32 jump, Int32 over, Int32 sector)
        {
            OrbitPoint heart = set.Heart;
            if (!heart.Sprout(jump, over, sector, out Complex turn, out Complex[] across, out Complex rest, out Complex c))
            {
                return null;
            }

            Complex edge = across[^1];
            Complex[] cycle = set.Orbit(c, over);
            Double[] order = over == 2 ? AlongLine(cycle) : AroundRest(set, cycle, c, edge, rest, 0.0);
            UInt64 angle = Digits(jump, over);
            (Complex leadC, Complex leadZ) = LeadOf(set, c, over, edge - c);
            OrbitPoint bulb = new OrbitPoint(over, c, (c - edge).Magnitude, Spell(angle, over), Spell(angle + 1ul, over), cycle, Number(order), jump + "/" + over, over == 2)
            {
                Other = set,
                Gate = turn * 0.97,
                Stem = heart,
                Jump = jump,
                Over = over,
                LimbJump = jump,
                LimbOver = over,
                Sector = sector,
                Leaves = set.Fold - 1,
                LeadC = leadC,
                LeadZ = leadZ,
                Edge = edge,
                EdgeRest = rest
            };
            List<Complex> way = new List<Complex>(heart.Inwards(new Complex[] { turn * 0.97 })) { edge };
            way.AddRange(bulb.Inwards(new Complex[] { 0.9, 0.6, 0.3 }));
            way.Add(c);
            bulb.Way = way.ToArray();
            return bulb;
        }

        /// <summary>How far around the resting point every step of the orbit lies. That point is followed from the edge to here.</summary>
        private static Double[] AroundRest(FormulaSet set, Complex[] cycle, Complex c, Complex edge, Complex rest, Double slack)
        {
            const Int32 Steps = 32;
            for (Int32 i = 1; i <= Steps; i++)
            {
                rest = set.Rest(rest, edge + (c - edge) * i / Steps);
            }

            Double from = (cycle[0] - rest).Phase;
            Double[] order = new Double[cycle.Length];
            for (Int32 k = 1; k < cycle.Length; k++)
            {
                Double around = Math.IEEERemainder((cycle[k] - rest).Phase - from, Math.Tau);
                order[k] = around < -slack ? around + Math.Tau : around;
            }

            return order;
        }

        /// <summary>Where the points lie on the line through the first two. On the needle of the Mandelbrot set that is from left to right.</summary>
        private static Double[] AlongLine(Complex[] cycle)
        {
            Complex line = cycle[1] - cycle[0];
            Double[] order = new Double[cycle.Length];
            for (Int32 k = 0; k < cycle.Length; k++)
            {
                order[k] = -((cycle[k] - cycle[0]) / line).Real;
            }

            return order;
        }

        private OrbitPoint? FindDoubled()
        {
            if (!Sprout(1, 2, 0, out _, out Complex[] across, out _, out Complex c))
            {
                return null;
            }

            Complex edge = across[^1];
            Complex[] cycle = Other!.Orbit(c, Period * 2);
            Double[] order = _real ? AlongLine(cycle) : AroundRest(Other, cycle, c, Edge, EdgeRest, Math.PI / Period);
            (Complex leadC, Complex leadZ) = LeadOf(Other, c, Period * 2, edge - c);
            OrbitPoint point = new OrbitPoint(Period * 2, c, (c - edge).Magnitude, Write(new Boolean[] { false, true }), Write(new Boolean[] { true, false }), cycle, Number(order), Name + " x 2", _real)
            {
                Other = Other,
                Gate = Gate,
                Stem = this,
                Jump = 1,
                Over = 2,
                LimbJump = LimbJump,
                LimbOver = LimbOver,
                Sector = Sector,
                Leaves = Leaves,
                LeadC = leadC,
                LeadZ = leadZ,
                Edge = edge,
                EdgeRest = EdgeRest
            };
            List<Complex> way = new List<Complex>(Way);
            way.AddRange(across);
            way.AddRange(point.Inwards(new Complex[] { 0.9, 0.5 }));
            way.Add(c);
            point.Way = way.ToArray();
            return point;
        }

        /// <summary>
        /// The largest copy beyond a bulb. Its orbit has one step more than that of the bulb. It lies further on in about
        /// the direction in which the bulb grows, so that is where Newton's method starts from.
        /// </summary>
        private OrbitPoint? FindCopyBeyond()
        {
            const Double Furthest = 9.0;
            FormulaSet set = Other!;
            Int32 period = Period + 1;
            Complex outward = C - Edge;
            Complex best = Complex.Zero;
            Double largest = 0.0;
            List<Complex> seen = new List<Complex>();
            for (Double far = 1.4; far < 7.0; far += 0.5)
            {
                for (Int32 side = -4; side <= 4; side++)
                {
                    Complex c = C + outward * Complex.FromPolarCoordinates(far, side * 0.28);
                    if (!set.Centre(ref c, period) || seen.Exists(new Predicate<Complex>(other => (other - c).Magnitude < 1e-9)))
                    {
                        continue;
                    }

                    seen.Add(c);
                    Complex place = (c - Edge) / outward;
                    if (place.Magnitude > Furthest || Math.Abs(place.Phase) > 1.3 || ReturnsEarly(set, c, period))
                    {
                        continue;
                    }

                    Double size = ScaleIn(set, c, period, Complex.One).Magnitude;
                    if (size > largest * 1.02)
                    {
                        largest = size;
                        best = c;
                    }
                }
            }

            if (largest <= 0.0)
            {
                return null;
            }

            UInt64 whole = (1ul << Over) - 1ul;
            UInt64 angle = Digits(Jump, Over) * ((1ul << period) - 1ul) / whole + 1ul;
            Complex[] cycle = set.Orbit(best, period);
            Double[] order = _real ? AlongLine(cycle) : AroundRest(set, cycle, best, Edge, EdgeRest, 0.0);
            Complex scale = ScaleIn(set, best, period, C - best);
            (Complex leadC, Complex leadZ) = LeadOf(set, best, period, C - best);
            return new OrbitPoint(period, best, scale.Magnitude, Spell(angle, period), Spell(angle + 1ul, period), cycle, Number(order), "copy " + Name, _real)
            {
                Other = set,
                Gate = Gate,
                Scale = scale,
                LimbJump = LimbJump,
                LimbOver = LimbOver,
                Sector = Sector,
                Leaves = set.Fold - 1,
                LeadC = leadC,
                LeadZ = leadZ,
                Edge = Edge,
                EdgeRest = EdgeRest,
                Way = new Complex[] { best }
            };
        }

        /// <summary>The place in another set that lies there in the same order.</summary>
        internal OrbitPoint? TwinIn(FormulaSet set, Int32 sector)
        {
            if (IsHeart)
            {
                return set.Heart;
            }

            if (Period == 0)
            {
                return null;
            }

            if (Stem == null)
            {
                return set.Bulb(LimbJump, LimbOver, sector)?.Copy();
            }

            return Stem.IsHeart ? set.Bulb(Jump, Over, sector) : Levels.Length == 0 ? Stem.TwinIn(set, sector)?.Doubled() : Stem.TwinIn(set, sector)?.Bud(Jump, Over);
        }

        /// <summary>The place in this copy that looks the way another place looks in the set that this is a copy of.</summary>
        private OrbitPoint? IntoCopy(OrbitPoint inner)
        {
            FormulaSet set = Other!;
            Complex scale = Stem == null ? Scale : ScaleIn(set, C, Period, Edge - C);
            Complex c = C + scale * inner.C;
            for (Int32 round = 0; round < 40; round++)
            {
                Complex size = RoundTrip(set, c, Period, scale, out Complex grows, out Complex end);
                Complex move = (end / size - inner.C) * size / grows;
                if (!Complex.IsFinite(move))
                {
                    return null;
                }

                c -= move;
                if (move.Magnitude < 1e-16)
                {
                    break;
                }
            }

            // The round trip is not exactly a power, so the copy lies a few of its own sizes further on. Its size gives it away.
            const Int32 Around = 8;
            Int32 period = Period * inner.Period;
            Complex wanted = scale * inner.Scale;
            Complex centre = c;
            Complex found = Complex.Zero;
            for (Int32 i = 0; i <= Around * 5 && !((found / wanted - 1.0).Magnitude < 0.3); i++)
            {
                centre = c + (i == 0 ? Complex.Zero : wanted * Complex.FromPolarCoordinates(0.6 * Math.Pow(2.0, (i - 1) / Around), Math.Tau * i / Around));
                found = set.Centre(ref centre, period) ? ScaleIn(set, centre, period, wanted) : Complex.Zero;
            }

            if (!((found / wanted - 1.0).Magnitude < 0.3))
            {
                return null;
            }

            return Nest(inner.Lower, inner.Upper, centre, found.Magnitude, inner.OwnLevels(), Name + " > " + inner.Name, this, null, 0, 0, found, _real && inner.IsReal);
        }

        private Boolean IsReal
        {
            get { return Other != null ? _real : Math.Abs(C.Imaginary) < 1e-13; }
        }

        private OrbitPoint? GrowBud(Int32 jump, Int32 over)
        {
            if (!Sprout(jump, over, 0, out _, out Complex[] across, out _, out Complex c))
            {
                return null;
            }

            UInt64 angle = Digits(jump, over);
            Int32[] around = new Int32[over];
            for (Int32 k = 0; k < over; k++)
            {
                around[k] = k * jump % over;
            }

            OrbitPoint bud = Nest(Spell(angle, over), Spell(angle + 1ul, over), c, (c - across[^1]).Magnitude, new Int32[][] { around }, Name + " + " + jump + "/" + over, Stem == null ? this : Frame, this, jump, over, Complex.One, _real && over == 2, across[^1]);
            List<Complex> way = new List<Complex>(Way);
            way.AddRange(across);
            way.AddRange(bud.Inwards(new Complex[] { 0.9, 0.5 }));
            way.Add(bud.C);
            bud.Way = way.ToArray();
            return Complex.IsFinite(way[^2]) ? bud : null;
        }

        /// <summary>The bulbs on the way to this one, the same as in the Mandelbrot set.</summary>
        private List<OrbitPoint> AncestorsHere()
        {
            List<OrbitPoint> list = new List<OrbitPoint>();
            if (_real)
            {
                for (OrbitPoint? point = Other!.Bulb(1, 2, Sector); point != null && list.Count < 3 && !list.Contains(this); point = point.Doubled())
                {
                    list.Add(point);
                }
            }
            else
            {
                (Int32 low, Int32 lowPeriod, Int32 high, Int32 highPeriod) = (0, 1, 1, 1);
                while (list.Count < 12)
                {
                    Int32 jump = low + high;
                    Int32 period = lowPeriod + highPeriod;
                    OrbitPoint? point = Other!.Bulb(jump, period, Sector);
                    if (point != null)
                    {
                        list.Add(point);
                    }

                    Int32 side = LimbJump * period - jump * LimbOver;
                    if (side == 0)
                    {
                        break;
                    }

                    (low, lowPeriod, high, highPeriod) = side < 0 ? (low, lowPeriod, jump, period) : (jump, period, high, highPeriod);
                }
            }

            if (list.Count == 0 || list[^1] != this)
            {
                list.Add(this);
            }

            return list;
        }

        /// <summary>
        /// A place beyond the first bulb where the orbit does not repeat within a part of a song. It is the middle of a
        /// copy that is so small and takes so many steps that nobody will hear it come round.
        /// </summary>
        internal static OrbitPoint? FindNeedle(FormulaSet set, Double part, Int32 sector)
        {
            const Int32 Length = 32;
            OrbitPoint? bulb = set.Bulb(1, 2, sector);
            OrbitPoint? copy = bulb?.Copy();
            if (bulb == null || copy == null)
            {
                return null;
            }

            Complex way = copy.C - bulb.C;
            for (Int32 i = 0; i < 160; i++)
            {
                Double at = 0.7285 + 0.25 * part + (i % 2 == 0 ? 1 : -1) * 0.0017 * (i / 2);
                Complex near = bulb.C + way * at;
                Complex c = near;
                Int32 period = Length + 2 + i % 7;
                if (!set.Centre(ref c, period) || (c - near).Magnitude > way.Magnitude * 0.08 || set.Stays(c, 500) < 500)
                {
                    continue;
                }

                Complex[] cycle = set.Orbit(c, Length);
                Double closest = Double.MaxValue;
                Double spread = 0.0;
                for (Int32 k = 1; k < Length; k++)
                {
                    closest = Math.Min(closest, (cycle[k] - cycle[0]).Magnitude);
                    spread += Math.Log(set.SlopeAt(cycle[k], c).Magnitude) / (Length - 1);
                }

                if (closest < 1e-3 || spread < 0.12)
                {
                    continue;
                }

                Double[] order = AlongLine(cycle);
                Double low = Double.MaxValue;
                Double high = Double.MinValue;
                foreach (Double value in order)
                {
                    (low, high) = (Math.Min(low, value), Math.Max(high, value));
                }

                Int32[] ranks = Array.ConvertAll(order, new Converter<Double, Int32>(value => Math.Clamp((Int32)((value - low) / (high - low) * 8.0), 0, 7)));
                return new OrbitPoint(0, c, 0.24 * set.Room, Array.Empty<Boolean>(), Array.Empty<Boolean>(), cycle, ranks, "Chaos", true)
                {
                    Other = set,
                    Gate = bulb.Gate,
                    LimbJump = 1,
                    LimbOver = 2,
                    Sector = sector
                };
            }

            return null;
        }

        /// <summary>
        /// The ray that ends here, followed from its end outwards. It starts between the two bodies that touch there. Going
        /// outwards the orbit always leaves in the same direction, and one step earlier each time the potential is as
        /// many times larger as the highest power of f. It comes in small steps, and the last one gives the ray.
        /// </summary>
        private IEnumerable<Complex[]> TraceOutwards()
        {
            FormulaSet set = Other!;
            Complex[] ray = Array.Empty<Complex>();
            yield return ray;
            if (Period < 1 || IsHeart)
            {
                yield break;
            }

            Complex from = Complex.Zero;
            Int32 wanted = IsNested ? 0 : set.Degree <= 8 ? RayLevels : 6;
            Double far = Frame.IsHeart ? Double.MaxValue : Frame.Scale.Magnitude * set.Base.Span * 5.0;
            Complex tip = Stem == null ? Inwards(new Complex[] { 0.98 }, out _)[0] : Edge;
            yield return ray;
            Complex outward = Stem == null ? tip - C : C - Edge;
            for (Double near = 0.5; near > 1e-4; near *= 0.7)
            {
                from = Stem == null ? tip + outward * near : tip + outward * new Complex(near * near * 0.25, -near);
                Int32 stays = set.Stays(from, MostRayLevels);
                if (stays >= wanted && stays < MostRayLevels)
                {
                    break;
                }

                yield return ray;
            }

            foreach (Complex[] found in FollowOut(set, from, far))
            {
                ray = found;
                yield return ray;
            }

            // With a high power the first digits already lead right up to the place.
            if (set.Degree > 8 && !IsNested && ray.Length > 2 * RayLevels * RaySteps)
            {
                Array.Resize(ref ray, 2 * RayLevels * RaySteps);
            }

            if (ray.Length > 0)
            {
                foreach (Complex[] exact in FollowDigits(set, ray, Math.Max(ray.Length, IsNested ? 0 : RayLevels * RaySteps)))
                {
                    yield return exact;
                }
            }
        }

        /// <summary>
        /// The way back in along the exact ray. Its digits are known, and what lies furthest out says which of the rays with
        /// those digits it is. When the digits do not fit, the ray stays the way it was found.
        /// </summary>
        private IEnumerable<Complex[]> FollowDigits(FormulaSet set, Complex[] found, Int32 length)
        {
            const Double Close = 0.02;
            Int32 parts = set.Degree - 1;
            Double edge = EdgeOf(set);
            Complex c = found[0];
            Double off = (AngleAt(set, c, RayDigit + 2, out _, out _) - DigitsFrom(RayDigit + 1, set.Degree)) * parts;
            Double side = Math.Round(off) / parts;
            RayFit = Math.Abs(off - Math.Round(off)) / parts;
            if (!(RayFit < Close))
            {
                yield break;
            }

            Complex[] ray = new Complex[length];
            Double furthest = (c - C).Magnitude;
            Int32 parted = PartsOf(set);
            for (Int32 i = 0; i < length; i++)
            {
                Int32 digit = RayDigit + i / RaySteps;
                Double turns = DigitsFrom(digit + 1, set.Degree) + side;
                Int32 part = i == 0 ? 0 : parted - 1;
                for (Int32 round = 0; round < 12; round++)
                {
                    Double wanted = edge * Math.Pow(set.Degree, ((Double)part / parted - i % RaySteps) / RaySteps);
                    Double angle = AngleAt(set, c, digit + 2, out Complex z, out Complex slope);
                    Complex away = new Complex(Math.Log(z.Magnitude) - wanted, Math.IEEERemainder(angle - turns, 1.0) * Math.Tau);
                    Complex move = away * z / slope;
                    c -= move;
                    if (IsClose(move, c))
                    {
                        if (part == 0)
                        {
                            break;
                        }

                        part--;
                        round = -1;
                    }
                }

                if (!Complex.IsFinite(c) || (c - C).Magnitude > furthest * 1.5)
                {
                    yield return found;
                    yield break;
                }

                ray[i] = c;
                if (i % RaySteps == 0)
                {
                    yield return found;
                }
            }

            yield return ray;
        }

        /// <summary>How far the ray that was found is from one with exactly the digits of this place, as a part of a turn.</summary>
        internal Double RayFit { get; private set; } = 1.0;

        /// <summary>The digits from one on as a part of a turn, in the number system of the highest power of f.</summary>
        private Double DigitsFrom(Int32 first, Int32 degree)
        {
            Double turned = 0.0;
            for (Int32 k = 52; k >= 0; k--)
            {
                turned = (turned + (Lower[(first + k) % Lower.Length] ? 1.0 : 0.0)) / degree;
            }

            return turned;
        }

        /// <summary>In which direction the critical orbit is after some steps. The number in front of the highest power turns it as well.</summary>
        private static Double AngleAt(FormulaSet set, Complex c, Int32 level, out Complex z, out Complex slope)
        {
            set.Follow(c, level, out z, out slope);
            FormulaRun run = set.Run;
            run.C = c;

            // Further out the next step does not fit in a number, and there it turns by the same angle.
            Double furthest = Math.Exp(600.0 / set.Degree);
            Complex once = run.Step(z.Magnitude > furthest ? z * (furthest / z.Magnitude) : z);
            Double lead = Math.IEEERemainder(once.Phase - z.Phase * set.Degree, Math.Tau);
            return (z.Phase + lead / (set.Degree - 1)) / Math.Tau;
        }

        /// <summary>Whether a step of Newton's method was so small that it was the last. The next one would be about its square.</summary>
        private Boolean IsClose(Complex move, Complex c)
        {
            Double near = Math.Min(1e-3, (c - C).Magnitude);
            return !(move.Magnitude > Math.Max(near * 1e-5, 1e-13 * (1.0 + c.Magnitude)));
        }

        /// <summary>
        /// From this far on, as a power of e, only the highest power of f counts. It is one step further than where the
        /// tiles of the map begin, because that is more exact.
        /// </summary>
        private static Double EdgeOf(FormulaSet set)
        {
            return Math.Log(2.0) * set.EdgeBits * set.Degree;
        }

        /// <summary>With a high power the points of a ray lie so far apart that there have to be steps in between.</summary>
        private static Int32 PartsOf(FormulaSet set)
        {
            return set.Degree <= 8 ? 1 : (Int32)Math.Ceiling(Math.Log2(set.Degree) / 2.0);
        }

        private static readonly Complex[] Nothing = Array.Empty<Complex>();

        private IEnumerable<Complex[]> FollowOut(FormulaSet set, Complex c, Double far)
        {
            Double edge = EdgeOf(set);
            Complex z = set.Start(c);
            FormulaRun run = set.Run;
            run.C = c;
            Int32 level = 0;
            while (level < MostRayLevels && !(Math.Log(z.Magnitude) > edge / set.Degree))
            {
                z = run.Step(z);
                level++;
            }

            if (level < 2 || level >= MostRayLevels || !Complex.IsFinite(z))
            {
                yield break;
            }

            Int32 parted = PartsOf(set);
            List<Complex> ray = new List<Complex>();
            Double turns = AngleAt(set, c, level, out _, out _);
            Int32 step = Math.Clamp((Int32)(Math.Log(edge / Math.Log(z.Magnitude)) / Math.Log(set.Degree) * RaySteps), 0, RaySteps - 1);
            for (; level > 0; level--)
            {
                for (; step >= 0; step--)
                {
                    Int32 part = parted - 1;
                    for (Int32 round = 0; round < 12; round++)
                    {
                        Double wanted = edge * Math.Pow(set.Degree, -(step + (Double)part / parted) / RaySteps);
                        Double angle = AngleAt(set, c, level, out z, out Complex slope);
                        Complex off = new Complex(Math.Log(z.Magnitude) - wanted, Math.IEEERemainder(angle - turns, 1.0) * Math.Tau);
                        Complex move = off * z / slope;
                        c -= move;
                        if (IsClose(move, c))
                        {
                            if (part == 0)
                            {
                                break;
                            }

                            part--;
                            round = -1;
                        }
                    }

                    if (!Complex.IsFinite(c))
                    {
                        yield break;
                    }

                    ray.Add(c);
                }

                if ((c - Frame.C).Magnitude > far || level == 2)
                {
                    break;
                }

                turns = AngleAt(set, c, level - 1, out _, out _);
                step = RaySteps - 1;
                yield return Nothing;
            }

            RayDigit = level - 2;
            ray.Reverse();
            yield return ray.ToArray();
        }
    }
}

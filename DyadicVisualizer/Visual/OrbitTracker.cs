using System;
using System.Numerics;
using Bitwave.Audio;

namespace Bitwave.Visual
{
    /// <summary>What the map and the curve need to know about one moment.</summary>
    public struct OrbitState
    {
        /// <summary>The place the music was written from, or null when c was measured from the sound.</summary>
        public OrbitPoint? Point;

        /// <summary>The set the map shows, and the one that shows inside its bulbs. Null is the Mandelbrot set.</summary>
        public FormulaSet? Set;
        public FormulaSet? InnerSet;
        public Complex C;
        public Int32 Step;

        /// <summary>The binary digit of the outside angle that is playing.</summary>
        public Int32 Digit;

        /// <summary>How much of the orbit shows. It fades while the music moves to the next place.</summary>
        public Single Presence;

        /// <summary>The middle of the map, how much of the complex plane fits across it, and how far it is turned.</summary>
        public Complex Camera;
        public Double Span;
        public Double Turn;

        /// <summary>
        /// A place inside the set close to what the map shows, how many steps a round takes in the copy that it is in, and
        /// how many steps the map has to count there.
        /// </summary>
        public Complex Anchor;
        public OrbitPoint? Frame;
        public Int32 Round;
        public Int32 Steps;

        /// <summary>How much that copy is lit like a set of its own: fully once it fills the map.</summary>
        public Single Own;

        /// <summary>The bulb with the inner set in it, as a series in powers of the settling number, and how much it shows.</summary>
        public Complex[]? Bulb;
        public Single Inner;

        /// <summary>The middle of what the lens enlarges. It follows c slowly, so that the way c goes shows in it.</summary>
        public Complex Focus;

        /// <summary>Whether the lens is below the middle of the map, 1, or above it, -1. It keeps out of the way of c.</summary>
        public Single LensSide;

        /// <summary>Where c was in the last moments, the latest first.</summary>
        public Complex[] Trail;

        /// <summary>
        /// How far the circle of the curve is with closing in on the set, in sixteenths of a bar. It starts on the first beat
        /// of every other bar, and below 0 c is on its way to the circle.
        /// </summary>
        public Single Sweep;
    }

    /// <summary>
    /// Follows c through the set. A piece that was written from the set says where it is. For any other music c is the
    /// place whose curve sounds most like it. When the music goes into a copy of the set, the view goes along until the
    /// copy fills the map, turned upright, and then on to the bulb in it where the music is.
    /// </summary>
    public sealed class OrbitTracker
    {
        private const Double WholeSpan = 2.7;
        private const Int32 LeastSteps = 160;

        /// <summary>How much of the height of the map fits between the middle of the ring around c and its edge.</summary>
        public const Double RingReach = 0.038;

        private const Int32 TrailPoints = 40;
        private const Double TrailSeconds = 1.0;
        private const Int32 SweepSteps = 2 * Score.BarSteps;

        /// <summary>How many sixteenths c takes to get from the lens to the circle.</summary>
        public const Single SweepAhead = 4.0f;
        private static readonly Complex WholeMiddle = new Complex(-0.68, 0.0);

        private Complex _c;
        private Double _zoom = Math.Log(WholeSpan);
        private Double _turn;
        private readonly Complex[] _trail = new Complex[TrailPoints];
        private Complex _focus = new Complex(Double.NaN, 0.0);
        private Double _side = 1.0;
        private Double _wantedSide = 1.0;
        private Double _sinceTrail;

        public OrbitState Update(OrbitPath? path, Complex measured, Double seconds, Double elapsed)
        {
            OrbitState state = Find(path, measured, seconds, elapsed);
            Look(ref state, elapsed);
            return state;
        }

        /// <summary>Where the lens looks, and the way c went.</summary>
        private void Look(ref OrbitState state, Double elapsed)
        {
            Double reach = state.Span * RingReach;
            if (!((_focus - state.C).Magnitude < state.Span))
            {
                _focus = state.C;
                Array.Fill(_trail, state.C);
            }

            _focus += (state.C - _focus) * (1.0 - Math.Exp(-elapsed * 1.4));
            Complex away = _focus - state.C;
            if (away.Magnitude > reach * 0.62)
            {
                _focus = state.C + away * (reach * 0.62 / away.Magnitude);
            }

            _sinceTrail += elapsed * (TrailPoints - 1) / TrailSeconds;
            Int32 steps = Math.Min((Int32)_sinceTrail, TrailPoints);
            _sinceTrail -= (Int32)_sinceTrail;
            if (steps > 0)
            {
                Complex before = _trail[0];
                Array.Copy(_trail, 0, _trail, steps, TrailPoints - steps);
                for (Int32 i = 0; i < steps; i++)
                {
                    _trail[i] = state.C + (before - state.C) * ((Double)i / steps);
                }
            }

            Double height = ((state.C - state.Camera) * Complex.FromPolarCoordinates(1.0, state.Turn)).Imaginary / state.Span;
            _wantedSide = height > 0.05 ? 1.0 : height < -0.05 ? -1.0 : _wantedSide;
            _side += (_wantedSide - _side) * (1.0 - Math.Exp(-elapsed * 1.6));
            state.Focus = _focus;
            state.LensSide = (Single)_side;
            state.Trail = (Complex[])_trail.Clone();
        }

        private OrbitState Find(OrbitPath? path, Complex measured, Double seconds, Double elapsed)
        {
            OrbitState state = new OrbitState();
            state.Steps = LeastSteps;
            if (path == null)
            {
                _c = ToneMeter.Inside(_c + (measured - _c) * (1.0 - Math.Exp(-elapsed * 9.0)));
                _zoom = Math.Log(WholeSpan);
                _turn = 0.0;
                state.C = _c;
                state.Camera = WholeMiddle;
                state.Span = WholeSpan;
                state.Anchor = _c;
                state.Sweep = SweepAt(seconds * 8.0);
                return state;
            }

            OrbitStop stop = path.StopAt(seconds);
            OrbitStop next = path.After(stop);
            Double glide = next == stop ? 0.0 : path.GlideAt(seconds);
            Double sample = seconds * Bits.SampleRate;
            Int32 bar = (Int32)((sample - stop.Start) / (path.StepSamples * Score.BarSteps));
            state.Digit = stop.Point.BeatAt(bar) + (Int32)(sample / path.StepSamples) % Score.BarSteps;
            state.Sweep = SweepAt((sample - stop.Start) / path.StepSamples);
            state.Point = stop.Point;
            state.C = path.PlaceAt(seconds);
            state.Step = path.StepAt(seconds);
            state.Presence = next.Point == stop.Point ? 1.0f : (Single)Math.Clamp(1.0 - glide * 4.0, 0.0, 1.0);

            Double part = Math.Clamp((sample - stop.Start) / Math.Max(1.0, stop.End - stop.Start), 0.0, 1.0);
            Double near = SpanAt(stop, path.Before(stop), part);
            Double span;
            Double widest = path.Set.Span;
            Double leaving = 1.0;
            Double arriving = 0.0;
            if (stop.Trip != null && glide > 0.0)
            {
                Double split = stop.Trip.Split;
                span = stop.Trip.Span(glide, near, SpanAt(next, stop, 0.0), widest);
                leaving = Math.Clamp(1.0 - glide / split, 0.0, 1.0);
                arriving = Smooth((glide - split) / (1.0 - split) * 2.0);
            }
            else
            {
                // Closing in all the time, and backing off far enough to see where the music goes next.
                Double then = Math.Log(SpanAt(next, stop, 0.0));
                Double way = (next.Point.C - stop.Point.C).Magnitude;
                span = Math.Min(widest, Math.Exp(Math.Log(near) + (then - Math.Log(near)) * glide) + way * 6.0 * glide * (1.0 - glide));
            }

            // A part can be cut short while it plays. The map then has to catch up without a jump.
            Double follow = 1.0 - Math.Exp(-elapsed * 9.0);
            _zoom += (Math.Log(span) - _zoom) * follow;
            state.Span = Math.Exp(_zoom);

            Double upright = Upright(stop.Point);
            Double turn = upright + Shortest(Upright(next.Point) - upright) * glide;
            _turn += Shortest(turn - _turn) * follow;
            state.Turn = _turn;

            state.Camera = state.C + ToMiddle(stop.Point.Frame, state) * leaving + ToMiddle(next.Point.Frame, state) * arriving;
            OrbitPoint close = stop.Trip != null && glide >= stop.Trip.Split ? next.Point : stop.Point;
            state.Anchor = stop.Trip != null && glide > 0.0 ? close.C : state.C;
            state.Frame = close.Frame;
            state.Round = close.Frame.Period;
            state.Own = (Single)Smooth((Math.Log(12.0) - Math.Log(state.Span / close.Frame.Scale.Magnitude)) / Math.Log(3.0));
            state.Steps = StepsAt(close);
            state.Set = path.Set;
            if (path.Inner != null)
            {
                state.InnerSet = path.Inner.Set;
                state.Bulb = path.ShapeOf(glide < 0.5 ? stop : next);
                state.Inner = state.Bulb.Length == 0 ? 0.0f : (Single)(next.Point == stop.Point ? 1.0 : Smooth(Math.Abs(1.0 - 2.0 * glide)));
            }

            return state;
        }

        /// <summary>
        /// How much of the plane shows around a place. After a move into a copy or out of one that starts with the whole
        /// copy, otherwise it starts a little further away than it ends.
        /// </summary>
        private static Double SpanAt(OrbitStop stop, OrbitStop before, Double part)
        {
            Double whole = stop.Point.Frame.Scale.Magnitude;
            Double close = Math.Clamp(stop.Point.Size / whole * 9.0, stop.Point.GrowsOnBulb ? 0.05 : 0.16, WholeSpan);
            Boolean arrived = before.Point.Frame != stop.Point.Frame;
            Double wide = arrived ? WholeSpan * 0.9 : close * 1.8;
            Double left = arrived ? 1.0 - Smooth(part * 1.5) : 1.0 - part;
            return whole * close * Math.Pow(wide / close, left);
        }

        /// <summary>When a whole copy shows, it is in the middle of the map. Close up that is c.</summary>
        private static Complex ToMiddle(OrbitPoint frame, OrbitState state)
        {
            Double size = frame.Scale.Magnitude;
            Double from = frame.IsHeart ? 1.3 : 0.8;
            Double wide = Smooth((Math.Log(state.Span / size) - Math.Log(from)) / (Math.Log(WholeSpan) - Math.Log(from)));
            Complex middle = frame.IsHeart ? frame.Set.Middle : frame.C + frame.Scale * frame.Set.Base.Middle;
            return (middle - state.C) * wide;
        }

        private static Single SweepAt(Double steps)
        {
            Single at = (Single)(steps - Math.Floor(steps / SweepSteps) * SweepSteps);
            return at > SweepSteps - SweepAhead ? at - SweepSteps : at;
        }

        private static Double Upright(OrbitPoint point)
        {
            return point.Frame.IsHeart ? 0.0 : -point.Frame.Scale.Phase;
        }

        /// <summary>It takes some rounds to see on which side of the edge a place is, and deep in the set a round is long.</summary>
        private static Int32 StepsAt(OrbitPoint point)
        {
            return point.Frame.IsHeart && !point.IsNested && !point.IsCopy
                ? LeastSteps
                : Math.Clamp(point.Period * 10 + 140, LeastSteps, PlaneShader.MostSteps);
        }

        private static Double Shortest(Double turn)
        {
            return Math.IEEERemainder(turn, Math.Tau);
        }

        private static Double Smooth(Double part)
        {
            part = Math.Clamp(part, 0.0, 1.0);
            return part * part * (3.0 - 2.0 * part);
        }
    }
}

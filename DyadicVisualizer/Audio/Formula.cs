using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Runtime.Intrinsics;

namespace Bitwave.Audio
{
    /// <summary>
    /// One step z -> f(z, c), for any f that grows like a power of z. It is kept as a list of single acts, each on the
    /// results of earlier ones. The list also holds how f changes with z and with c, which is what finding a place, making
    /// the curve and drawing the set all need.
    /// </summary>
    public sealed partial class Formula
    {
        /// <summary>f itself, its slope in z and in c, and how the slope in z changes with both.</summary>
        public const Int32 Next = 0;
        public const Int32 ByZ = 1;
        public const Int32 ByC = 2;
        public const Int32 ByZZ = 3;
        public const Int32 ByZC = 4;

        /// <summary>
        /// Around the set the pictures begin at a distance of 2 or more. The next step from there has to fit in the numbers of
        /// a graphics chip, and those go up to 2 to the power 127 for its square.
        /// </summary>
        internal const Int32 HighestPower = 63;

        private const String TooHigh = "The highest power that works here is z\u2076\u00B3.";
        private const Int32 MostActs = 400;

        private readonly record struct Act(FormulaAct Kind, Int32 First, Int32 Second, Complex Value);

        private readonly List<Act> _acts = new List<Act>();
        private readonly List<Boolean> _hasZ = new List<Boolean>();
        private readonly Dictionary<Act, Int32> _known = new Dictionary<Act, Int32>();
        private readonly Int32[] _results = new Int32[5];
        private readonly Int32[][] _still = new Int32[5][];
        private readonly Int32[][] _moving = new Int32[5][];
        private readonly FormulaTerm _term;

        private Formula(FormulaTerm term)
        {
            _term = term;
            _results[Next] = Lower(term);
            _results[ByZ] = Slope(_results[Next], true);
            _results[ByC] = Slope(_results[Next], false);
            _results[ByZZ] = Slope(_results[ByZ], true);
            _results[ByZC] = Slope(_results[ByZ], false);
            for (Int32 i = 0; i < _results.Length; i++)
            {
                List<Int32> still = new List<Int32>();
                List<Int32> moving = new List<Int32>();
                HashSet<Int32> seen = new HashSet<Int32>();
                for (Int32 k = 0; k <= i; k++)
                {
                    Gather(_results[k], seen);
                }

                List<Int32> all = new List<Int32>(seen);
                all.Sort();
                foreach (Int32 act in all)
                {
                    (_hasZ[act] ? moving : still).Add(act);
                }

                _still[i] = still.ToArray();
                _moving[i] = moving.ToArray();
            }

            if (!_hasZ[_results[Next]] || !HasC(_results[Next]))
            {
                throw new FormulaException("The formula needs both z and c in it.");
            }

            (Degree, Stride) = Grow();
            Text = term.Write(false, "z");
            Caption = "~z~(" + Degree.ToString(CultureInfo.InvariantCulture) + "~\u03B8~) = " + term.Write(true, "~z~(~\u03B8~)");
        }

        /// <summary>Far out f is this power of z. A point then runs this many times as fast after one step.</summary>
        public Int32 Degree { get; }

        /// <summary>The curve of f only has every so many harmonics: with z^2 + c every second one, with z^3 + c every third.</summary>
        public Int32 Stride { get; private set; }

        /// <summary>The formula as it can be typed.</summary>
        public String Text { get; }

        /// <summary>The equation of the curve, for on the page.</summary>
        public String Caption { get; }

        /// <summary>Whether this is z^2 + c, however it was typed.</summary>
        public Boolean IsPlain
        {
            get
            {
                FormulaRun run = new FormulaRun(this);
                Boolean same = true;
                foreach (Complex c in new Complex[] { new Complex(0.31, -0.2), new Complex(-1.1, 0.7) })
                {
                    Complex z = new Complex(0.7, 0.45) - c;
                    run.C = c;
                    same &= (run.Step(z) - (z * z + c)).Magnitude < 1e-12;
                }

                return same;
            }
        }

        public static Formula Read(String text)
        {
            return new Formula(FormulaReader.Read(text));
        }

        private Boolean HasC(Int32 result)
        {
            HashSet<Int32> seen = new HashSet<Int32>();
            Gather(result, seen);
            foreach (Int32 act in seen)
            {
                if (_acts[act].Kind == FormulaAct.C)
                {
                    return true;
                }
            }

            return false;
        }

        private void Gather(Int32 act, HashSet<Int32> seen)
        {
            if (act >= 0 && seen.Add(act))
            {
                Gather(_acts[act].First, seen);
                Gather(_acts[act].Second, seen);
            }
        }

        private Int32 Number(Complex value)
        {
            return Add(new Act(FormulaAct.Number, -1, -1, value));
        }

        private Boolean Is(Int32 act, Double value)
        {
            return _acts[act].Kind == FormulaAct.Number && _acts[act].Value == value;
        }

        private Int32 Add(Act act)
        {
            if (_known.TryGetValue(act, out Int32 at))
            {
                return at;
            }

            if (_acts.Count >= MostActs)
            {
                throw new FormulaException("This formula is too long.");
            }

            _acts.Add(act);
            _hasZ.Add(act.Kind == FormulaAct.Z || (act.First >= 0 && _hasZ[act.First]) || (act.Second >= 0 && _hasZ[act.Second]));
            _known.Add(act, _acts.Count - 1);
            return _acts.Count - 1;
        }

        /// <summary>Adds an act, or something simpler that gives the same.</summary>
        private Int32 Make(FormulaAct kind, Int32 first, Int32 second = -1)
        {
            Boolean fixedFirst = _acts[first].Kind == FormulaAct.Number;
            if (fixedFirst && (second < 0 || _acts[second].Kind == FormulaAct.Number))
            {
                Complex value = Do(kind, _acts[first].Value, second < 0 ? default : _acts[second].Value);
                if (!Complex.IsFinite(value))
                {
                    throw new FormulaException("Somewhere in this formula is a division by 0.");
                }

                return Number(value);
            }

            switch (kind)
            {
                case FormulaAct.Add when Is(first, 0.0):
                    return second;
                case FormulaAct.Add or FormulaAct.Subtract when Is(second, 0.0):
                    return first;
                case FormulaAct.Subtract when first == second:
                    return Number(0.0);
                case FormulaAct.Times when Is(first, 0.0) || Is(second, 0.0):
                    return Number(0.0);
                case FormulaAct.Times when Is(first, 1.0):
                    return second;
                case FormulaAct.Times or FormulaAct.Over when Is(second, 1.0):
                    return first;
                case FormulaAct.Over when Is(first, 0.0):
                    return first;
                case FormulaAct.Over when first == second:
                    return Number(1.0);
            }

            if (kind is FormulaAct.Add or FormulaAct.Times && first > second)
            {
                (first, second) = (second, first);
            }

            return Add(new Act(kind, first, second, default));
        }

        private static Complex Do(FormulaAct kind, Complex a, Complex b)
        {
            return kind switch
            {
                FormulaAct.Add => a + b,
                FormulaAct.Subtract => a - b,
                FormulaAct.Times => a * b,
                FormulaAct.Over => a / b,
                FormulaAct.Root => Complex.Sqrt(a),
                FormulaAct.Exp => Complex.Exp(a),
                FormulaAct.Log => Complex.Log(a),
                FormulaAct.Sin => Complex.Sin(a),
                _ => Complex.Cos(a)
            };
        }

        private Int32 Lower(FormulaTerm term)
        {
            switch (term.Act)
            {
                case FormulaAct.Number:
                    return Number(term.Value);
                case FormulaAct.Z or FormulaAct.C:
                    return Add(new Act(term.Act, -1, -1, default));
                case FormulaAct.Power:
                    return Raise(Lower(term.First!), Lower(term.Second!));
            }

            Int32 first = Lower(term.First!);
            if (term.Second != null)
            {
                return Make(term.Act, first, Lower(term.Second));
            }

            if (_hasZ[first])
            {
                throw new FormulaException(term.Act switch
                {
                    FormulaAct.Root => "\u221Az has two answers, so its curve falls apart. \u221Ac works, and so do whole powers of z.",
                    FormulaAct.Log => "log z has endlessly many answers, so its curve falls apart. log c works.",
                    _ => "With " + term.Act.ToString().ToLowerInvariant() + " of z, points do not all run away the same way, so there is no curve to play. " + term.Act.ToString().ToLowerInvariant() + " of c works."
                });
            }

            return Make(term.Act, first);
        }

        private Int32 Raise(Int32 value, Int32 power)
        {
            if (_acts[power].Kind != FormulaAct.Number || _acts[power].Value.Imaginary != 0.0)
            {
                if (_hasZ[value] || _hasZ[power])
                {
                    throw new FormulaException("The powers of z have to be whole numbers.");
                }

                return Make(FormulaAct.Exp, Make(FormulaAct.Times, power, Make(FormulaAct.Log, value)));
            }

            Double size = _acts[power].Value.Real;
            if (size != Math.Round(size))
            {
                if (_hasZ[value])
                {
                    throw new FormulaException("The powers of z have to be whole numbers. With half a power there are two answers, and the curve falls apart.");
                }

                return size == 0.5 ? Make(FormulaAct.Root, value) : Make(FormulaAct.Exp, Make(FormulaAct.Times, power, Make(FormulaAct.Log, value)));
            }

            if (Math.Abs(size) > 64.0)
            {
                throw new FormulaException(TooHigh);
            }

            // By squaring: z^5 is (z^2)^2 z.
            Int32 whole = (Int32)Math.Abs(size);
            Int32 result = Number(1.0);
            for (Int32 bit = 5 + 1; bit >= 0; bit--)
            {
                result = Make(FormulaAct.Times, result, result);
                if ((whole >> bit & 1) != 0)
                {
                    result = Make(FormulaAct.Times, result, value);
                }
            }

            return size < 0.0 ? Make(FormulaAct.Over, Number(1.0), result) : result;
        }

        /// <summary>How an act changes when z, or when c, moves a little.</summary>
        private Int32 Slope(Int32 at, Boolean byZ)
        {
            Act act = _acts[at];
            switch (act.Kind)
            {
                case FormulaAct.Number:
                    return Number(0.0);
                case FormulaAct.Z:
                    return Number(byZ ? 1.0 : 0.0);
                case FormulaAct.C:
                    return Number(byZ ? 0.0 : 1.0);
            }

            if (byZ && !_hasZ[at])
            {
                return Number(0.0);
            }

            Int32 first = Slope(act.First, byZ);
            Int32 second = act.Second < 0 ? -1 : Slope(act.Second, byZ);
            return act.Kind switch
            {
                FormulaAct.Add or FormulaAct.Subtract => Make(act.Kind, first, second),
                FormulaAct.Times => Make(FormulaAct.Add, Make(FormulaAct.Times, first, act.Second), Make(FormulaAct.Times, act.First, second)),
                FormulaAct.Over => Make(FormulaAct.Over, Make(FormulaAct.Subtract, first, Make(FormulaAct.Times, at, second)), act.Second),
                FormulaAct.Root => Make(FormulaAct.Over, first, Make(FormulaAct.Times, Number(2.0), at)),
                FormulaAct.Exp => Make(FormulaAct.Times, at, first),
                FormulaAct.Log => Make(FormulaAct.Over, first, act.First),
                FormulaAct.Sin => Make(FormulaAct.Times, Make(FormulaAct.Cos, act.First), first),
                _ => Make(FormulaAct.Subtract, Number(0.0), Make(FormulaAct.Times, Make(FormulaAct.Sin, act.First), first))
            };
        }

        /// <summary>Works out some of the acts. Values holds two numbers for each of them.</summary>
        private void Work(Int32[] which, Double[] values, Complex z, Complex c)
        {
            foreach (Int32 at in which)
            {
                Act act = _acts[at];
                Double x;
                Double y;
                switch (act.Kind)
                {
                    case FormulaAct.Number:
                        (x, y) = (act.Value.Real, act.Value.Imaginary);
                        break;
                    case FormulaAct.Z:
                        (x, y) = (z.Real, z.Imaginary);
                        break;
                    case FormulaAct.C:
                        (x, y) = (c.Real, c.Imaginary);
                        break;
                    default:
                        Double ax = values[act.First * 2];
                        Double ay = values[act.First * 2 + 1];
                        Double bx = act.Second < 0 ? 0.0 : values[act.Second * 2];
                        Double by = act.Second < 0 ? 0.0 : values[act.Second * 2 + 1];
                        switch (act.Kind)
                        {
                            case FormulaAct.Add:
                                (x, y) = (ax + bx, ay + by);
                                break;
                            case FormulaAct.Subtract:
                                (x, y) = (ax - bx, ay - by);
                                break;
                            case FormulaAct.Times:
                                (x, y) = (ax * bx - ay * by, ax * by + ay * bx);
                                break;
                            case FormulaAct.Over:
                                Double size = bx * bx + by * by;
                                (x, y) = ((ax * bx + ay * by) / size, (ay * bx - ax * by) / size);
                                break;
                            default:
                                Complex value = Do(act.Kind, new Complex(ax, ay), default);
                                (x, y) = (value.Real, value.Imaginary);
                                break;
                        }

                        break;
                }

                values[at * 2] = x;
                values[at * 2 + 1] = y;
            }
        }

        internal Double[] Room()
        {
            return new Double[_acts.Count * 2];
        }

        /// <summary>The acts that do not change along an orbit. The number says up to which result.</summary>
        internal void Prepare(Double[] values, Complex c)
        {
            Work(_still[ByZC], values, default, c);
        }

        internal void Follow(Double[] values, Complex z, Int32 upTo)
        {
            Work(_moving[upTo], values, z, default);
        }

        internal Complex Read(Double[] values, Int32 result)
        {
            Int32 at = _results[result] * 2;
            return new Complex(values[at], values[at + 1]);
        }

        /// <summary>
        /// Works out f for a z that is a series: z = sum of a[n] w^(1 - n stride). Every act gives such a series again, with
        /// its own highest power. Gives the highest power of the result.
        /// </summary>
        internal Int32 FollowSeries(FormulaSeries[] room, FormulaSeries z, Double[] values, Int32 terms)
        {
            foreach (Int32 at in _moving[Next])
            {
                Act act = _acts[at];
                if (act.Kind == FormulaAct.Z)
                {
                    room[at] = z;
                    continue;
                }

                FormulaSeries result = room[at] ??= new FormulaSeries(z.Real.Length);
                Boolean seriesA = _hasZ[act.First];
                Boolean seriesB = _hasZ[act.Second];
                Complex a = new Complex(values[act.First * 2], values[act.First * 2 + 1]);
                Complex b = new Complex(values[act.Second * 2], values[act.Second * 2 + 1]);
                switch (act.Kind)
                {
                    case FormulaAct.Add or FormulaAct.Subtract:
                        FormulaSeries first = seriesA ? room[act.First] : result.Constant(a, 0);
                        FormulaSeries second = seriesB ? room[act.Second] : result.Constant(b, 1);
                        result.SetSum(first, second, act.Kind == FormulaAct.Add ? 1.0 : -1.0, terms, Stride);
                        break;
                    case FormulaAct.Times when seriesA && seriesB:
                        result.SetProduct(room[act.First], room[act.Second], terms);
                        break;
                    case FormulaAct.Times:
                        result.SetScaled(room[seriesA ? act.First : act.Second], seriesA ? b : a, terms);
                        break;
                    case FormulaAct.Over when seriesA && !seriesB:
                        result.SetScaled(room[act.First], 1.0 / b, terms);
                        break;
                    default:
                        result.SetQuotient(seriesA ? room[act.First] : result.Constant(a, 0), room[act.Second], terms, Stride);
                        break;
                }
            }

            return room[_results[Next]].Top;
        }

        internal FormulaSeries ResultOf(FormulaSeries[] room)
        {
            return room[_results[Next]];
        }

        internal Int32 Count
        {
            get { return _acts.Count; }
        }

        /// <summary>Which power of z the formula is far out, and how far apart the other powers in it are.</summary>
        private (Int32 Degree, Int32 Stride) Grow()
        {
            // Every power counts until it is known which ones there are.
            const Int32 Terms = HighestPower + 11;
            Stride = 1;
            Int32 degree = 0;
            Int32 stride = 0;
            foreach (Complex c in new Complex[] { new Complex(0.3713, 0.2129), new Complex(-0.6177, 0.4431) })
            {
                Double[] values = Room();
                Prepare(values, c);
                FormulaSeries z = new FormulaSeries(Terms) { Top = 1 };
                z.Real[0] = 1.0;
                FormulaSeries[] room = new FormulaSeries[_acts.Count];
                FollowSeries(room, z, values, Terms);
                FormulaSeries far = ResultOf(room);
                Double most = 0.0;
                for (Int32 n = 0; n < Terms; n++)
                {
                    most = Math.Max(most, new Complex(far.Real[n], far.Imaginary[n]).Magnitude);
                }

                Boolean started = false;
                for (Int32 n = 0; n < Terms; n++)
                {
                    if (new Complex(far.Real[n], far.Imaginary[n]).Magnitude < most * 1e-11)
                    {
                        continue;
                    }

                    if (!started)
                    {
                        started = true;
                        degree = far.Top - n;
                    }

                    stride = (Int32)BigInteger.GreatestCommonDivisor(stride, degree - (far.Top - n));
                }
            }

            if (degree < 2)
            {
                throw new FormulaException("Far out this formula has to grow like z\u00B2, z\u00B3 or a higher power. Otherwise points do not run away, and there is no curve to play.");
            }

            if (degree > HighestPower)
            {
                throw new FormulaException(TooHigh);
            }

            return (degree, Math.Max(1, stride));
        }
    }

    /// <summary>Follows orbits of a formula for one c after the other. Not for more than one thread at a time.</summary>
    public sealed class FormulaRun
    {
        private readonly Formula _formula;
        private readonly Double[] _values;
        private Complex _c;

        public FormulaRun(Formula formula)
        {
            _formula = formula;
            _values = formula.Room();
        }

        public Complex C
        {
            get { return _c; }
            set
            {
                _c = value;
                _formula.Prepare(_values, value);
            }
        }

        internal Double[] Values
        {
            get { return _values; }
        }

        public Complex Step(Complex z)
        {
            _formula.Follow(_values, z, Formula.Next);
            return _formula.Read(_values, Formula.Next);
        }

        /// <summary>Works out f and everything up to one of its slopes. Ask for them with Get.</summary>
        public void Look(Complex z, Int32 upTo)
        {
            _formula.Follow(_values, z, upTo);
        }

        public Complex Get(Int32 result)
        {
            return _formula.Read(_values, result);
        }
    }

    /// <summary>A series in falling powers, from its highest power on. How far the powers lie apart is kept elsewhere.</summary>
    public sealed class FormulaSeries
    {
        public readonly Double[] Real;
        public readonly Double[] Imaginary;
        public Int32 Top;
        private FormulaSeries[]? _constants;

        public FormulaSeries(Int32 terms)
        {
            Real = new Double[terms];
            Imaginary = new Double[terms];
        }

        internal FormulaSeries Constant(Complex value, Int32 which)
        {
            _constants ??= new FormulaSeries[] { new FormulaSeries(Real.Length), new FormulaSeries(Real.Length) };
            _constants[which].Real[0] = value.Real;
            _constants[which].Imaginary[0] = value.Imaginary;
            return _constants[which];
        }

        internal void SetSum(FormulaSeries a, FormulaSeries b, Double sign, Int32 terms, Int32 stride)
        {
            Top = Math.Max(a.Top, b.Top);
            Int32 lateA = (Top - a.Top) / stride;
            Int32 lateB = (Top - b.Top) / stride;
            for (Int32 n = terms - 1; n >= 0; n--)
            {
                Double x = n >= lateA ? a.Real[n - lateA] : 0.0;
                Double y = n >= lateA ? a.Imaginary[n - lateA] : 0.0;
                Real[n] = n >= lateB ? x + sign * b.Real[n - lateB] : x;
                Imaginary[n] = n >= lateB ? y + sign * b.Imaginary[n - lateB] : y;
            }
        }

        internal void SetScaled(FormulaSeries a, Complex by, Int32 terms)
        {
            Top = a.Top;
            for (Int32 n = 0; n < terms; n++)
            {
                Double x = a.Real[n];
                Double y = a.Imaginary[n];
                Real[n] = x * by.Real - y * by.Imaginary;
                Imaginary[n] = x * by.Imaginary + y * by.Real;
            }
        }

        internal void SetProduct(FormulaSeries a, FormulaSeries b, Int32 terms)
        {
            Top = a.Top + b.Top;
            Array.Clear(Real, 0, terms);
            Array.Clear(Imaginary, 0, terms);
            for (Int32 i = 0; i < terms; i++)
            {
                Double x = a.Real[i];
                Double y = a.Imaginary[i];
                if (x != 0.0 || y != 0.0)
                {
                    AddTimes(x, y, b, i, terms);
                }
            }
        }

        /// <summary>Adds a number times another series, moved down by some places.</summary>
        private void AddTimes(Double x, Double y, FormulaSeries b, Int32 late, Int32 terms)
        {
            Int32 count = terms - late;
            Span<Double> real = Real.AsSpan(late, count);
            Span<Double> imaginary = Imaginary.AsSpan(late, count);
            ReadOnlySpan<Double> bx = b.Real.AsSpan(0, count);
            ReadOnlySpan<Double> by = b.Imaginary.AsSpan(0, count);
            Int32 n = 0;
            if (Vector128.IsHardwareAccelerated)
            {
                Vector128<Double> vx = Vector128.Create(x);
                Vector128<Double> vy = Vector128.Create(y);
                for (; n <= count - 2; n += 2)
                {
                    Vector128<Double> p = Vector128.Create(bx.Slice(n, 2));
                    Vector128<Double> q = Vector128.Create(by.Slice(n, 2));
                    (Vector128.Create<Double>(real.Slice(n, 2)) + vx * p - vy * q).CopyTo(real.Slice(n, 2));
                    (Vector128.Create<Double>(imaginary.Slice(n, 2)) + vx * q + vy * p).CopyTo(imaginary.Slice(n, 2));
                }
            }

            for (; n < count; n++)
            {
                real[n] += x * bx[n] - y * by[n];
                imaginary[n] += x * by[n] + y * bx[n];
            }
        }

        internal void SetQuotient(FormulaSeries a, FormulaSeries b, Int32 terms, Int32 stride)
        {
            // What cancelled at the front of b does not count.
            Int32 skip = 0;
            Double most = 0.0;
            for (Int32 n = 0; n < terms; n++)
            {
                most = Math.Max(most, Math.Abs(b.Real[n]) + Math.Abs(b.Imaginary[n]));
            }

            while (skip < terms - 1 && Math.Abs(b.Real[skip]) + Math.Abs(b.Imaginary[skip]) <= most * 1e-13)
            {
                skip++;
            }

            Top = a.Top - b.Top + skip * stride;
            Complex into = 1.0 / new Complex(b.Real[skip], b.Imaginary[skip]);
            Double[] restX = new Double[terms];
            Double[] restY = new Double[terms];
            Array.Copy(a.Real, restX, terms);
            Array.Copy(a.Imaginary, restY, terms);
            for (Int32 i = 0; i < terms; i++)
            {
                Double x = restX[i] * into.Real - restY[i] * into.Imaginary;
                Double y = restX[i] * into.Imaginary + restY[i] * into.Real;
                Real[i] = x;
                Imaginary[i] = y;
                if (x == 0.0 && y == 0.0)
                {
                    continue;
                }

                for (Int32 n = 1; n < terms - i && n + skip < terms; n++)
                {
                    Double bx = b.Real[n + skip];
                    Double by = b.Imaginary[n + skip];
                    restX[i + n] -= x * bx - y * by;
                    restY[i + n] -= x * by + y * bx;
                }
            }
        }
    }

    /// <summary>
    /// The curve of a formula: the z that solves z(d t) = f(z(t)), as a series a[0] w + a[1] w^(1 - stride) + ... where w
    /// goes round the circle. It starts with only the first term. Every round of Newton's method doubles how many are right.
    /// </summary>
    public sealed class FormulaCurve
    {
        private readonly Formula _formula;
        private readonly FormulaRun _run;
        private readonly FormulaSeries[] _room;
        private readonly FormulaSeries _slope;
        private readonly FormulaSeries _steep;
        private readonly FormulaSeries _open;
        private readonly FormulaSeries _move;
        private readonly FormulaSeries _step;

        public FormulaCurve(Formula formula, Int32 terms)
        {
            _formula = formula;
            _run = new FormulaRun(formula);
            _room = new FormulaSeries[formula.Count];
            Series = new FormulaSeries(terms) { Top = 1 };
            _slope = new FormulaSeries(terms);
            _steep = new FormulaSeries(terms);
            _open = new FormulaSeries(terms);
            _move = new FormulaSeries(terms);
            _step = new FormulaSeries(terms);
        }

        public FormulaSeries Series { get; }

        /// <summary>
        /// The plane is turned by this angle so that the long side of the curve lies halfway between the two speakers. Which
        /// way it is long follows from the only pair of harmonics that go round equally fast in opposite directions.
        /// </summary>
        public Double Turn
        {
            get
            {
                Complex across = 2 % _formula.Stride == 0 ? this[0] * this[2 / _formula.Stride] : Complex.Zero;
                return Math.PI / 4.0 - (across.Magnitude < 1e-12 ? 0.0 : across.Phase * 0.5);
            }
        }

        public Complex this[Int32 n]
        {
            get { return new Complex(Series.Real[n], Series.Imaginary[n]); }
        }

        /// <summary>
        /// Within this potential the curve is in pieces, and the series runs up instead of down. That happens when the
        /// formula folds or breaks in more than one place, and another of them runs away.
        /// </summary>
        public Double Breaks { get; private set; }

        /// <summary>Solves the equation for a c. With several answers it takes the one closest to the first term it had.</summary>
        public void MoveTo(Complex c, Int32 terms)
        {
            Int32 degree = _formula.Degree;
            Int32 stride = _formula.Stride;
            _run.C = c;
            Complex before = this[0];
            Array.Clear(Series.Real);
            Array.Clear(Series.Imaginary);
            Series.Real[0] = 1.0;
            Complex first = 1.0;
            Complex lead = Lead(1);
            if (degree == 2)
            {
                first = 1.0 / lead;
            }
            else if (lead != Complex.One)
            {
                Double best = Double.MaxValue;
                Complex root = Complex.FromPolarCoordinates(Math.Pow(lead.Magnitude, -1.0 / (degree - 1)), -lead.Phase / (degree - 1));
                Complex near = before == Complex.Zero ? Complex.One : before;
                for (Int32 k = 0; k < degree - 1; k++)
                {
                    Complex one = root * Complex.FromPolarCoordinates(1.0, Math.Tau * k / (degree - 1));
                    if ((one - near).Magnitude < best)
                    {
                        best = (one - near).Magnitude;
                        first = one;
                    }
                }
            }

            Series.Real[0] = first.Real;
            Series.Imaginary[0] = first.Imaginary;
            for (Int32 right = 1; right < terms;)
            {
                Int32 count = Math.Min(terms, right * 2);
                _formula.FollowSeries(_room, Series, _run.Values, count);
                FormulaSeries next = _formula.ResultOf(_room);

                // Terms that cancelled in front: the highest power is always the degree.
                Int32 skip = (next.Top - degree) / stride;
                for (Int32 n = 0; n < count; n++)
                {
                    Double x = n + skip < count ? next.Real[n + skip] : 0.0;
                    Double y = n + skip < count ? next.Imaginary[n + skip] : 0.0;
                    _steep.Real[n] = x * (degree - stride * n);
                    _steep.Imaginary[n] = y * (degree - stride * n);
                    _slope.Real[n] = Series.Real[n] * (1 - stride * n);
                    _slope.Imaginary[n] = Series.Imaginary[n] * (1 - stride * n);
                    if (n % degree == 0)
                    {
                        x -= Series.Real[n / degree];
                        y -= Series.Imaginary[n / degree];
                    }

                    _open.Real[n] = n < right ? 0.0 : x;
                    _open.Imaginary[n] = n < right ? 0.0 : y;
                }

                _step.SetProduct(_open, _slope, count);
                _move.SetQuotient(_step, _steep, count, stride);
                for (Int32 n = right; n < count; n++)
                {
                    Series.Real[n] -= _move.Real[n];
                    Series.Imaginary[n] -= _move.Imaginary[n];
                }

                right = count;
            }

            Breaks = 0.0;
            for (Int32 n = Math.Max(4, terms / 4); n < terms; n++)
            {
                Double size = Math.Abs(Series.Real[n]) + Math.Abs(Series.Imaginary[n]);
                if (!(size < 1e200))
                {
                    // From here on nothing is left of it, so it does not count.
                    Array.Clear(Series.Real, n, Series.Real.Length - n);
                    Array.Clear(Series.Imaginary, n, Series.Imaginary.Length - n);
                    break;
                }

                Breaks = Math.Max(Breaks, Math.Log(size * n * stride) / (n * stride));
            }
        }

        /// <summary>The number in front of the highest power.</summary>
        private Complex Lead(Int32 terms)
        {
            // Some terms can cancel at the front, so look a little further.
            terms = Math.Min(Series.Real.Length, 24);
            Int32 top = _formula.FollowSeries(_room, Series, _run.Values, terms);
            FormulaSeries next = _formula.ResultOf(_room);
            Int32 at = Math.Clamp((top - _formula.Degree) / _formula.Stride, 0, terms - 1);
            return new Complex(next.Real[at], next.Imaginary[at]);
        }
    }
}

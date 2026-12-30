using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;

namespace Bitwave.Audio
{
    /// <summary>
    /// One song, written part by part while it plays. All choices come from the digits of one point on the rim of the
    /// set. The point says in which bulb the song lives, and in which key it is. That bulb gives the notes, the riff and
    /// the rhythm. How deep in the bulb the song stands gives the tempo: in the middle an orbit settles at once, near the
    /// edge it takes longer and longer. The chords are what the point passes through when it is doubled. Every time the
    /// main part comes back it stands one level deeper: in the same bulb, but of the copy of the set that lies in the
    /// threads beyond it.
    /// </summary>
    public sealed class EndlessSong : OrbitWriter
    {
        /// <summary>How many copies deep a song goes, and how long the orbit of such a copy may get.</summary>
        private const Int32 MostLevels = 3;
        private const Int32 MostSteps = 130;
        private const Int32 MostNestedSteps = 700;

        /// <summary>The song itself uses the first of its 256 digits. From this one on they say who plays what.</summary>
        private const Int32 PlayerDigits = 192;
        private const Double TailSeconds = 1.4;
        private const Int32 PartBars = 8;
        private const UInt16 HalfTimeSnare = 0b0000_0000_1000_0000;

        /// <summary>In an opening the drums count as two players.</summary>
        private const Int32 Kick = SetSound.Players;
        private const Int32 Hats = SetSound.Players + 1;
        private static readonly Int32[] Band = { SetSound.Keys, SetSound.Pad, SetSound.Melody, SetSound.Bass, SetSound.Guitars, Kick, Hats };
        private static readonly UInt16[] Basslines = { Eighths, 0b1001_0010_1001_0010, Quarters, 0b1011_0010_1011_0010, 0b1000_0010_1000_0010, 0b1010_0011_1010_0010 };
        private static readonly UInt16[] HatLines = { Eighths, 0b0010_0010_0010_0010, 0b1011_1011_1011_1011, Quarters, 0b1001_0010_0100_1010 };
        private static readonly UInt16[] KickLines = { 0b1000_0010_1000_0010, Quarters, 0b1000_0010_0010_0000, 0b1001_0000_1010_0000 };

        /// <summary>The place a song comes from.</summary>
        private enum Origin
        {
            Middle,
            Needle,
            Deep,
            Home,
            Across
        }

        /// <summary>The way a song ends.</summary>
        private enum Farewell
        {
            Together,
            OneByOne,
            Stop,
            Shift,
            Dive
        }

        private readonly SongRules _rules;
        private readonly FormulaSet _set;
        private readonly DyadicNumber _number;
        private readonly DyadicNumber _players;
        private readonly InnerWalk _inner;
        private readonly String _title;
        private readonly String _name;
        private readonly OrbitPoint _home;
        private readonly Double _factor;
        private readonly Boolean _fast;
        private readonly Boolean _slow;
        private readonly Chord[] _main;
        private readonly Chord[] _verse;
        private readonly UInt16 _themeA;
        private readonly UInt16 _themeB;
        private readonly Origin _origin;
        private readonly Farewell _farewell;
        private readonly Int32[] _order;
        private readonly Int32 _leader;
        private readonly Part _singer;
        private readonly Double _haste;
        private readonly Int32 _still;
        private readonly Int32 _pace;
        private readonly Double _lowest;
        private readonly Double _tint;
        private readonly Boolean _chugs;
        private readonly Boolean _shiftsUp;
        private readonly UInt16 _bassline;
        private readonly UInt16 _hats;
        private readonly UInt16 _kicks;
        private readonly Int32 _endingBars;
        private readonly Double _ringSeconds;
        private readonly List<Stage> _stages = new List<Stage>();
        private readonly List<Int32> _starts = new List<Int32>();
        private readonly Dictionary<OrbitPoint, Complex[]> _rings = new Dictionary<OrbitPoint, Complex[]>();
        private readonly Ahead<List<KeyValuePair<OrbitPoint, Complex[]>>> _dive;
        private OrbitPoint _here;
        private Int32 _total;
        private Int32 _mains;
        private Int32 _variations;
        private Boolean _wasRiff;
        private Boolean _wasBreak;
        private Boolean _swap;
        private Boolean _keysRest;
        private Boolean _padRests;

        private EndlessSong(SongRules rules, Int64 series, Int64 index, DyadicNumber number, OrbitPoint home, SongKey harmony, Double calm, Ahead<List<KeyValuePair<OrbitPoint, Complex[]>>> dive, Double lengthSeconds) : base(StepFor(calm), harmony, rules.Set)
        {
            _rules = rules;
            _set = rules.Set;
            _number = number;
            _players = number.Copy();
            _players.Next(PlayerDigits);
            _title = "Endless " + SongName.Show(series, index);
            _name = SongName.Show(series, index, rules);
            _home = home;
            _here = home;
            Calm = calm;
            _factor = FactorFor(calm);
            Path.Settling = _factor;
            Path.Inner = rules.Inner;
            NoisePlace = OrbitPoint.Noise(_players.NextPart());
            EchoSteps = SetSound.EchoStepsFor(home, StepSamples);
            Instruments = new Instruments(number.FarAhead(), home, StepSamples, Beats(home));
            _dive = dive;
            _fast = calm < 0.45;
            _slow = calm > 0.68;

            // From here on the set inside the home of the song decides how it goes.
            _inner = new InnerWalk(rules.Inner, _players.FarAhead().FarAhead(), _factor);
            _main = Harmony.Walk(number, 4, Harmony.ChordAt(_inner.Next()));
            _verse = Harmony.Walk(number, 8, null);
            _themeA = Theme();
            _themeB = Theme();
            _origin = (Origin)_inner.Pick(5, 3, 4, 3, 3);
            _farewell = (Farewell)_inner.Pick(3, 4, _slow ? 1 : 3, 3, 3);
            _order = Array.ConvertAll(_inner.Order(Band.Length), new Converter<Int32, Int32>(place => Band[place]));
            _leader = Arrange(_order, _slow || _origin == Origin.Middle);
            _singer = _inner.Next() < 0.6 ? Part.Melody : Part.Lead;
            _haste = Math.Pow(2.0, 2.0 * _inner.Next() - 1.0);
            _pace = _inner.Pick(3, _slow ? 0 : 2, 2) switch { 0 => 2, 1 => 1, _ => 4 };
            _lowest = 128.0 * (1 << _inner.Pick(1, 3, 2));
            _tint = 0.35 + 0.9 * _inner.Next();
            _chugs = _inner.Next() < 0.5;
            _shiftsUp = _inner.Next() < 0.5;
            _bassline = Basslines[_inner.Next(Basslines.Length)];
            _hats = HatLines[_inner.Next(HatLines.Length)];
            _kicks = KickLines[_inner.Next(KickLines.Length)];
            _endingBars = _farewell is Farewell.Together or Farewell.Stop ? 2 : 4;
            _ringSeconds = (_farewell switch { Farewell.Stop => 1.6, Farewell.Shift => 4.0, Farewell.Dive => 6.5, _ => 5.2 }) * (0.85 + 0.3 * _inner.Next());

            Double bar = (Double)At(1, 0) / Bits.SampleRate;
            _total = Math.Max(16, (Int32)Math.Round((lengthSeconds - _ringSeconds - TailSeconds) / bar / 2.0) * 2);
            Double opening = _total / 12.0 * (0.5 + 0.7 * _inner.Next());
            Int32 bars = Math.Clamp((Int32)Math.Round(opening) * 2, 4, 16);
            _still = _inner.Pick(2, 3, 1) switch { 0 => 0, 1 => bars / 2, _ => bars };
            Write(Stage.BuildUp, bars, false);
        }

        /// <summary>
        /// Somebody with notes comes first, or at least second. Gives the first player with notes, who shows the orbit.
        /// </summary>
        private static Int32 Arrange(Int32[] order, Boolean notesFirst)
        {
            Predicate<Int32> sings = new Predicate<Int32>(static player => player is SetSound.Keys or SetSound.Pad or SetSound.Melody);
            Int32 at = Array.FindIndex(order, sings);
            Int32 place = !notesFirst && order[0] is Kick or SetSound.Guitars ? 1 : 0;
            (order[place], order[at]) = (order[at], order[place]);
            return Array.Find(order, new Predicate<Int32>(static player => player is SetSound.Keys or SetSound.Melody));
        }

        /// <summary>0 for the fastest songs, 1 for the slowest.</summary>
        public Double Calm { get; }

        public SongRules Rules
        {
            get { return _rules; }
        }

        /// <summary>What the band plays on in this song.</summary>
        public Instruments Instruments { get; }

        /// <summary>The place on the needle whose orbit is the noise of the drums.</summary>
        public Double NoisePlace { get; }

        /// <summary>After how many steps the echo comes back.</summary>
        public Int32 EchoSteps { get; }

        /// <summary>The bulb the song lives in.</summary>
        public OrbitPoint Home
        {
            get { return _home; }
        }

        /// <summary>The first bar that is not written yet.</summary>
        public Int32 EndBar { get; private set; }

        /// <summary>Where the song is over, or 0 while its ending is not written yet.</summary>
        public Int64 EndSample { get; private set; }

        public static EndlessSong Create(SongRules rules, Int64 series, Int64 index, Double lengthSeconds)
        {
            return Steps(rules, series, index, lengthSeconds, false).Last()!;
        }

        /// <summary>Makes a song in small steps. The last one gives the song, with all of its deep places found.</summary>
        public static IEnumerable<EndlessSong?> Steps(SongRules rules, Int64 series, Int64 index, Double lengthSeconds)
        {
            return Steps(rules, series, index, lengthSeconds, true);
        }

        private static IEnumerable<EndlessSong?> Steps(SongRules rules, Int64 series, Int64 index, Double lengthSeconds, Boolean dives)
        {
            DyadicNumber number = new DyadicNumber(series, index, rules.Set);
            OrbitPoint? home = null;
            foreach (OrbitPoint? found in FindHome(rules.Set, number, null))
            {
                home = found;
                yield return null;
            }

            if (index > 0)
            {
                OrbitPoint? before = null;
                foreach (OrbitPoint? found in FindHome(rules.Set, new DyadicNumber(series, index - 1, rules.Set), null))
                {
                    before = found;
                    yield return null;
                }

                foreach (OrbitPoint? found in FindHome(rules.Set, number, before))
                {
                    home = found;
                    yield return null;
                }
            }

            SongKey harmony = SongKey.At(number, home!);
            number.Next(12);
            Double calm = number.NextPart();

            // Finding the deep places takes a while. Most songs need the first of them only after the build-up.
            Ahead<List<KeyValuePair<OrbitPoint, Complex[]>>> dive = new Ahead<List<KeyValuePair<OrbitPoint, Complex[]>>>(Dive(home!, FactorFor(calm)));
            while (dives && dive.Step())
            {
                yield return null;
            }

            yield return new EndlessSong(rules, series, index, number, home!, harmony, calm, dive, lengthSeconds);
        }

        /// <summary>
        /// Doubles the number until it lies in the wake of a bulb with enough notes for a song, and not the one before. Every
        /// try is a step. The last one gives the bulb.
        /// </summary>
        private static IEnumerable<OrbitPoint?> FindHome(FormulaSet set, DyadicNumber number, OrbitPoint? not)
        {
            while (true)
            {
                OrbitPoint? home = set.At(number.Turn);
                if (home != null && home != not && home.Period >= 3 && home.Period <= 8)
                {
                    yield return home;
                    yield break;
                }

                number.Next(1);
                yield return null;
            }
        }

        /// <summary>The home of the song in the set itself, in the copy beyond it, in the copy inside that copy, and so on.</summary>
        private static IEnumerable<List<KeyValuePair<OrbitPoint, Complex[]>>> Dive(OrbitPoint home, Double factor)
        {
            List<KeyValuePair<OrbitPoint, Complex[]>> places = new List<KeyValuePair<OrbitPoint, Complex[]>>();
            yield return places;
            OrbitPoint? copy = home.Copy();
            yield return places;
            OrbitPoint? frame = home.Set.Heart;
            while (frame != null && frame.Period <= MostSteps && places.Count <= MostLevels)
            {
                OrbitPoint? place = home.Within(frame);
                if (place == null)
                {
                    break;
                }

                yield return places;
                while (place.FollowRay())
                {
                    yield return places;
                }

                Complex[] ring = Array.Empty<Complex>();
                foreach (Complex[]? found in place.RingInSteps(factor))
                {
                    ring = found ?? ring;
                    if (found == null)
                    {
                        yield return places;
                    }
                }

                places.Add(new KeyValuePair<OrbitPoint, Complex[]>(place, ring));
                yield return places;
                frame = copy?.Within(frame);
                yield return places;
            }
        }

        /// <summary>
        /// Rounds until a small push against the orbit has shrunk to 1%: about 3 deep inside, about 55 at the slow end.
        /// Every step is the same factor, because that is how tempo is heard. The push shrinks by this factor each round.
        /// </summary>
        private static Double FactorFor(Double calm)
        {
            return Math.Pow(0.01, 1.0 / (2.86 * Math.Pow(19.2, calm)));
        }

        private static Int32 StepFor(Double calm)
        {
            Double beats = 144.0 * Math.Pow(66.0 / 144.0, calm);
            return (Int32)Math.Round(Bits.SampleRate * 15.0 / beats / Bits.BlockSize) * Bits.BlockSize;
        }

        /// <summary>What the player and the picture may know about the song at this moment.</summary>
        public NowPlaying Snapshot()
        {
            SongPart[] parts = new SongPart[_stages.Count];
            for (Int32 i = 0; i < parts.Length; i++)
            {
                parts[i] = new SongPart(_stages[i], (Double)At(_starts[i], 0) / Bits.SampleRate);
            }

            Double end = EndSample > 0
                ? (Double)EndSample / Bits.SampleRate
                : (Double)At(Math.Max(_total, EndBar + _endingBars), 0) / Bits.SampleRate + _ringSeconds + TailSeconds;
            return new NowPlaying(_title, end) { Name = _name, Orbits = Path, Parts = parts };
        }

        /// <summary>Writes the next part. The number decides which one, or it stays the same when asked to stay.</summary>
        public void Continue(Boolean stay)
        {
            Stage last = _stages[^1];
            if (stay && last is Stage.Main or Stage.Variation)
            {
                Int32 before = EndBar;
                Write(last, PartBars, false);
                _total += EndBar - before;
                return;
            }

            Int32 left = _total - _endingBars - EndBar;
            if (last == Stage.BuildUp)
            {
                Write(Stage.Main, left < 4 || left >= 14 ? PartBars : left, left < 14);
            }
            else if (left < 4)
            {
                Write(Stage.Ending, _endingBars, true);
            }
            else if (left < 14)
            {
                Write(Stage.Main, left, true);
            }
            else if (last == Stage.Variation)
            {
                Write(_wasBreak && _number.Next(1) == 1 ? Stage.Variation : Stage.Main, PartBars, false);
            }
            else
            {
                Write(_wasRiff && _number.Next(1) == 1 ? Stage.Main : Stage.Variation, PartBars, false);
            }
        }

        /// <summary>Drops everything from this bar on and goes on with another part.</summary>
        public void Turn(Int32 bar, Stage stage)
        {
            Int64 end = At(bar, 0);
            Path = Path.Until(end);
            Events.RemoveAll(new Predicate<ScoreEvent>(note => note.Start >= end));
            Int32 last = _stages.Count - 1;
            while (_starts[last] >= bar)
            {
                _starts.RemoveAt(last);
                _stages.RemoveAt(last);
                last--;
            }

            EndBar = bar;
            EndSample = 0;
            Lead(bar - 1);
            Int64 from = At(bar - 1, 0);
            Int32 first = Events.FindIndex(new Predicate<ScoreEvent>(note => note.Start >= from));
            first = first < 0 ? Events.Count : first;
            Events.Sort(first, Events.Count - first, Comparer<ScoreEvent>.Create(new Comparison<ScoreEvent>(Compare)));
            Write(stage, stage == Stage.Ending ? _endingBars : PartBars, false);
        }

        private void Write(Stage stage, Int32 bars, Boolean last)
        {
            // The picture may still be reading the old path, so this goes on with a copy.
            Path = Path.Until(Int64.MaxValue);
            Int32 first = Events.Count;
            Seat();
            _stages.Add(stage);
            _starts.Add(EndBar);
            switch (stage)
            {
                case Stage.BuildUp:
                    BuildUp(EndBar, bars);
                    break;
                case Stage.Main:
                    Main(EndBar, bars, last);
                    break;
                case Stage.Variation:
                    bars = Variation(EndBar, bars);
                    break;
                case Stage.Ending:
                    Ending(EndBar);
                    break;
            }

            EndBar += bars;
            Colour(first);
            Events.Sort(first, Events.Count - first, Comparer<ScoreEvent>.Create(new Comparison<ScoreEvent>(Compare)));
        }

        /// <summary>
        /// Four digits for every part. One says whether another player takes the tune. The others give the keys or the pads
        /// a rest, a quarter of the time each. In slow songs the pads always stay.
        /// </summary>
        private void Seat()
        {
            Int32 digits = _players.Next(4);
            _swap = (digits & 1) != 0;
            _keysRest = (digits & 6) == 6;
            _padRests = !_slow && (digits & 12) == 8;
        }

        /// <summary>Songs grow: everything is a little louder near the end than at the start.</summary>
        private Single Force(Int32 bar)
        {
            Double part = Math.Clamp((Double)bar / _total, 0.0, 1.0);
            return (Single)(_fast ? 0.9 + 0.1 * part : _slow ? 0.7 + 0.3 * part : 0.8 + 0.2 * part);
        }

        private void Stand(OrbitPoint point, Int32 bar, Int32 bars)
        {
            Stand(point, At(bar, 0), At(bar + bars, 0));
        }

        /// <summary>c goes round in the bulb, always at the distance from the edge that belongs to the tempo.</summary>
        private void Stand(OrbitPoint point, Int64 start, Int64 end)
        {
            if (!_rings.TryGetValue(point, out Complex[]? ring))
            {
                ring = point.Ring(_factor);
                _rings.Add(point, ring);

                // The map needs the ray in a moment, and a deep one takes a while to follow.
                Ahead.Plan(new Func<Boolean>(point.FollowRay));
            }

            Path.Add(point, start, end, ring, _inner.Next());
        }

        /// <summary>Digits of the number as the rhythm of a tune, two steps for each. It starts on the first beat.</summary>
        private UInt16 Theme()
        {
            Int32 digits = 0;
            Int32 most = _slow ? 4 : 5;
            for (Int32 round = 0; round < 64; round++)
            {
                digits = _number.Next(8);
                Int32 beats = BitOperations.PopCount((UInt32)digits);
                if (digits >= 128 && beats >= 3 && beats <= most)
                {
                    break;
                }
            }

            return Stretch((UInt16)(digits << 8), 2);
        }

        /// <summary>The same digits, a number of times slower.</summary>
        private static UInt16 Stretch(UInt16 pattern, Int32 times)
        {
            Int32 slow = 0;
            for (Int32 i = 0; i * times < Score.BarSteps; i++)
            {
                slow |= (pattern & (0x8000 >> i)) != 0 ? 0x8000 >> (i * times) : 0;
            }

            return (UInt16)slow;
        }

        /// <summary>The rhythm of a place. When its ray has very few beats, those of the second ray that ends there join in.</summary>
        private static UInt16 Beats(OrbitPoint point, Int32 turn = 0)
        {
            UInt16 pattern = Rhythm(point, turn);
            if (BitOperations.PopCount(pattern) >= 5)
            {
                return pattern;
            }

            Int32 start = point.BeatAt(turn);
            for (Int32 i = 0; i < Score.BarSteps; i++)
            {
                pattern |= (UInt16)(point.BeatOnEither(start + i) ? 0x8000 >> i : 0);
            }

            return pattern;
        }

        private static Double KeysFrom(OrbitPoint point)
        {
            return point.Period == 0 || point.Notes >= 8 ? 256.0 : 380.0;
        }

        /// <summary>The orbit in even steps, a bar further on for every bar the song has been here.</summary>
        private void Around(OrbitPoint point, Int32 bar, Int32 turn, Int32 every, Chord chord, Double lowest, Single velocity, Boolean mark)
        {
            Arpeggio(point, bar, every, chord, lowest, velocity, mark, point.StepAt(turn, Score.BarSteps / every) - point.First);
        }

        /// <summary>The keys going round behind the tune, unless they have a rest.</summary>
        private void Circle(OrbitPoint point, Int32 bar, Int32 turn, Int32 every, Chord chord, Double lowest, Single velocity)
        {
            if (!_keysRest)
            {
                Around(point, bar, turn, every, chord, lowest, velocity, false);
            }
        }

        private void Pads(Int32 bar, Chord chord, Single velocity)
        {
            if (!_padRests)
            {
                Pad(bar, 1, chord, velocity);
            }
        }

        /// <summary>The bulb on the far side, where every step of the orbit splits in two.</summary>
        private static OrbitPoint Twice(OrbitPoint point)
        {
            OrbitPoint? twice = point.IsNested || !point.Frame.IsHeart ? point.Bud(1, 2) : point.Doubled();
            return twice ?? point;
        }

        /// <summary>
        /// Where the song comes from and which places it passes on the way home, one for every bar. From c = 0 the sound is a
        /// pure sine at first. On the needle the orbit never repeats. In a deep copy the view is tiny and opens up.
        /// </summary>
        private OrbitPoint[] Come(Int32 bar, Int32 bars)
        {
            List<OrbitPoint> places = _home.Ancestors();
            OrbitPoint? from = null;
            Int32 first = Math.Max(1, bars / 4);
            switch (_origin)
            {
                case Origin.Middle:
                    from = _set.Heart;
                    break;
                case Origin.Needle:
                    from = _set.Needle(_inner.Next(), _home);
                    break;
                case Origin.Deep:
                    from = _dive.Value[Math.Min(_dive.Value.Count - 1, 1 + _inner.Next(MostLevels))].Key;
                    first = bars / 2;
                    places.Clear();
                    break;
                case Origin.Across:
                    for (Int32 i = 0; i < 12 && (from == null || from == _home || from.Period < 3); i++)
                    {
                        from = _set.At(_inner.Next());
                    }

                    places.RemoveRange(0, Math.Max(0, places.Count - 2));
                    break;
                default:
                    places.Clear();
                    break;
            }

            if (from != null)
            {
                places.Remove(from);
                places.Insert(0, from);
            }

            if (places.Count == 0 || places[^1] != _home)
            {
                places.Add(_home);
            }

            Int32 rest = bars - (places.Count > 1 ? first : bars);
            places.RemoveRange(Math.Min(1, places.Count - 1), Math.Max(0, places.Count - 1 - rest));
            OrbitPoint[] at = new OrbitPoint[bars];
            for (Int32 j = 0; j < places.Count; j++)
            {
                Int32 start = j == 0 ? 0 : first + rest * (j - 1) / (places.Count - 1);
                Int32 end = places.Count == 1 ? bars : first + rest * j / (places.Count - 1);
                Stand(places[j], bar + start, end - start);
                Array.Fill(at, places[j], start, end - start);
            }

            return at;
        }

        /// <summary>
        /// The players come in one by one. The orbit of the inner set gives the order, and whether that goes fast at first
        /// or only near the end.
        /// </summary>
        private void BuildUp(Int32 bar, Int32 bars)
        {
            OrbitPoint[] at = Come(bar, bars);
            Int32 last = bars - Math.Max(1, bars / 4);
            Int32[] from = new Int32[_order.Length];
            for (Int32 rank = 0; rank < _order.Length; rank++)
            {
                Int32 player = _order[rank];
                from[rank] = (Int32)Math.Round(last * Math.Pow(rank / (_order.Length - 1.0), _haste));
                from[rank] -= player is SetSound.Pad or SetSound.Guitars ? from[rank] % 2 : 0;
                from[rank] = !_slow ? from[rank] : player == SetSound.Guitars ? bars : player == Kick ? Math.Max(from[rank], bars / 2) : from[rank];
            }

            LeadHz = 0.0;
            MelodyHz = 0.0;
            for (Int32 i = 0; i < bars; i++)
            {
                Chord chord = i >= _still ? _main[(i - _still) / 2 % _main.Length] : _main[0];
                for (Int32 rank = 0; rank < _order.Length; rank++)
                {
                    if (i >= from[rank])
                    {
                        Play(_order[rank], at[i], bar + i, i, chord, (Single)(i + 1) / bars, _order[rank] == _leader);
                    }
                }
            }

            LeadIn(bar + bars - 1);
            _wasRiff = false;
            _wasBreak = false;
        }

        /// <summary>The last bar before the band is complete.</summary>
        private void LeadIn(Int32 bar)
        {
            UInt16 beats = Beats(_home);
            Int32 way = _inner.Next(5);
            if (way == 0)
            {
                Hush(At(bar, 8), At(bar + 1, 0));
            }
            else if (_slow)
            {
                Lead(bar);
            }
            else if (way == 1)
            {
                Hits(bar, Drum.Snare, 0b0000_0000_1010_1111, 0.7f);
                Hits(bar, Drum.OpenHat, 0b0000_0000_1000_0000, 0.5f);
            }
            else if (way == 2)
            {
                Hits(bar, Drum.Snare, beats, 0.6f);
                Hits(bar, Drum.LowTom, beats, 0.7f);
            }
            else if (way == 3)
            {
                Hits(bar - 1, Drum.Snare, (UInt16)(beats & 0x00FF), 0.45f);
                Hits(bar, Drum.Snare, (UInt16)(beats & 0xFF00), 0.65f);
                Hits(bar, Drum.HighTom, 0b0000_0000_1101_0000, 0.8f);
                Hits(bar, Drum.MidTom, 0b0000_0000_0000_1100, 0.85f);
                Hits(bar, Drum.LowTom, 0b0000_0000_0000_0011, 0.95f);
            }
            else
            {
                Lead(bar);
            }
        }

        /// <summary>One bar of one player on the way in or out. Grown is 1 when the band is complete.</summary>
        private void Play(Int32 player, OrbitPoint point, Int32 bar, Int32 turn, Chord chord, Single grown, Boolean mark)
        {
            Boolean late = grown > 0.5f;
            switch (player)
            {
                case SetSound.Keys:
                    Int32 every = point.Notes == 1 ? 4 : late ? Math.Max(_slow ? 2 : 1, _pace / 2) : _pace;
                    Around(point, bar, turn, every, chord, _lowest, 0.44f + 0.11f * grown, mark);
                    if (late && _lowest < 400.0)
                    {
                        Around(point, bar, turn, 2, chord, _lowest * 2.0, 0.10f + 0.16f * grown, false);
                    }

                    break;
                case SetSound.Pad:
                    if (turn % 2 == 0)
                    {
                        Pad(bar, 2, chord, late ? 0.66f : 0.42f);
                    }

                    break;
                case SetSound.Melody:
                    UInt16 song = point.Notes == 1 ? First : turn % 2 == 0 ? Stretch(_themeA, 2) : Stretch(Beats(point, turn), 4);
                    Int32 step = point.StepAt(turn, Score.BarSteps);
                    Boolean high = _lowest > 400.0;
                    Tune(_singer, point, bar, chord, song, ref step, high ? 460.0 : 300.0, high ? 1100.0 : 720.0, 0.62f + 0.24f * grown, mark);
                    break;
                case SetSound.Bass:
                    Bass(bar, chord, late ? _bassline : First, 0.65f + 0.2f * grown, late ? 4 : 16);
                    break;
                case SetSound.Guitars:
                    if (_chugs && late)
                    {
                        Guitars(point, bar, chord, false, 0.45f + 0.3f * grown, true, turn);
                    }
                    else if (turn % 2 == 0)
                    {
                        Note(Part.Rhythm, bar, 0, StepSamples * 32, Root(chord, 100.0), 0.6f + 0.2f * grown);
                    }

                    break;
                case Kick:
                    Hits(bar, Drum.Kick, _slow ? First : grown < 0.5f ? Halves : grown < 0.75f ? _kicks : Quarters, _slow ? 0.55f : 0.7f + 0.15f * grown);
                    break;
                case Hats:
                    Hits(bar, Drum.ClosedHat, _slow ? Quarters : late ? _hats : Beats(point, turn), _slow ? 0.16f + 0.16f * grown : 0.28f + 0.26f * grown);
                    break;
            }
        }

        /// <summary>Everybody is silent from one moment to another. What still sounds then is cut off.</summary>
        private void Hush(Int64 from, Int64 until)
        {
            Events.RemoveAll(new Predicate<ScoreEvent>(note => note.Start >= from && note.Start < until));
            foreach (ScoreEvent note in Events)
            {
                if (note.Part != Part.Drum && note.Start < from && note.Start + note.Length > from)
                {
                    note.Length = (Int32)(from - note.Start);
                }
            }
        }

        /// <summary>
        /// The colour of single notes. At the moment a note starts, c stands somewhere in the bulb, and there lies a place
        /// of the inner set. Every player goes round the orbit of that place, one step a note.
        /// </summary>
        private void Colour(Int32 first)
        {
            const Int32 Steps = 12;
            Int32[] count = new Int32[(Int32)Part.Drum];
            for (Int32 i = first; i < Events.Count; i++)
            {
                ScoreEvent note = Events[i];
                if (note.Part == Part.Drum)
                {
                    continue;
                }

                Complex w = _rules.Inner.Step(Path.SettlingAt((Double)note.Start / Bits.SampleRate), count[(Int32)note.Part]++ % Steps);
                note.Bright = (Single)(_tint * Math.Clamp(w.Real + 0.4, -1.4, 1.0));
                note.Vowel = (Single)(_tint * Math.Clamp(w.Imaginary, -1.2, 1.2));
            }
        }

        /// <summary>
        /// The home of the song, each time one level deeper, and from the deepest level back to the surface. By turns this
        /// is its riff and its tune. The last one before the ending is always the tune.
        /// </summary>
        private void Main(Int32 bar, Int32 bars, Boolean last)
        {
            List<KeyValuePair<OrbitPoint, Complex[]>> places = _dive.Value;
            KeyValuePair<OrbitPoint, Complex[]> place = places[_mains % places.Count];
            _here = place.Key;
            _rings[_here] = place.Value;
            Boolean riff = !last && _mains % 2 == 0;
            if (!riff)
            {
                Chorus(bar, bars, last || _mains > 2);
            }
            else if (_fast)
            {
                Riff(bar, bars);
            }
            else
            {
                Verse(_here, bar, bars, _main);
            }

            _mains++;
            _wasRiff = riff;
            _wasBreak = false;
        }

        /// <summary>
        /// Another place on the level where the song is, straight from the digits of the number. The needle gives a break. A
        /// bulb gives a verse the first time and a solo later on. The next digit says whether that bulb is a neighbour or
        /// grows on the bulb where the song is. When the number points home again, it is the bulb behind it with twice the notes.
        /// </summary>
        private Int32 Variation(Int32 bar, Int32 bars)
        {
            OrbitPoint? place = _set.At(_number.Turn);
            _number.Next(12);
            Boolean closer = _number.Next(1) == 1;
            Chord[] chords = _variations < 2 ? _verse : Harmony.Walk(_number, 8, null);
            Boolean needle = place == null || place.OnNeedle;
            if (needle && !_wasBreak)
            {
                Boolean copy = place == null || place.Period == 3;
                Boolean top = _here.Frame.IsHeart;
                OrbitPoint two = _set.At(0.35, _home) ?? _home;
                OrbitPoint first = copy ? (top ? _set.Needle(_number.NextPart(), _home) : two.Doubled()) ?? two : place!;
                OrbitPoint second = (copy ? _set.At(0.45, _home) : first.Doubled()) ?? first;
                Break(first.Within(_here.Frame) ?? _here, second.Within(_here.Frame) ?? _here, bar);
                _wasBreak = true;
                _wasRiff = false;
                return 4;
            }

            closer &= !needle && _here.Period * place!.Period <= MostNestedSteps;
            OrbitPoint? found = needle || place == _home ? Twice(_here) : place!.Within(closer ? _here : _here.Frame);
            OrbitPoint point = found ?? Twice(_here);
            if (_variations == 0 && (closer || point.Notes < 6))
            {
                Verse(point, bar, bars, chords);
            }
            else
            {
                Solo(point.Notes >= 5 ? point : Twice(point), bar, bars, chords);
            }

            _variations++;
            _wasBreak = false;
            _wasRiff = false;
            return bars;
        }

        /// <summary>Everybody plays the rhythm of the place and the guitars move along its orbit.</summary>
        private void Riff(Int32 bar, Int32 bars)
        {
            Stand(_here, bar, bars);
            LeadHz = 0.0;
            MelodyHz = 0.0;
            Single force = Force(bar);
            Int32 slow = _here.First;
            for (Int32 i = 0; i < bars; i++)
            {
                Chord chord = _main[i % 4];
                UInt16 pattern = Beats(_here, i);
                Guitars(_here, bar + i, chord, true, force, true, i);
                Bass(bar + i, chord, (UInt16)(pattern | 0b0000_0000_0000_1010), 0.95f * force);
                Kit(bar + i, pattern, i % 4 == 0, i % 4 == 3);
                Around(_here, bar + i, i, 1, chord, KeysFrom(_here), 0.25f, true);
                if (_mains > 0 || i >= bars / 2)
                {
                    // The same rhythm four times slower.
                    Tune(_swap ? Part.Melody : Part.Lead, _here, bar + i, chord, Stretch(pattern, 4), ref slow, 460.0, 1100.0, 0.85f, false);
                }
            }

            Lead(bar + bars - 1);
        }

        /// <summary>
        /// A singing voice goes round the orbit in the rhythm of the place. Now and then the lead does that, or in slow
        /// songs the keys.
        /// </summary>
        private void Verse(OrbitPoint point, Int32 bar, Int32 bars, Chord[] chords)
        {
            Stand(point, bar, bars);
            MelodyHz = 0.0;
            LeadHz = 0.0;
            Part singer = !_swap ? Part.Melody : _slow ? Part.Key : Part.Lead;
            Single loud = !_swap ? 0.82f : _slow ? 1.0f : 0.72f;
            Single force = Force(bar);
            for (Int32 i = 0; i < bars; i++)
            {
                Chord chord = chords[i % chords.Length];
                UInt16 pattern = Beats(point, i);
                UInt16 song = _slow ? Stretch(pattern, 2) : pattern;
                Int32 step = point.StepAt(i, Score.BarSteps);
                UInt16 tune = i % 2 == 0 ? song : (UInt16)(song & 0b1111_1111_1100_0000);
                Tune(singer, point, bar + i, chord, tune, ref step, 300.0, 720.0, loud, true);
                if (_fast)
                {
                    Bass(bar + i, chord, 0b1011_1010_1011_1010, 0.85f);
                    Note(Part.Rhythm, bar + i, 0, StepSamples * 2, Root(chord, 90.0), 0.85f);
                    Note(Part.Rhythm, bar + i, 10, StepSamples * 2, Root(chord, 90.0), 0.75f);
                    Pads(bar + i, chord, 0.42f);
                    Kit(bar + i, (UInt16)(pattern & 0b1110_0111_1110_0110), i == 0, false);
                }
                else if (_slow)
                {
                    Boolean second = i >= bars / 2;
                    Bass(bar + i, chord, 0b1000_0000_0010_0000, 0.75f * force, 10);
                    Pads(bar + i, chord, 0.60f);
                    Circle(point, bar + i, i, 2, chord, KeysFrom(point), singer == Part.Key ? 0.26f : 0.34f);
                    Hits(bar + i, Drum.Kick, 0b1000_0000_0010_0000, 0.7f * force);
                    Hits(bar + i, Drum.ClosedHat, second ? Eighths : Quarters, 0.30f);
                    if (second)
                    {
                        Hits(bar + i, Drum.Snare, HalfTimeSnare, 0.6f * force);
                    }
                }
                else
                {
                    Bass(bar + i, chord, _bassline, 0.85f * force);
                    Note(Part.Rhythm, bar + i, 0, StepSamples * 8, Root(chord, 90.0), 0.7f * force);
                    Pads(bar + i, chord, 0.52f);
                    Circle(point, bar + i, i, 2, chord, KeysFrom(point), 0.26f);
                    Beat(bar + i, pattern, force, i == 0, false);
                }
            }

            Lead(bar + bars - 1);
        }

        /// <summary>The tune of the song: two rhythms made of digits of the number, on the notes of its home.</summary>
        private void Chorus(Int32 bar, Int32 bars, Boolean harmony)
        {
            Stand(_here, bar, bars);
            LeadHz = 0.0;
            MelodyHz = 0.0;
            Single force = Force(bar);
            Int32 step = _here.First;
            for (Int32 i = 0; i < bars; i++)
            {
                Chord chord = _main[i % 4];
                Int32 length = _fast ? 4 : 8;
                for (Int32 at = 0; at < Score.BarSteps; at += length)
                {
                    Note(Part.Rhythm, bar + i, at, StepSamples * length, Root(chord, 90.0), (_slow ? 0.8f : 0.95f) * force);
                }

                if (i % 4 == 0)
                {
                    step = _here.StepAt(i / 4, Score.BarSteps);
                }

                UInt16 tune = i % 4 == 2 ? _themeB : i % 4 == 3 ? (UInt16)(_themeA & 0xFF00) : _themeA;
                Int32 above = step + 1;
                Tune(_swap ? Part.Melody : Part.Lead, _here, bar + i, chord, tune, ref step, 460.0, 1100.0, 0.95f, true);
                if (harmony)
                {
                    Tune(_swap ? Part.Lead : Part.Melody, _here, bar + i, chord, tune, ref above, 560.0, 1300.0, 0.50f, false);
                }

                Pads(bar + i, chord, 0.62f);
                Circle(_here, bar + i, i, 1, chord, _here.Notes >= 8 ? 256.0 : 500.0, harmony ? 0.24f : 0.18f);
                if (_fast)
                {
                    Bass(bar + i, chord, _bassline, 0.95f * force);
                    Hits(bar + i, Drum.Kick, _kicks, 1.0f);
                    Hits(bar + i, Drum.Snare, Backbeat, 1.0f);
                    Hits(bar + i, Drum.OpenHat, Quarters, 0.45f);
                    Hits(bar + i, Drum.ClosedHat, 0b0010_0010_0010_0010, 0.4f);
                    if (i % 4 == 0)
                    {
                        Hits(bar + i, Drum.Crash, First, 0.9f);
                    }
                }
                else
                {
                    Bass(bar + i, chord, _slow ? (UInt16)0b1000_0010_1000_0010 : _bassline, 0.95f * force, 6);
                    Beat(bar + i, Beats(_here, i), force, i % 4 == 0, i % 4 == 3);
                }
            }

            Lead(bar + bars - 1);
        }

        /// <summary>The band almost stops. The orbit wanders without repeating, or it doubles.</summary>
        private void Break(OrbitPoint first, OrbitPoint second, Int32 bar)
        {
            Stand(first, bar, 2);
            Stand(second, bar + 2, 2);
            Hits(bar, Drum.Crash, First, _slow ? 0.5f : 0.8f);
            for (Int32 i = 0; i < 4; i++)
            {
                OrbitPoint point = i < 2 ? first : second;
                Chord chord = i == 3 ? _main[3] : _main[0];
                Int32 every = _slow ? 2 : 1;
                Arpeggio(point, bar + i, every, chord, KeysFrom(point), 0.54f, true, i == 1 && point.Period == 0 ? 16 / every : 0);
                Pad(bar + i, 1, chord, 0.55f);
                Bass(bar + i, chord, i < 2 ? (UInt16)0b1000_0010_0000_0000 : Beats(second), 0.9f * Force(bar));
                Hits(bar + i, Drum.Kick, _slow ? Halves : Quarters, _slow ? 0.6f : 0.95f);
                Hits(bar + i, Drum.ClosedHat, i < 2 ? (UInt16)0b0010_0010_0010_0010 : Eighths, _slow ? 0.25f : 0.4f);
                if (i >= 2 && !_slow)
                {
                    Guitars(second, bar + i, chord, false, 0.65f + 0.1f * i, false);
                }
            }

            if (_slow)
            {
                Lead(bar + 3);
                return;
            }

            Hits(bar + 2, Drum.Snare, Backbeat, 0.7f);
            Hits(bar + 3, Drum.Snare, 0b1000_1000_1010_1111, 0.75f);
        }

        /// <summary>The lead goes round a place with many notes, and in fast songs runs through it every other bar.</summary>
        private void Solo(OrbitPoint point, Int32 bar, Int32 bars, Chord[] chords)
        {
            Stand(point, bar, bars);
            LeadHz = 0.0;
            MelodyHz = 0.0;
            Single force = Force(bar);
            Int32 step = point.First;
            for (Int32 i = 0; i < bars; i++)
            {
                Chord chord = chords[i % chords.Length];
                UInt16 pattern = Beats(point, i);
                Boolean high = i >= bars / 2;
                if (_slow)
                {
                    Tune(_swap ? Part.Melody : Part.Lead, point, bar + i, chord, Stretch(pattern, 2), ref step, high ? 560.0 : 460.0, high ? 1300.0 : 1100.0, 0.95f, true);
                }
                else if (i % 2 == 0)
                {
                    step = point.StepAt(i, Score.BarSteps);
                    Tune(Part.Lead, point, bar + i, chord, pattern, ref step, 460.0, 1100.0, 1.0f, true);
                }
                else
                {
                    Run(point, bar + i, chord, high ? 560.0 : 400.0, high ? 1300.0 : 1000.0, 0.95f, point.StepAt(i, Score.BarSteps) - point.First);
                }

                Pads(bar + i, chord, _slow ? 0.60f : 0.45f);
                if (_fast)
                {
                    Guitars(point, bar + i, chord, false, 0.9f * force, true, i);
                    Bass(bar + i, chord, (UInt16)(pattern | Backbeat), 0.95f * force);
                    Kit(bar + i, pattern, i % 4 == 0, i % 4 == 3);
                }
                else
                {
                    Note(Part.Rhythm, bar + i, 0, StepSamples * 8, Root(chord, 90.0), 0.8f * force);
                    Note(Part.Rhythm, bar + i, 8, StepSamples * 8, Root(chord, 90.0), 0.7f * force);
                    Bass(bar + i, chord, _slow ? (UInt16)0b1000_0010_1000_0010 : _bassline, 0.9f * force, 6);
                    Circle(point, bar + i, i, _slow ? 1 : 2, chord, KeysFrom(point), 0.20f);
                    Beat(bar + i, pattern, force, i % 4 == 0, i % 4 == 3);
                }
            }

            Lead(bar + bars - 1);
        }

        private void Ending(Int32 bar)
        {
            switch (_farewell)
            {
                case Farewell.OneByOne:
                    OneByOne(bar);
                    break;
                case Farewell.Stop:
                    Stop(bar);
                    break;
                case Farewell.Shift:
                    Shift(bar);
                    break;
                case Farewell.Dive:
                    Sink(bar);
                    break;
                default:
                    Together(bar);
                    break;
            }
        }

        /// <summary>The song is over when its last chord has rung out, which starts here.</summary>
        private void Finish(Int64 ringStart)
        {
            Int64 end = ringStart + (Int64)((_ringSeconds + TailSeconds) * Bits.SampleRate);
            EndSample = (end + Bits.RowSize - 1) / Bits.RowSize * Bits.RowSize;
        }

        /// <summary>The players leave in the opposite order in which they came. Who was first is last.</summary>
        private void OneByOne(Int32 bar)
        {
            Int64 ringStart = At(bar + _endingBars, 0);
            Finish(ringStart);
            List<OrbitPoint> places = _home.Ancestors();
            OrbitPoint before = places[Math.Max(0, places.Count - 2)];
            OrbitPoint final = _origin == Origin.Middle ? _set.Heart : _home;
            Stand(_home, bar, _endingBars - 1);
            Stand(before, bar + _endingBars - 1, 1);
            Stand(final, ringStart, EndSample);
            Hits(bar, Drum.Crash, First, _slow ? 0.4f : 0.7f);
            LeadHz = 0.0;
            MelodyHz = 0.0;
            for (Int32 i = 0; i < _endingBars; i++)
            {
                Single left = 1.0f - (Single)i / _endingBars;
                for (Int32 rank = 0; rank < _order.Length; rank++)
                {
                    Int32 player = _order[rank];
                    Boolean stays = player == _leader || rank < _order.Length * left - 1.0f;
                    if (stays && !(_slow && player == SetSound.Guitars))
                    {
                        Play(player, i < _endingBars - 1 ? _home : before, bar + i, i, _main[i == _endingBars - 1 ? 0 : i % 4], left, player == _leader);
                    }
                }
            }

            Last(bar + _endingBars, _leader, final, 0.7f);
        }

        /// <summary>One last note of one player, or a chord of the pads.</summary>
        private void Last(Int32 bar, Int32 player, OrbitPoint point, Single force)
        {
            Chord home = _main[0];
            Int32 ring = (Int32)(_ringSeconds * Bits.SampleRate);
            Path.Mark(At(bar, 0), point.First);
            switch (player)
            {
                case SetSound.Pad:
                    Pad(bar, Math.Max(1, (Int32)(ring / At(1, 0))), home, force);
                    break;
                case SetSound.Melody:
                    Note(_singer, bar, 0, ring, Root(home, 300.0), force);
                    break;
                default:
                    Key(bar, 0, ring / StepSamples, Root(home, _lowest), force, 0.0);
                    Key(bar, 1, ring / StepSamples, Harmony.Above(home, 7, _lowest > 400.0 ? 5 : 4), force * 0.6f, -0.4);
                    Key(bar, 2, ring / StepSamples, Harmony.Above(home, home.Triad[1] + 12, _lowest > 400.0 ? 5 : 4), force * 0.5f, 0.4);
                    break;
            }
        }

        /// <summary>One hit of everybody together, and then only the room.</summary>
        private void Stop(Int32 bar)
        {
            Int64 ringStart = At(bar + _endingBars, 0);
            Finish(ringStart);
            Stand(_home, At(bar, 0), EndSample);
            Chord home = _main[0];
            UInt16 pattern = Beats(_home);
            Int32 step = _home.First;
            LeadHz = 0.0;
            MelodyHz = 0.0;
            for (Int32 i = 0; i < _endingBars; i++)
            {
                UInt16 beats = i == 0 ? pattern : (UInt16)(pattern & 0xFFF0);
                Tune(_swap ? Part.Melody : Part.Lead, _home, bar + i, home, _slow ? Stretch(beats, 2) : beats, ref step, 460.0, 1100.0, 0.9f, true);
                Guitars(_home, bar + i, home, true, _slow ? 0.7f : 1.0f, !_slow, i);
                Bass(bar + i, home, (UInt16)(beats | First), 0.95f, 4);
                Hits(bar + i, Drum.Kick, (UInt16)(beats | First), _slow ? 0.7f : 1.0f);
                Hits(bar + i, Drum.Snare, _slow ? HalfTimeSnare : Backbeat, _slow ? 0.6f : 1.0f);
                Hits(bar + i, Drum.ClosedHat, _slow ? Quarters : _hats, 0.4f);
            }

            Hush(At(bar + _endingBars - 1, 12), ringStart);
            Int32 bang = StepSamples * 2;
            Single force = _slow ? 0.8f : 1.0f;
            Path.Mark(ringStart, _home.First);
            Note(Part.Rhythm, bar + _endingBars, 0, bang, Root(home, 90.0), force);
            Note(Part.Bass, bar + _endingBars, 0, bang, Root(home, 41.0), force);
            Note(Part.Lead, bar + _endingBars, 0, bang, Root(home, 500.0), 0.9f * force);
            Key(bar + _endingBars, 0, 2, Root(home, _lowest), 0.6f, 0.0);
            Hits(bar + _endingBars, Drum.Kick, First, force);
            Hits(bar + _endingBars, Drum.Snare, First, force);
        }

        /// <summary>Every bar all ones move one place to the left, or to the right: the same notes an octave further on.</summary>
        private void Shift(Int32 bar)
        {
            Int64 ringStart = At(bar + _endingBars, 0);
            Finish(ringStart);
            List<OrbitPoint> places = _home.Ancestors();
            Stand(_home, bar, 2);
            Stand(places[0], bar + 2, _endingBars - 2);
            Path.Add(_set.Heart, ringStart, EndSample);
            Chord home = _main[0];
            Hits(bar, Drum.Crash, First, _slow ? 0.4f : 0.7f);
            for (Int32 i = 0; i < _endingBars; i++)
            {
                Double lowest = _shiftsUp ? 128.0 * (1 << i) : 1024.0 / (1 << i);
                OrbitPoint point = i < 2 ? _home : places[0];
                Around(point, bar + i, i, _slow || i > 1 ? 2 : 1, home, lowest, 0.55f - 0.06f * i, true);
                if (i % 2 == 0)
                {
                    Pad(bar + i, 2, home, 0.6f - 0.1f * i);
                }

                if (i < 2)
                {
                    Bass(bar + i, home, i == 0 ? _bassline : First, 0.8f, i == 0 ? 4 : 16);
                    Hits(bar + i, Drum.Kick, i == 0 ? Quarters : First, _slow ? 0.5f : 0.85f);
                }

                Hits(bar + i, Drum.ClosedHat, i < 2 ? _hats : Quarters, 0.34f - 0.07f * i);
            }

            Path.Mark(ringStart, 0);
            Int32 ring = (Int32)(_ringSeconds * Bits.SampleRate);
            if (_shiftsUp)
            {
                Key(bar + _endingBars, 0, ring / StepSamples, Root(home, 1000.0), 0.34f, 0.0);
            }
            else
            {
                Note(Part.Bass, bar + _endingBars, 0, ring, Root(home, 60.0), 0.9f);
                Key(bar + _endingBars, 0, ring / StepSamples, Root(home, 120.0), 0.5f, 0.0);
            }

            Pad(bar + _endingBars, Math.Max(1, (Int32)(ring / At(1, 0))), home, 0.45f);
        }

        /// <summary>The band falls away while c goes down into the deepest copy, and the song ends there.</summary>
        private void Sink(Int32 bar)
        {
            Int64 ringStart = At(bar + _endingBars, 0);
            Finish(ringStart);
            OrbitPoint deep = _dive.Value[^1].Key;
            deep = deep == _here ? _home : deep;
            Stand(_here, bar, 2);
            Stand(deep, At(bar + 2, 0), EndSample);
            Hits(bar, Drum.Crash, First, _slow ? 0.45f : 0.75f);
            LeadHz = 0.0;
            MelodyHz = 0.0;
            for (Int32 i = 0; i < _endingBars; i++)
            {
                OrbitPoint point = i < 2 ? _here : deep;
                Chord chord = _main[(4 - _endingBars + i) % 4 == 3 ? 0 : i % 4];
                Int32 step = point.StepAt(i, Score.BarSteps);
                Tune(_singer, point, bar + i, chord, Stretch(Beats(point, i), i < 2 ? 2 : 4), ref step, 300.0, 720.0, 0.8f - 0.08f * i, true);
                Around(point, bar + i, i, 2, chord, KeysFrom(point), 0.34f - 0.05f * i, false);
                if (i % 2 == 0)
                {
                    Pad(bar + i, 2, chord, 0.7f);
                    Bass(bar + i, chord, First, 0.7f, 16);
                }
            }

            Last(bar + _endingBars, SetSound.Pad, deep, 0.7f);
            Last(bar + _endingBars, SetSound.Melody, deep, 0.6f);
        }

        /// <summary>The whole band back the way to c = 0, and a last chord that rings there as a pure sine.</summary>
        private void Together(Int32 bar)
        {
            List<OrbitPoint> places = _home.Ancestors();
            OrbitPoint most = _home.Period <= 4 ? _home.Doubled() ?? _home : _home;
            OrbitPoint less = most == _home && places.Count > 1 ? places[^2] : _home;
            OrbitPoint least = places[0];
            Chord home = _main[0];
            Int64 ringStart = At(bar + 2, 0);
            Finish(ringStart);
            Stand(most, bar, 1);
            Stand(less, At(bar + 1, 0), At(bar + 1, 8));
            Stand(least, At(bar + 1, 8), ringStart);
            Path.Add(_set.Heart, ringStart, EndSample);

            Int32 every = _slow ? 2 : 1;
            Arpeggio(most, bar, every, home, KeysFrom(most) * 4.0 / 3.0, 0.5f, true);
            for (Int32 i = 0; i < 16; i += i < 8 ? every : 2)
            {
                OrbitPoint point = i < 8 ? less : least;
                Int32 step = point.First + (i < 8 ? i / every : (i - 8) / 2);
                Path.Mark(At(bar + 1, i), step);
                Key(bar + 1, i, i < 8 ? every : 2, Word(point, step, home, KeysFrom(most) * 4.0 / 3.0), 0.55f, i % 4 < 2 ? -0.5 : 0.5);
            }

            Path.Mark(ringStart, 0);
            LeadHz = 0.0;
            UInt16 pattern = Beats(most);
            Int32 lead = most.First;
            Pad(bar, 2, home, 0.6f);
            Tune(Part.Lead, most, bar, home, _slow ? Stretch(pattern, 2) : pattern, ref lead, 460.0, 1100.0, 0.95f, false);
            if (_slow)
            {
                Note(Part.Rhythm, bar, 0, StepSamples * 16, Root(home, 90.0), 0.75f);
                Bass(bar, home, Halves, 0.8f, 8);
                Bass(bar + 1, home, First, 0.7f, 16);
                Hits(bar, Drum.Kick, 0b1000_0000_0010_0000, 0.7f);
                Hits(bar, Drum.Snare, HalfTimeSnare, 0.7f);
                Hits(bar, Drum.ClosedHat, Eighths, 0.3f);
                Hits(bar + 1, Drum.ClosedHat, Quarters, 0.25f);
            }
            else
            {
                Guitars(most, bar, home, false, 1.0f, true);
                Guitars(least, bar + 1, home, false, 1.0f, false);
                Bass(bar, home, pattern, 1.0f);
                Bass(bar + 1, home, Eighths, 1.0f);
                Hits(bar, Drum.Kick, pattern, 1.0f);
                Hits(bar, Drum.Snare, Backbeat, 1.0f);
                Hits(bar, Drum.ClosedHat, Eighths, 0.5f);
                Hits(bar + 1, Drum.Kick, Quarters, 1.0f);
                Hits(bar + 1, Drum.Crash, Halves, 0.6f);
                Hits(bar + 1, Drum.Snare, 0b0000_1000_1010_1111, 0.85f);
            }

            Int32 ring = (Int32)(_ringSeconds * Bits.SampleRate);
            Single force = _slow ? 0.75f : 1.0f;
            Note(Part.Rhythm, bar + 2, 0, ring, Root(home, 100.0), force);
            Note(Part.Bass, bar + 2, 0, ring, Root(home, 50.0), force);
            Note(Part.Lead, bar + 2, 0, ring, Root(home, 500.0), 0.9f * force);
            Pad(bar + 2, Math.Max(1, (Int32)(ring / At(1, 0))), home, 0.7f);
            Hits(bar + 2, Drum.Kick, First, force);
            Hits(bar + 2, Drum.Crash, First, force);
            if (!_slow)
            {
                Hits(bar + 2, Drum.Snare, First, 1.0f);
            }
        }

        /// <summary>The drums of the songs that are not fast. In slow ones the snare comes half as often.</summary>
        private void Beat(Int32 bar, UInt16 pattern, Single force, Boolean crash, Boolean openLast)
        {
            UInt16 snare = _slow ? HalfTimeSnare : Backbeat;
            UInt16 kick = (UInt16)((Stretch(pattern, 2) | First) & ~snare);
            Hits(bar, Drum.Kick, kick, force);
            Hits(bar, Drum.Snare, snare, 0.95f * force);
            Hits(bar, Drum.ClosedHat, openLast ? (UInt16)(_hats & 0b1111_1111_1111_1100) : _hats, 0.45f * force);
            if (openLast)
            {
                Hits(bar, Drum.OpenHat, 0b0000_0000_0000_0010, 0.4f * force);
            }

            if (crash)
            {
                Hits(bar, Drum.Crash, First, 0.75f * force);
            }
        }

        /// <summary>The drums of the fast songs: the kick has the rhythm of the place.</summary>
        private void Kit(Int32 bar, UInt16 kick, Boolean crash, Boolean openLast)
        {
            Hits(bar, Drum.Kick, (UInt16)(kick & ~Backbeat), 1.0f);
            Hits(bar, Drum.Snare, Backbeat, 1.0f);
            Hits(bar, Drum.ClosedHat, openLast ? (UInt16)(_hats & 0b1111_1111_1111_1100) : _hats, 0.55f);
            if (openLast)
            {
                Hits(bar, Drum.OpenHat, 0b0000_0000_0000_0010, 0.5f);
            }

            if (crash)
            {
                Hits(bar, Drum.Crash, First, 0.8f);
            }
        }

        /// <summary>The way into the next part, each time another one.</summary>
        private void Lead(Int32 bar)
        {
            Int32 way = _inner.Next(5);
            if (way == 0)
            {
                Hush(At(bar, 13), At(bar + 1, 0));
                return;
            }

            if (!_slow)
            {
                UInt16 beats = Beats(_here, way);
                switch (way)
                {
                    case 1:
                        Hits(bar, Drum.Snare, 0b0000_0000_0010_1111, 0.75f);
                        break;
                    case 2:
                        Hits(bar, Drum.HighTom, (UInt16)(beats & 0x00F0), 0.8f);
                        Hits(bar, Drum.MidTom, (UInt16)(beats & 0x000C), 0.85f);
                        Hits(bar, Drum.LowTom, (UInt16)(beats & 0x0003 | 1), 0.95f);
                        break;
                    case 3:
                        Hits(bar, Drum.Kick, 0b0000_0000_0000_1010, 0.9f);
                        Hits(bar, Drum.OpenHat, 0b0000_0000_0000_1000, 0.5f);
                        Hits(bar, Drum.Snare, 0b0000_0000_0000_0101, 0.7f);
                        break;
                    default:
                        Fill(bar);
                        break;
                }

                return;
            }

            Hits(bar, Drum.HighTom, 0b0000_0000_0000_1000, 0.45f);
            Hits(bar, Drum.MidTom, 0b0000_0000_0000_0010, 0.5f);
            Hits(bar, Drum.LowTom, 0b0000_0000_0000_0001, 0.55f);
        }
    }
}

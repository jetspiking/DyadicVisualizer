using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;

namespace Bitwave.Audio
{
    /// <summary>
    /// Plays one song after the other without ever stopping. It writes each part shortly before it sounds, so there is
    /// always time to send the music somewhere else. The same number always gives the same songs. It knows nothing about
    /// windows or speakers.
    /// </summary>
    public sealed class EndlessTrack : ISoundSource, IStemLevels
    {
        private const Int32 Nothing = -1;

        /// <summary>How long the last echo of a song may sound on under the next one.</summary>
        private const Int32 EchoBlocks = 5 * Bits.SampleRate / 2 / Bits.BlockSize;

        private readonly Single[] _echoLeft = new Single[Bits.BlockSize];
        private readonly Single[] _echoRight = new Single[Bits.BlockSize];

        private CurveBand _band;
        private CurveBand? _before;
        private Int32 _echo;
        private SetSound _sound;
        private EndlessSong _song;
        private Int64 _index;
        private Int64 _sample;
        private Int32 _nextEvent;
        private Int32 _asked = Nothing;
        private Double _lengthSeconds;
        private Boolean _stay;
        private NowPlaying _now;
        private readonly Func<Double, Int64>? _seed;
        private Ahead<EndlessSong?>? _next;
        private Boolean _called;
        private SongName? _wanted;
        private Int64 _nextSeries;
        private Int64 _nextIndex;
        private Double _nextLength;
        private SongRules _nextRules;
        private SongRules _rules;

        public EndlessTrack(Int64 series, Int64 index, Double lengthSeconds, SongRules? rules = null)
        {
            _rules = rules ?? SongRules.Plain;
            _nextRules = _rules;
            Series = series;
            _lengthSeconds = lengthSeconds;
            Start(index);
        }

        /// <summary>Every song comes from a number of its own. The seed is asked for it, and told in how many seconds that song starts.</summary>
        public EndlessTrack(Func<Double, Int64> seed, Double lengthSeconds, SongRules? rules = null)
        {
            _rules = rules ?? SongRules.Plain;
            _nextRules = _rules;
            _seed = seed;
            _lengthSeconds = lengthSeconds;
            Start(0);
        }

        /// <summary>The number the songs come from.</summary>
        public Int64 Series { get; private set; }

        /// <summary>How long songs get. Counts from the next song on.</summary>
        public Double LengthSeconds
        {
            get { return Volatile.Read(ref _lengthSeconds); }
            set { Volatile.Write(ref _lengthSeconds, value); }
        }

        /// <summary>The formulas that songs follow. Counts from the next song on.</summary>
        public SongRules Rules
        {
            get { return Volatile.Read(ref _rules); }
            set { Volatile.Write(ref _rules, value); }
        }

        /// <summary>Keeps making new music for the part that is playing until it is told to go on.</summary>
        public Boolean Stay
        {
            get { return Volatile.Read(ref _stay); }
            set { Volatile.Write(ref _stay, value); }
        }

        public NowPlaying Now
        {
            get { return Volatile.Read(ref _now); }
        }

        public VoiceInfo[] Voices
        {
            get { return CurveBand.Voices; }
        }

        public Double Position
        {
            get { return (Double)_sample / Bits.SampleRate; }
        }

        public Boolean Ended
        {
            get { return false; }
        }

        public String[] StemNames
        {
            get { return CurveBand.Stems; }
        }

        public Double StemLevel(Int32 stem)
        {
            return _band.StemLevel(stem);
        }

        /// <summary>The song that is playing, for looking at how it was made.</summary>
        public EndlessSong Song
        {
            get { return _song; }
        }

        /// <summary>Goes to another part within one to three bars. After that the set decides again.</summary>
        public void Push(Stage stage)
        {
            Interlocked.Exchange(ref _asked, (Int32)stage);
        }

        /// <summary>
        /// Goes to a later or an earlier song right away. When that song was called before, that is the one. Only for the
        /// thread that renders.
        /// </summary>
        public void Skip(Int32 songs)
        {
            Start(Math.Max(0, _index + songs));
            _wanted = null;
            _before = null;
        }

        /// <summary>
        /// The song to call in next, or null for one with a new number. Only for songs that each have a number of their own.
        /// </summary>
        public void Ask(SongName? name)
        {
            _wanted = name;
            _called = false;
            _next = null;
        }

        /// <summary>
        /// Calls the next song in for right now, while this one plays on. Says whether it is there. It is made by the work
        /// that is planned ahead.
        /// </summary>
        public Boolean Call()
        {
            if (!_called || _next == null || _nextRules != Rules)
            {
                Prepare(0.0);
                _called = true;
            }

            return _next!.Ready && _next.Value!.Instruments.Ready;
        }

        public void Seek(Double seconds)
        {
            Int64 target = Math.Max(0, (Int64)(seconds * Bits.SampleRate));
            while (_song.EndSample == 0 && Written() < target)
            {
                _song.Continue(Stay);
            }

            Publish();
            Int64 end = _song.EndSample > 0 ? _song.EndSample - Bits.RowSize : target;
            target = Math.Min(target, end);
            _sample = target - target % Bits.BlockSize;
            _nextEvent = 0;
            while (_nextEvent < _song.Events.Count && _song.Events[_nextEvent].Start < _sample)
            {
                _nextEvent++;
            }

            _band.Silence();
        }

        public void Render(Single[] left, Single[] right, UInt16 mask)
        {
            if (_song.EndSample > 0 && _sample >= _song.EndSample)
            {
                _before = _band;
                _echo = EchoBlocks;
                Start(_index + 1);
            }

            Int32 asked = Interlocked.Exchange(ref _asked, Nothing);
            if (asked != Nothing)
            {
                Turn((Stage)asked);
            }

            // A song that starts deep in the set takes a moment to find its place, so that begins in time.
            if (_song.EndSample > 0 && _next == null)
            {
                Prepare((Double)(_song.EndSample - _sample) / Bits.SampleRate);
            }

            // Two bars ahead: the way into a copy of the set takes the last bar of a part.
            if (_song.EndSample == 0 && _sample + 2 * BarSamples >= Written())
            {
                _song.Continue(Stay);
                Publish();
            }

            if (_sample % Bits.RowSize == 0)
            {
                _band.MoveTo(_song.Path.PlaceAt(Position));
                Shape();
            }

            while (_nextEvent < _song.Events.Count && _song.Events[_nextEvent].Start < _sample + Bits.BlockSize)
            {
                _band.Trigger(_song.Events[_nextEvent]);
                _nextEvent++;
            }

            _band.Render(left, right, mask, _sample);
            _sample += Bits.BlockSize;
            RingOut(left, right, mask);
        }

        /// <summary>The song before is over, but its last echo is not cut off.</summary>
        private void RingOut(Single[] left, Single[] right, UInt16 mask)
        {
            if (_before == null)
            {
                return;
            }

            _before.Render(_echoLeft, _echoRight, mask, _sample);
            Single loud = (Single)_echo / EchoBlocks;
            Single less = 1.0f / EchoBlocks / Bits.BlockSize;
            for (Int32 i = 0; i < left.Length; i++)
            {
                left[i] += _echoLeft[i] * (loud - less * i);
                right[i] += _echoRight[i] * (loud - less * i);
            }

            if (--_echo == 0)
            {
                _before = null;
            }
        }

        public void Capture(StageRow row, UInt16 mask)
        {
            row.Position = Position;
            _band.Capture(row, mask);
        }

        public void Dispose()
        {
        }

        private void Shape()
        {
            _sound.Follow(_song.Path, _song.Calm, _song.NoisePlace, Position);
            _band.Follow(_sound);
        }

        private Int64 BarSamples
        {
            get { return (Int64)_song.StepSamples * Score.BarSteps; }
        }

        private Int64 Written()
        {
            return _song.EndBar * BarSamples;
        }

        [MemberNotNull(nameof(_now))]
        private void Publish()
        {
            Volatile.Write(ref _now, _song.Snapshot());
        }

        private void Prepare(Double secondsAhead)
        {
            _nextSeries = _seed == null ? Series : _wanted?.Series ?? _seed(secondsAhead);
            _nextIndex = _seed == null ? _index + 1 : _wanted?.Index ?? 0;
            _nextLength = LengthSeconds;
            _nextRules = Rules;
            _next = new Ahead<EndlessSong?>(EndlessSong.Steps(_nextRules, _nextSeries, _nextIndex, _nextLength));
        }

        /// <summary>
        /// Every song gets a band of its own. Otherwise a little of the song before would sound along, and then the same song
        /// would not be exactly the same the next time.
        /// </summary>
        [MemberNotNull(nameof(_song), nameof(_now), nameof(_band), nameof(_sound))]
        private void Start(Int64 index)
        {
            Boolean ended = _song != null && _song.EndSample > 0 && _sample >= _song.EndSample;
            Boolean ready = _next != null && _nextLength == LengthSeconds && _nextRules == Rules && (_seed == null ? _nextIndex == index : ended || _called);
            if (_seed != null)
            {
                Series = ready ? _nextSeries : _wanted?.Series ?? _seed(0.0);
                index = ready ? _nextIndex : _wanted?.Index ?? 0;
            }

            _index = index;
            _song = ready ? _next!.Value! : EndlessSong.Create(Rules, Series, _index, LengthSeconds);
            _next = null;
            _called = false;
            _sample = 0;
            _nextEvent = 0;
            _band = new CurveBand();
            _sound = new SetSound();
            _band.Take(_song.Rules.Set);
            _band.Take(_song.Instruments, _song.EchoSteps * _song.StepSamples);
            Publish();
        }

        /// <summary>
        /// Parts are made of pairs of bars, so this waits for the end of a pair that is at least one bar away. While the
        /// last chord of a song rings there is nothing left to change.
        /// </summary>
        private void Turn(Stage stage)
        {
            NowPlaying now = _song.Snapshot();
            Int64 partStart = (Int64)Math.Round(now.Parts[now.PartAt(Position)].Start * Bits.SampleRate) / BarSamples;
            Int64 bar = _sample / BarSamples + 1;
            Int64 turn = bar + 1;
            turn += (turn - partStart) % 2;
            if (_song.EndSample > 0 && turn >= _song.EndBar)
            {
                return;
            }

            _song.Turn((Int32)turn, stage);
            if (_song.EndSample == 0 && !_called)
            {
                _next = null;
            }

            Publish();
        }
    }
}

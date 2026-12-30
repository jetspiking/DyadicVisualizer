using System;
using System.Numerics;
using System.Threading;

namespace Bitwave.Audio
{
    /// <summary>Which stage light a voice uses.</summary>
    public enum Gel
    {
        Red,
        Amber,
        White,
        Blue,
        Pink
    }

    public sealed class VoiceInfo
    {
        public VoiceInfo(String name, Gel gel, Single weight)
        {
            Name = name;
            Gel = gel;
            Weight = weight;
        }

        public String Name { get; }

        public Gel Gel { get; }

        /// <summary>How strongly this voice lights the bars.</summary>
        public Single Weight { get; }
    }

    /// <summary>The parts a song from the set goes through.</summary>
    public enum Stage
    {
        BuildUp,
        Main,
        Variation,
        Ending
    }

    /// <summary>One part of a song and when it starts, in seconds.</summary>
    public readonly struct SongPart
    {
        public SongPart(Stage stage, Double start)
        {
            Stage = stage;
            Start = start;
        }

        public Stage Stage { get; }

        public Double Start { get; }
    }

    /// <summary>
    /// The song a slice of sound belongs to. It never changes, so the picture can read it while the sound is already
    /// further on, even in the next song.
    /// </summary>
    public sealed class NowPlaying
    {
        public NowPlaying(String title, Double duration)
        {
            Title = title;
            Duration = duration;
        }

        public String Title { get; }

        public Double Duration { get; }

        /// <summary>The text that brings this song back, for music that is made while it plays. See SongName.</summary>
        public String? Name { get; init; }

        /// <summary>The walk through the Mandelbrot set that this music was written from, if it was.</summary>
        public OrbitPath? Orbits { get; init; }

        /// <summary>The parts that are known so far, or empty for music that is not made while it plays.</summary>
        public SongPart[] Parts { get; init; } = Array.Empty<SongPart>();

        /// <summary>The part at a moment, as a place in Parts.</summary>
        public Int32 PartAt(Double seconds)
        {
            Int32 at = Parts.Length - 1;
            while (at > 0 && Parts[at].Start > seconds)
            {
                at--;
            }

            return at;
        }
    }

    /// <summary>What every voice was doing during one slice of 2^10 samples.</summary>
    public sealed class StageRow
    {
        public readonly UInt16[] Words = new UInt16[Bits.VoiceRows];
        public readonly Single[] Levels = new Single[Bits.VoiceRows];

        /// <summary>How far outside the Julia set each voice runs. See JuliaWave.</summary>
        public readonly Single[] Potentials = new Single[Bits.VoiceRows];

        /// <summary>The own tone of each voice, for music that has them.</summary>
        public readonly NoteTone[] Tones = new NoteTone[Bits.VoiceRows];

        /// <summary>How far the second point of each voice is behind the first, as a part of a turn.</summary>
        public readonly Double[] Behind = new Double[Bits.VoiceRows];
        public Double Position;
        public NowPlaying? Now;
        public Single Pulse;

        /// <summary>The place in the Mandelbrot set whose curve has the tone colour of this slice.</summary>
        public Complex Place;

        public void Clear()
        {
            Array.Clear(Words);
            Array.Clear(Levels);
            Array.Clear(Potentials);
            Array.Clear(Tones);
            Pulse = 0.0f;
            Place = Complex.Zero;
        }

        /// <summary>For sounds that are not made from the curve: high harmonics are cut the way a warm loudspeaker does.</summary>
        public void Set(Int32 voice, UInt16 word, Single level)
        {
            Set(voice, word, level, Math.Clamp(Bits.ToHz(word) / 3000.0, 0.01, 0.8));
        }

        public void Set(Int32 voice, UInt16 word, Single level, Double potential)
        {
            Words[voice] = word;
            Levels[voice] = word == 0 ? 0.0f : Math.Clamp(level, 0.0f, 1.0f);
            Potentials[voice] = (Single)potential;
        }
    }

    /// <summary>Ring of recent slices. The audio thread writes ahead of what is heard, the picture reads behind it.</summary>
    public sealed class Timeline
    {
        private const Int32 Capacity = 1 << 10;
        private static readonly StageRow Empty = new StageRow();

        private readonly StageRow[] _rows;
        private Int64 _last;

        public Timeline()
        {
            _rows = new StageRow[Capacity];
            for (Int32 i = 0; i < Capacity; i++)
            {
                _rows[i] = new StageRow();
            }

            _last = -1;
        }

        public Int64 Last
        {
            get { return Volatile.Read(ref _last); }
        }

        public StageRow Begin(Int64 index)
        {
            StageRow row = _rows[index & (Capacity - 1)];
            row.Clear();
            return row;
        }

        public void Publish(Int64 index)
        {
            Volatile.Write(ref _last, index);
        }

        public StageRow At(Int64 index)
        {
            Int64 last = Last;
            if (index < 0 || index > last || index <= last - Capacity + 64)
            {
                return Empty;
            }

            return _rows[index & (Capacity - 1)];
        }
    }

    public interface ISoundSource : IDisposable
    {
        NowPlaying Now { get; }

        VoiceInfo[] Voices { get; }

        Double Position { get; }

        Boolean Ended { get; }

        void Seek(Double seconds);

        /// <summary>Fills one block of 2^6 samples per side.</summary>
        void Render(Single[] left, Single[] right, UInt16 mask);

        void Capture(StageRow row, UInt16 mask);
    }
}

using System;
using System.IO;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Bitwave.Audio
{
    /// <summary>
    /// Plays an audio file by taking it apart and rebuilding it. Every slice of 2^13 samples becomes
    /// tones on a grid of 2^3 Hz, only the 2^k most audible ones are kept, and those are summed back into sound.
    /// </summary>
    public sealed class SongFile : ISoundSource
    {
        public const Int32 MaxToneExponent = 11;

        private const Int32 WindowBits = 13;
        private const Int32 Window = 1 << WindowBits;
        private const Int32 Hop = Window / 4;

        /// <summary>Grid lines that fit in a 16-bit word, so everything below 2^14 Hz.</summary>
        private const Int32 Tones = 1 << MaxToneExponent;
        private const Int32 History = 3;

        private static readonly Int32[] BandStarts = { 512, 256, 128, 64, 32, 16, 8, 2 };
        private static readonly Int32[] BandEnds = { 2000, 512, 256, 128, 64, 32, 16, 8 };

        private static readonly VoiceInfo[] BandVoices =
        {
            new VoiceInfo("", Gel.Blue, 0.42f),
            new VoiceInfo("", Gel.Blue, 0.42f),
            new VoiceInfo("", Gel.White, 0.40f),
            new VoiceInfo("", Gel.White, 0.45f),
            new VoiceInfo("", Gel.Amber, 0.60f),
            new VoiceInfo("", Gel.Amber, 0.65f),
            new VoiceInfo("", Gel.Red, 0.75f),
            new VoiceInfo("", Gel.Red, 0.70f)
        };

        private readonly WaveStream _stream;
        private readonly Fft _fft;
        private readonly Single[] _window;
        private readonly Single[] _inputLeft;
        private readonly Single[] _inputRight;
        private readonly Single[] _outputLeft;
        private readonly Single[] _outputRight;
        private readonly Single[] _real;
        private readonly Single[] _imaginary;
        private readonly Single[] _movedReal;
        private readonly Single[] _movedImaginary;
        private readonly Single[] _power;
        private readonly Single[] _weights;
        private readonly Single[] _sorted;
        private readonly UInt16[][] _words;
        private readonly Single[][] _levels;
        private ISampleProvider _reader;
        private Single[] _readBuffer;
        private Int32 _frame;
        private Int32 _hopPosition;
        private Int32 _emptyHops;
        private Double _start;
        private Int64 _played;
        private Double _loudest;
        private volatile Int32 _toneExponent;

        public SongFile(String path)
        {
            _stream = Path.GetExtension(path).Equals(".wav", StringComparison.OrdinalIgnoreCase)
                ? new WaveFileReader(path)
                : new MediaFoundationReader(path);
            Now = new NowPlaying(Path.GetFileNameWithoutExtension(path), _stream.TotalTime.TotalSeconds);
            _fft = new Fft(WindowBits);
            _window = new Single[Window];
            for (Int32 i = 0; i < Window; i++)
            {
                _window[i] = (Single)(0.5 - 0.5 * Math.Cos(2.0 * Math.PI * i / Window));
            }

            _inputLeft = new Single[Window];
            _inputRight = new Single[Window];
            _outputLeft = new Single[Window];
            _outputRight = new Single[Window];
            _real = new Single[Window];
            _imaginary = new Single[Window];
            _movedReal = new Single[Window];
            _movedImaginary = new Single[Window];
            _power = new Single[Tones];
            _weights = new Single[Tones];
            _sorted = new Single[Tones];
            _words = new UInt16[History][];
            _levels = new Single[History][];
            for (Int32 i = 0; i < History; i++)
            {
                _words[i] = new UInt16[Bits.VoiceRows];
                _levels[i] = new Single[Bits.VoiceRows];
            }

            _readBuffer = Array.Empty<Single>();
            _toneExponent = 8;
            _reader = CreateReader();
            Seek(0.0);
        }

        public NowPlaying Now { get; }

        public VoiceInfo[] Voices
        {
            get { return BandVoices; }
        }

        public Double Position
        {
            get { return Math.Min(_start + (Double)_played / Bits.SampleRate, Now.Duration); }
        }

        public Boolean Ended
        {
            get { return _emptyHops > 4; }
        }

        /// <summary>How many tones each slice keeps, as a power of two.</summary>
        public Int32 ToneExponent
        {
            get { return _toneExponent; }
            set { _toneExponent = Math.Clamp(value, 0, MaxToneExponent); }
        }

        public void Seek(Double seconds)
        {
            _start = Math.Clamp(seconds, 0.0, Math.Max(0.0, Now.Duration - 0.05));
            _stream.CurrentTime = TimeSpan.FromSeconds(_start);
            _reader = CreateReader();
            _played = 0;
            _emptyHops = 0;
            _loudest = 0.0;
            Array.Clear(_inputLeft);
            Array.Clear(_inputRight);
            Array.Clear(_outputLeft);
            Array.Clear(_outputRight);
            for (Int32 i = 0; i < Window / Hop; i++)
            {
                NextFrame(Bits.AllBits);
            }

            _hopPosition = 0;
        }

        public void Render(Single[] left, Single[] right, UInt16 mask)
        {
            if (_hopPosition == Hop)
            {
                NextFrame(mask);
                _hopPosition = 0;
            }

            for (Int32 i = 0; i < Bits.BlockSize; i++)
            {
                left[i] = Limit(_outputLeft[_hopPosition + i]);
                right[i] = Limit(_outputRight[_hopPosition + i]);
            }

            _hopPosition += Bits.BlockSize;
            _played += Bits.BlockSize;
        }

        /// <summary>Leaving tones out can push peaks past full scale, so the top is rounded off instead of clipped.</summary>
        private static Single Limit(Single value)
        {
            const Single Knee = 0.88f;
            Single size = Math.Abs(value);
            return size <= Knee ? value : MathF.CopySign(Knee + (1.0f - Knee) * MathF.Tanh((size - Knee) / (1.0f - Knee)), value);
        }

        public void Capture(StageRow row, UInt16 mask)
        {
            row.Position = Position;
            Int32 slot = (_frame + (_hopPosition <= Hop / 2 ? 0 : 1)) % History;
            Single bass = 0.0f;
            for (Int32 v = 0; v < Bits.VoiceRows; v++)
            {
                UInt16 word = (UInt16)(_words[slot][v] & mask);
                row.Set(v, word, _levels[slot][v]);
                if (v >= 6)
                {
                    bass = Math.Max(bass, row.Levels[v]);
                }
            }

            row.Pulse = bass * bass * 0.7f;
        }

        private ISampleProvider CreateReader()
        {
            ISampleProvider samples = _stream.ToSampleProvider();
            return samples.WaveFormat.SampleRate == Bits.SampleRate
                ? samples
                : new WdlResamplingSampleProvider(samples, Bits.SampleRate);
        }

        private void NextFrame(UInt16 mask)
        {
            ReadHop();
            for (Int32 i = 0; i < Window; i++)
            {
                _real[i] = _inputLeft[i] * _window[i];
                _imaginary[i] = _inputRight[i] * _window[i];
            }

            _fft.Forward(_real, _imaginary);
            Double loudestNow = 0.0;
            _power[0] = 0.0f;
            _weights[0] = 0.0f;
            for (Int32 k = 1; k < Tones; k++)
            {
                Int32 mirror = Window - k;
                Single power = 0.5f * (_real[k] * _real[k] + _imaginary[k] * _imaginary[k]
                    + _real[mirror] * _real[mirror] + _imaginary[mirror] * _imaginary[mirror]);
                _power[k] = power;
                _weights[k] = power * MathF.Sqrt(k);
                loudestNow = Math.Max(loudestNow, _weights[k]);
            }

            Single threshold = 0.0f;
            Int32 keep = 1 << _toneExponent;
            if (keep < Tones)
            {
                Array.Copy(_weights, _sorted, Tones);
                threshold = Largest(_sorted, keep);
            }

            Rebuild(threshold, mask);
            Describe(threshold, loudestNow);
        }

        private void ReadHop()
        {
            Array.Copy(_inputLeft, Hop, _inputLeft, 0, Window - Hop);
            Array.Copy(_inputRight, Hop, _inputRight, 0, Window - Hop);
            Int32 channels = _reader.WaveFormat.Channels;
            Int32 wanted = Hop * channels;
            if (_readBuffer.Length < wanted)
            {
                _readBuffer = new Single[wanted];
            }

            Int32 got = 0;
            while (got < wanted)
            {
                Int32 count = _reader.Read(_readBuffer, got, wanted - got);
                if (count <= 0)
                {
                    break;
                }

                got += count;
            }

            Array.Clear(_readBuffer, got, wanted - got);
            Int32 second = channels > 1 ? 1 : 0;
            for (Int32 i = 0; i < Hop; i++)
            {
                _inputLeft[Window - Hop + i] = _readBuffer[i * channels];
                _inputRight[Window - Hop + i] = _readBuffer[i * channels + second];
            }

            _emptyHops = got == 0 ? _emptyHops + 1 : 0;
        }

        private void Rebuild(Single threshold, UInt16 mask)
        {
            Array.Clear(_movedReal);
            Array.Clear(_movedImaginary);
            for (Int32 k = 1; k < Tones; k++)
            {
                if (_weights[k] < threshold)
                {
                    continue;
                }

                Int32 target = ((k << 5) & mask) >> 5;
                if (target == 0)
                {
                    continue;
                }

                _movedReal[target] += _real[k];
                _movedImaginary[target] += _imaginary[k];
                _movedReal[Window - target] += _real[Window - k];
                _movedImaginary[Window - target] += _imaginary[Window - k];
            }

            _fft.Inverse(_movedReal, _movedImaginary);
            Array.Copy(_outputLeft, Hop, _outputLeft, 0, Window - Hop);
            Array.Copy(_outputRight, Hop, _outputRight, 0, Window - Hop);
            Array.Clear(_outputLeft, Window - Hop, Hop);
            Array.Clear(_outputRight, Window - Hop, Hop);
            Single scale = 1.0f / (1.5f * Window);
            for (Int32 i = 0; i < Window; i++)
            {
                Single gain = _window[i] * scale;
                _outputLeft[i] += _movedReal[i] * gain;
                _outputRight[i] += _movedImaginary[i] * gain;
            }
        }

        /// <summary>Finds the loudest kept tone in each octave and measures its frequency between grid lines.</summary>
        private void Describe(Single threshold, Double loudestNow)
        {
            const Double Quietest = 3.0e1;
            _loudest = Math.Max(Math.Max(loudestNow, _loudest * 0.994), Quietest);
            UInt16[] words = _words[_frame];
            Single[] levels = _levels[_frame];
            for (Int32 v = 0; v < Bits.VoiceRows; v++)
            {
                Int32 best = 0;
                for (Int32 k = BandStarts[v]; k < BandEnds[v]; k++)
                {
                    if (_weights[k] >= threshold && _weights[k] > _weights[best])
                    {
                        best = k;
                    }
                }

                if (best == 0)
                {
                    words[v] = 0;
                    levels[v] = 0.0f;
                    continue;
                }

                Double before = Math.Log(_power[best - 1] + 1e-12);
                Double middle = Math.Log(_power[best] + 1e-12);
                Double after = Math.Log(_power[best + 1] + 1e-12);
                Double curve = before - 2.0 * middle + after;
                Double offset = curve < -1e-9 ? Math.Clamp(0.5 * (before - after) / curve, -0.5, 0.5) : 0.0;
                words[v] = Bits.FromHz((best + offset) * Bits.SampleRate / Window);
                Double decibels = 10.0 * Math.Log10(_weights[best] / _loudest + 1e-12);
                Double level = Math.Clamp((decibels + 34.0) / 34.0, 0.0, 1.0);
                levels[v] = (Single)(level * level);
            }

            _frame = (_frame + 1) % History;
        }

        /// <summary>Returns the value of the count-th largest entry; reorders the array while searching.</summary>
        private static Single Largest(Single[] values, Int32 count)
        {
            Int32 low = 0;
            Int32 high = values.Length - 1;
            Int32 target = count - 1;
            while (low < high)
            {
                Single pivot = values[(low + high) >> 1];
                Int32 i = low;
                Int32 j = high;
                while (i <= j)
                {
                    while (values[i] > pivot)
                    {
                        i++;
                    }

                    while (values[j] < pivot)
                    {
                        j--;
                    }

                    if (i <= j)
                    {
                        (values[i], values[j]) = (values[j], values[i]);
                        i++;
                        j--;
                    }
                }

                if (target <= j)
                {
                    high = j;
                }
                else if (target >= i)
                {
                    low = i;
                }
                else
                {
                    break;
                }
            }

            return values[target];
        }

        public void Dispose()
        {
            _stream.Dispose();
        }
    }
}

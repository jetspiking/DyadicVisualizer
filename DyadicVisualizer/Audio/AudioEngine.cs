using System;
using System.Threading;
using System.Threading.Tasks;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Bitwave.Audio
{
    /// <summary>
    /// Runs the current sound source without ever stopping the stream, and records a row for the picture
    /// every 2^10 samples.
    /// </summary>
    public sealed class AudioEngine : ISampleProvider, IDisposable
    {
        private readonly Lock _gate;
        private readonly Lock _outputGate;
        private readonly Single[] _left;
        private readonly Single[] _right;
        private readonly ToneMeter _meter = new ToneMeter();
        private ISoundSource _source;
        private WasapiOut? _output;
        private Int32 _outputRate;
        private Int64 _outputBase;
        private Int32 _blockUsed;
        private Int64 _rendered;
        private Boolean _playing;
        private Double? _seekTarget;
        private Int32 _skip;
        private Single _fade;
        private Single _volume;
        private Single _smoothVolume;
        private UInt16 _mask;
        private String? _error;
        private volatile Boolean _outputLost;

        public AudioEngine(ISoundSource source)
        {
            _gate = new Lock();
            _outputGate = new Lock();
            _left = new Single[Bits.BlockSize];
            _right = new Single[Bits.BlockSize];
            _source = source;
            _blockUsed = Bits.BlockSize;
            _volume = 0.8f;
            _smoothVolume = 0.8f;
            _mask = Bits.AllBits;
            Timeline = new Timeline();
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(Bits.SampleRate, 2);
        }

        public WaveFormat WaveFormat { get; }

        public Timeline Timeline { get; }

        public String? Error
        {
            get { return Volatile.Read(ref _error); }
        }

        public ISoundSource Source
        {
            get
            {
                lock (_gate)
                {
                    return _source;
                }
            }
        }

        public Boolean IsPlaying
        {
            get
            {
                lock (_gate)
                {
                    return _playing;
                }
            }

            set
            {
                lock (_gate)
                {
                    _playing = value;
                }
            }
        }

        public Single Volume
        {
            get { return Volatile.Read(ref _volume); }
            set { Volatile.Write(ref _volume, Math.Clamp(value, 0.0f, 1.0f)); }
        }

        /// <summary>Bits that are switched on. A switched-off bit is removed from every frequency.</summary>
        public UInt16 Mask
        {
            get { return Volatile.Read(ref _mask); }
            set { Volatile.Write(ref _mask, value); }
        }

        public void SetSource(ISoundSource source, Boolean play)
        {
            ISoundSource old;
            lock (_gate)
            {
                old = _source;
                _source = source;
                _seekTarget = null;
                _skip = 0;
                _fade = 0.0f;
                _playing = play;
            }

            if (!ReferenceEquals(old, source))
            {
                Task.Run(new Action(old.Dispose));
            }
        }

        /// <summary>
        /// Takes effect after a few blocks, when the sound has faded out. Windows decoders only work on the kind of
        /// thread that opened them, so the audio thread does the seeking and never the window.
        /// </summary>
        public void Seek(Double seconds)
        {
            lock (_gate)
            {
                _seekTarget = seconds;
            }
        }

        /// <summary>Goes to a later or an earlier song of the endless music.</summary>
        public void Skip(Int32 songs)
        {
            lock (_gate)
            {
                _skip += songs;
                _seekTarget = null;
            }
        }

        /// <summary>Opens the default speakers, or reopens them after a device change.</summary>
        public void EnsureOutput()
        {
            lock (_outputGate)
            {
                if (_output != null && !_outputLost)
                {
                    return;
                }

                CloseOutput();
                try
                {
                    using MMDeviceEnumerator devices = new MMDeviceEnumerator();
                    MMDevice speaker = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                    _outputRate = speaker.AudioClient.MixFormat.SampleRate;
                    WasapiOut output = new WasapiOut(speaker, AudioClientShareMode.Shared, true, 60);
                    output.PlaybackStopped += new EventHandler<StoppedEventArgs>(OnPlaybackStopped);
                    output.Init(new WdlResamplingSampleProvider(this, _outputRate));
                    _outputBase = Interlocked.Read(ref _rendered);
                    _outputLost = false;
                    _output = output;
                    output.Play();
                    Volatile.Write(ref _error, null);
                }
                catch (Exception ex)
                {
                    CloseOutput();
                    Volatile.Write(ref _error, "No sound output: " + ex.Message);
                }
            }
        }

        /// <summary>The engine sample that is leaving the speakers right now.</summary>
        public Double HeardSample
        {
            get
            {
                lock (_outputGate)
                {
                    if (_output == null || _outputLost)
                    {
                        return Interlocked.Read(ref _rendered);
                    }

                    try
                    {
                        Double frames = (Double)_output.GetPosition() / _output.OutputWaveFormat.BlockAlign;
                        return _outputBase + frames * Bits.SampleRate / _outputRate;
                    }
                    catch (Exception)
                    {
                        _outputLost = true;
                        return Interlocked.Read(ref _rendered);
                    }
                }
            }
        }

        public Int32 Read(Single[] buffer, Int32 offset, Int32 count)
        {
            lock (_gate)
            {
                Int32 end = offset + count;
                for (Int32 i = offset; i + 1 < end; i += 2)
                {
                    if (_blockUsed == Bits.BlockSize)
                    {
                        RenderBlock();
                        _blockUsed = 0;
                    }

                    buffer[i] = _left[_blockUsed];
                    buffer[i + 1] = _right[_blockUsed];
                    _blockUsed++;
                }
            }

            return count;
        }

        private void RenderBlock()
        {
            UInt16 mask = Mask;
            Boolean moving = _seekTarget != null || _skip != 0;
            if (moving && _fade <= 0.0f)
            {
                if (_skip != 0)
                {
                    (_source as EndlessTrack)?.Skip(_skip);
                    _skip = 0;
                }

                if (_seekTarget is Double seconds)
                {
                    _source.Seek(seconds);
                    _seekTarget = null;
                }

                moving = false;
            }

            if (_playing || _fade > 0.0f)
            {
                _source.Render(_left, _right, mask);
                if (_source.Now.Orbits == null)
                {
                    _meter.Add(_left, _right);
                }

                Single target = Math.Clamp(_fade + (_playing && !moving ? 0.125f : -0.125f), 0.0f, 1.0f);
                Single volumeTarget = _smoothVolume + (Volume - _smoothVolume) * 0.08f;
                for (Int32 i = 0; i < Bits.BlockSize; i++)
                {
                    Single t = (Single)i / Bits.BlockSize;
                    Single volume = _smoothVolume + (volumeTarget - _smoothVolume) * t;
                    Single gain = (_fade + (target - _fade) * t) * volume * volume;
                    _left[i] *= gain;
                    _right[i] *= gain;
                }

                _fade = target;
                _smoothVolume = volumeTarget;
                if (_playing && _source.Ended)
                {
                    _playing = false;
                    _fade = 0.0f;
                    _source.Seek(0.0);
                }
            }
            else
            {
                Array.Clear(_left);
                Array.Clear(_right);
            }

            Int64 rendered = Interlocked.Add(ref _rendered, Bits.BlockSize);
            if (rendered % Bits.RowSize == 0)
            {
                Int64 index = rendered / Bits.RowSize;
                StageRow row = Timeline.Begin(index);
                _source.Capture(row, mask);
                if (!_playing)
                {
                    Double position = row.Position;
                    row.Clear();
                    row.Position = position;
                }

                row.Now = _source.Now;
                if (_source.Now.Orbits == null)
                {
                    if (_playing)
                    {
                        _meter.Measure(row);
                    }

                    row.Place = _meter.C;
                }

                Timeline.Publish(index);
            }
        }

        private void OnPlaybackStopped(Object? sender, StoppedEventArgs e)
        {
            _outputLost = true;
        }

        private void CloseOutput()
        {
            WasapiOut? output = _output;
            _output = null;
            if (output == null)
            {
                return;
            }

            try
            {
                output.PlaybackStopped -= new EventHandler<StoppedEventArgs>(OnPlaybackStopped);
                output.Dispose();
            }
            catch (Exception)
            {
                _outputLost = true;
            }
        }

        public void Dispose()
        {
            lock (_outputGate)
            {
                CloseOutput();
            }

            Task.Run(new Action(_source.Dispose)).Wait(1000);
        }
    }
}

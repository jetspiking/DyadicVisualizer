using System;

namespace Bitwave.Audio
{
    /// <summary>A track that can say how loud each of its instruments is, for balancing them.</summary>
    public interface IStemLevels
    {
        String[] StemNames { get; }

        Double StemLevel(Int32 stem);
    }

    /// <summary>The last stage of a built-in track: echo, reverb and a limiter.</summary>
    public sealed class Master
    {
        private const Double ReverbSeconds = 1.7;

        public readonly Single[] ReverbSend = new Single[Bits.BlockSize];
        public readonly Single[] EchoSend = new Single[Bits.BlockSize];

        private readonly Biquad _rumbleLeft = Biquad.HighPass(28.0, 0.7);
        private readonly Biquad _rumbleRight = Biquad.HighPass(28.0, 0.7);
        private readonly Biquad _airLeft = Biquad.Peak(8500.0, 0.6, 5.0);
        private readonly Biquad _airRight = Biquad.Peak(8500.0, 0.6, 5.0);
        private readonly SoftClipper _limitLeft = new SoftClipper();
        private readonly SoftClipper _limitRight = new SoftClipper();
        private readonly Reverb _reverb = new Reverb(ReverbSeconds);
        private readonly Single[] _nothing = new Single[Bits.BlockSize];
        private PingPongEcho _echo = new PingPongEcho(Score.StepSamples * 3, 0.38f);
        private PingPongEcho? _oldEcho;
        private Single _reverbGain = 1.0f;

        /// <summary>How much reverb there is, next to the usual amount.</summary>
        public Single Room { get; set; } = 1.0f;

        /// <summary>How long the reverb lasts. A longer one is made softer, so that it fills the room as much.</summary>
        public void SetReverb(Double seconds)
        {
            _reverb.Seconds = seconds;
            _reverbGain = (Single)Math.Sqrt(ReverbSeconds / seconds);
        }

        /// <summary>From here on the echo repeats after this many samples. What was left of the old echo still dies away.</summary>
        public void SetEcho(Int32 samples, Double feedback)
        {
            _oldEcho = _echo;
            _echo = new PingPongEcho(samples, (Single)feedback);
        }

        public void Begin(Single[] left, Single[] right)
        {
            Array.Clear(left);
            Array.Clear(right);
            Array.Clear(ReverbSend);
            Array.Clear(EchoSend);
        }

        public void Finish(Single[] left, Single[] right)
        {
            for (Int32 i = 0; i < ReverbSend.Length; i++)
            {
                ReverbSend[i] *= Room * _reverbGain;
            }

            _echo.Process(EchoSend, left, right);
            _oldEcho?.Process(_nothing, left, right);
            _reverb.Process(ReverbSend, left, right);
            for (Int32 i = 0; i < left.Length; i++)
            {
                left[i] = (Single)(_limitLeft.Process(_airLeft.Process(_rumbleLeft.Process(left[i])) * 0.78) * 0.97);
                right[i] = (Single)(_limitRight.Process(_airRight.Process(_rumbleRight.Process(right[i])) * 0.78) * 0.97);
            }
        }

        public void Reset()
        {
            _rumbleLeft.Reset();
            _rumbleRight.Reset();
            _airLeft.Reset();
            _airRight.Reset();
            _limitLeft.Reset();
            _limitRight.Reset();
            _reverb.Reset();
            _echo.Reset();
            _oldEcho = null;
        }
    }
}

using System;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Bitwave.Audio;

namespace Bitwave.Visual
{
    /// <summary>The live stage. It draws the slice that is leaving the speakers, not the one being computed.</summary>
    public sealed class StageView : Control
    {
        private const Int32 FrameCount = 4;

        private readonly StageFrame[] _frames;
        private readonly StageRenderer _renderer;
        private readonly Rotors _rotors;
        private readonly BitMotion _motion;
        private readonly OrbitTracker _orbits;
        private Int64 _lastFrame;
        private AudioEngine? _engine;
        private Int32 _nextFrame;
        private Int32 _hoverColumn;
        private Double _clock;
        private Int64 _lastTick;

        public StageView()
        {
            _frames = new StageFrame[FrameCount];
            for (Int32 i = 0; i < FrameCount; i++)
            {
                _frames[i] = new StageFrame();
            }

            _renderer = new StageRenderer();
            _rotors = new Rotors();
            _motion = new BitMotion();
            _orbits = new OrbitTracker();
            _hoverColumn = -1;
            ClipToBounds = true;
        }

        /// <summary>Only for telling that something went wrong.</summary>
        public String Note { get; set; } = "";

        private Int32 ColumnAt(Point point)
        {
            return new StageLayout((Single)Bounds.Width, (Single)Bounds.Height).ColumnAt(point.X, point.Y);
        }

        /// <summary>Song position that is being heard now, in seconds.</summary>
        public Double HeardPosition { get; private set; }

        /// <summary>The song that is being heard now. The sound itself can already be in the next one.</summary>
        public NowPlaying? Heard { get; private set; }

        public void Attach(AudioEngine engine)
        {
            _engine = engine;
            _clock = engine.HeardSample;
            _lastTick = Stopwatch.GetTimestamp();
        }

        public override void Render(DrawingContext context)
        {
            AudioEngine? engine = _engine;
            if (engine == null || Bounds.Width < 1.0 || Bounds.Height < 1.0)
            {
                return;
            }

            Double row = Advance(engine) / Bits.RowSize;
            Int64 whole = (Int64)Math.Floor(row);
            ISoundSource source = engine.Source;
            StageFrame frame = _frames[_nextFrame];
            _nextFrame = (_nextFrame + 1) % FrameCount;
            frame.Width = (Single)Bounds.Width;
            frame.Height = (Single)Bounds.Height;
            frame.Mask = engine.Mask;
            frame.HoverColumn = _hoverColumn;
            frame.Note = Note;
            frame.Fill(engine.Timeline, row, source.Voices);
            _rotors.Advance(engine.Timeline, row);
            _motion.Update(engine.Timeline, whole);
            frame.Read(_rotors, _motion, row);
            HeardPosition = engine.Timeline.At(whole).Position;
            NowPlaying heard = engine.Timeline.At(whole).Now ?? source.Now;
            Heard = heard;
            Double next = engine.Timeline.At(whole + 1).Position;
            Double exact = next > HeardPosition && next < HeardPosition + 0.1 ? HeardPosition + (next - HeardPosition) * (row - whole) : HeardPosition;
            Int64 now = Stopwatch.GetTimestamp();
            frame.Orbit = _orbits.Update(heard.Orbits, frame.Place, exact, Math.Min(0.1, Stopwatch.GetElapsedTime(_lastFrame, now).TotalSeconds));
            _lastFrame = now;
            context.Custom(new StageDraw(new Rect(Bounds.Size), frame, _renderer));
        }

        /// <summary>The device clock moves in jumps, so follow it with a smooth one.</summary>
        private Double Advance(AudioEngine engine)
        {
            Int64 tick = Stopwatch.GetTimestamp();
            Double elapsed = Stopwatch.GetElapsedTime(_lastTick, tick).TotalSeconds;
            _lastTick = tick;
            _clock += elapsed * Bits.SampleRate;
            Double error = engine.HeardSample - _clock;
            _clock += Math.Abs(error) > Bits.SampleRate / 8 ? error : error * Math.Min(1.0, elapsed * 4.0);
            return _clock;
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            _hoverColumn = ColumnAt(e.GetPosition(this));
            Cursor = _hoverColumn >= 0 ? new Cursor(StandardCursorType.Hand) : Cursor.Default;
        }

        protected override void OnPointerExited(PointerEventArgs e)
        {
            base.OnPointerExited(e);
            _hoverColumn = -1;
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            if (_engine == null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                return;
            }

            Int32 column = ColumnAt(e.GetPosition(this));
            if (column >= 0)
            {
                _engine.Mask = (UInt16)(_engine.Mask ^ Bits.ColumnBit(column));
                e.Handled = true;
            }
        }

        private sealed class StageDraw : ICustomDrawOperation
        {
            private readonly StageFrame _frame;
            private readonly StageRenderer _renderer;

            public StageDraw(Rect bounds, StageFrame frame, StageRenderer renderer)
            {
                Bounds = bounds;
                _frame = frame;
                _renderer = renderer;
            }

            public Rect Bounds { get; }

            public Boolean HitTest(Point p)
            {
                return Bounds.Contains(p);
            }

            public Boolean Equals(ICustomDrawOperation? other)
            {
                return false;
            }

            public void Render(ImmediateDrawingContext context)
            {
                ISkiaSharpApiLeaseFeature? feature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
                if (feature == null)
                {
                    return;
                }

                using ISkiaSharpApiLease lease = feature.Lease();
                _renderer.Draw(lease.SkCanvas, _frame);
            }

            public void Dispose()
            {
            }
        }
    }
}

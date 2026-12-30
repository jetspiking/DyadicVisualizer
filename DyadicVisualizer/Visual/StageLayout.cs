using System;
using Bitwave.Audio;

namespace Bitwave.Visual
{
    /// <summary>
    /// Where everything sits for a given window size. From left to right: the map with the place c, the curve that
    /// belongs to c, and the wave that a point on the curve draws. On an upright screen the map is above the other two.
    /// Below them the matrix with the frequencies in binary, standing on the light bars it describes.
    /// </summary>
    public readonly struct StageLayout
    {
        /// <summary>Higher than wide, like a phone.</summary>
        public readonly Boolean Upright;
        public readonly Single Scale;
        public readonly Single Left;
        public readonly Single Step;
        public readonly Single Gap;
        public readonly Single RowsTop;
        public readonly Single RowHeight;
        public readonly Single LabelY;
        public readonly Single LabelSize;
        public readonly Single BarTop;
        public readonly Single BarBase;
        public readonly Single Horizon;
        public readonly Single ResultLeft;
        public readonly Single ResultRight;

        public readonly Single MapX;
        public readonly Single MapY;
        public readonly Single MapSize;

        /// <summary>The map fades out towards the curve, to the right or on an upright screen downwards.</summary>
        public readonly Single MapFadeStart;
        public readonly Single MapFadeEnd;

        public readonly Single CurveX;
        public readonly Single CurveY;
        public readonly Single CurveRadius;
        public readonly Single WaveLeft;

        /// <summary>The lens lies against the circle of the curve. It enlarges what the ring on the map holds.</summary>
        public readonly Single LensRadius;
        public readonly Single RingRadius;
        public readonly Single CaptionY;

        public StageLayout(Single width, Single height)
        {
            Upright = height > width * 1.05f;
            Scale = Upright
                ? Math.Clamp(Math.Min(width / 500.0f, height / 860.0f), 0.6f, 2.6f)
                : Math.Clamp(Math.Min(width / 1280.0f, height / 736.0f), 0.55f, 2.6f);
            Left = (Upright ? 66.0f : 190.0f) * Scale;
            Step = (width - Left - (Upright ? 110.0f * Scale : Left)) / 16.5f;
            Gap = Step * 0.5f;
            ResultLeft = Left + Step * Bits.Count + Gap + (Upright ? 26.0f : 36.0f) * Scale;
            ResultRight = ResultLeft + (Upright ? 72.0f : 88.0f) * Scale;
            RowHeight = 14.5f * Scale;
            BarBase = height - 48.0f * Scale;
            BarTop = BarBase - 84.0f * Scale;
            LabelY = BarTop - 11.0f * Scale;
            LabelSize = Math.Min(16.0f * Scale, Step * 0.72f);
            RowsTop = LabelY - 21.0f * Scale - RowHeight * Bits.VoiceRows;
            Horizon = BarBase - (height - BarBase) * 0.62f;

            CaptionY = RowsTop - 24.0f * Scale;
            Single room = CaptionY - 22.0f * Scale;
            if (Upright)
            {
                Single above = room * 0.52f;
                MapX = width * 0.5f;
                MapY = above * 0.5f;
                MapSize = Math.Min(above, width);
                MapFadeStart = above * 0.86f;
                MapFadeEnd = above * 1.12f;
                CurveRadius = Math.Min((room - above) * 0.48f, width * 0.27f);
                CurveX = CurveRadius * 1.08f + 8.0f * Scale;
                CurveY = (above + room) * 0.5f;
            }
            else
            {
                CurveRadius = Math.Min(room * 0.5f, width * 0.185f);
                CurveX = width * 0.575f;
                CurveY = room * 0.5f;
                MapX = width * 0.195f;
                MapY = CurveY;
                MapSize = Math.Min(room, width * 0.42f);
                MapFadeStart = width * 0.30f;
                MapFadeEnd = width * 0.46f;
            }

            WaveLeft = CurveX + CurveRadius * 1.04f;
            LensRadius = CurveRadius * 0.37f;
            RingRadius = MapSize * (Single)OrbitTracker.RingReach;
        }

        /// <summary>The middle of the lens: on the side of the map, below its middle for 1 and above it for -1.</summary>
        public (Single X, Single Y) LensAt(Single side)
        {
            Single away = CurveRadius + LensRadius + 9.0f * Scale;
            Single most = Upright ? 0.0f : MathF.Min(MathF.Asin(Math.Clamp((CurveY - LensRadius - 4.0f * Scale) / away, 0.0f, 1.0f)), 0.66f);
            Single angle = Upright ? MathF.PI * 2.0f / 3.0f : MathF.PI + most * side;
            (Single sin, Single cos) = MathF.SinCos(angle);
            return (CurveX + away * cos, CurveY - away * sin);
        }

        public Single Right
        {
            get { return Left + Step * Bits.Count + Gap; }
        }

        public Single ColumnX(Int32 column)
        {
            return Left + (column + 0.5f) * Step + (column >= 8 ? Gap : 0.0f);
        }

        /// <summary>The bit under the pointer, or -1.</summary>
        public Int32 ColumnAt(Double x, Double y)
        {
            if (y < RowsTop || y > BarBase + 8.0f * Scale)
            {
                return -1;
            }

            for (Int32 i = 0; i < Bits.Count; i++)
            {
                if (Math.Abs(x - ColumnX(i)) < Step * 0.46)
                {
                    return i;
                }
            }

            return -1;
        }
    }
}

using System;
using DeadSpace.Formats.M3g;

namespace DeadSpace.Animation
{
    /// <summary>Evaluates an M3G keyframe sequence at a time (milliseconds) without allocating.</summary>
    public static class KeyframeSampler
    {
        /// <summary>Writes <c>sequence.ComponentCount</c> values into <paramref name="result"/>.</summary>
        public static void Sample(M3gKeyframeSequence sequence, float time, Span<float> result)
        {
            var times = sequence.Times;
            var count = sequence.KeyframeCount;
            var components = sequence.ComponentCount;
            if (count == 0) return;

            if (sequence.RepeatMode == M3gRepeatMode.Loop && sequence.Duration > 0)
            {
                time %= sequence.Duration;
                if (time < 0) time += sequence.Duration;
            }

            if (count == 1 || time <= times[0])
            {
                Copy(sequence, 0, result);
                return;
            }
            if (time >= times[count - 1])
            {
                Copy(sequence, count - 1, result);
                return;
            }

            // Binary search for the keyframe pair around time.
            int lo = 0, hi = count - 1;
            while (hi - lo > 1)
            {
                var mid = (lo + hi) >> 1;
                if (times[mid] <= time) lo = mid;
                else hi = mid;
            }

            if (sequence.Interpolation == M3gInterpolation.Step)
            {
                Copy(sequence, lo, result);
                return;
            }

            var span = times[hi] - times[lo];
            var s = span > 0 ? (time - times[lo]) / span : 0f;
            var values = sequence.Values;
            var a = lo * components;
            var b = hi * components;

            if (components == 4 && sequence.Interpolation is M3gInterpolation.Slerp or M3gInterpolation.Squad)
            {
                Slerp(values, a, b, s, result);
                return;
            }

            for (var c = 0; c < components; c++)
                result[c] = values[a + c] + (values[b + c] - values[a + c]) * s;
        }

        private static void Copy(M3gKeyframeSequence sequence, int keyframe, Span<float> result)
        {
            var offset = keyframe * sequence.ComponentCount;
            for (var c = 0; c < sequence.ComponentCount; c++) result[c] = sequence.Values[offset + c];
        }

        private static void Slerp(float[] v, int a, int b, float s, Span<float> result)
        {
            float ax = v[a], ay = v[a + 1], az = v[a + 2], aw = v[a + 3];
            float bx = v[b], by = v[b + 1], bz = v[b + 2], bw = v[b + 3];
            var dot = ax * bx + ay * by + az * bz + aw * bw;
            if (dot < 0)
            {
                dot = -dot;
                bx = -bx; by = -by; bz = -bz; bw = -bw;
            }

            float wa, wb;
            if (dot > 0.9995f)
            {
                wa = 1 - s;
                wb = s;
            }
            else
            {
                var theta = MathF.Acos(dot);
                var sin = MathF.Sin(theta);
                wa = MathF.Sin((1 - s) * theta) / sin;
                wb = MathF.Sin(s * theta) / sin;
            }

            result[0] = ax * wa + bx * wb;
            result[1] = ay * wa + by * wb;
            result[2] = az * wa + bz * wb;
            result[3] = aw * wa + bw * wb;
        }
    }
}

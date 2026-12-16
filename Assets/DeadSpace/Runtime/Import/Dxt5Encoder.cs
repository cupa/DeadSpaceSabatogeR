using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace DeadSpace.Import
{
    /// <summary>
    /// DXT5 (BC3) compression of a texture's whole mip chain as Burst jobs on Unity's worker threads, so a texture can
    /// be compressed without holding up the frame (Texture2D.Compress runs on the main thread). Colour blocks take
    /// their endpoints from the block's principal axis and refine them by least squares (the approach of stb_dxt's
    /// high-quality mode), picking each texel's index by its nearest palette colour; alpha blocks use the 8-value
    /// mode between the block's extremes. The output is laid out as Texture2D.LoadRawTextureData expects.
    /// </summary>
    public static class Dxt5Encoder
    {
        public const int BlockBytes = 16;

        /// <summary>Bytes of DXT5 data for a texture of this size and mip count.</summary>
        public static int Size(int width, int height, int mipCount)
        {
            var size = 0;
            for (var mip = 0; mip < mipCount; mip++)
            {
                var (w, h) = MipSize(width, height, mip);
                size += Blocks(w) * Blocks(h) * BlockBytes;
            }
            return size;
        }

        public static (int width, int height) MipSize(int width, int height, int mip) =>
            (Mathf.Max(1, width >> mip), Mathf.Max(1, height >> mip));

        private static int Blocks(int texels) => (texels + 3) / 4;

        /// <summary>
        /// Schedules compression of <paramref name="pixels"/> (every mip's RGBA32 texels one after another, as
        /// GetPixelData gives them) into <paramref name="output"/> (<see cref="Size"/> bytes).
        /// </summary>
        public static JobHandle Schedule(NativeArray<Color32> pixels, int width, int height, int mipCount, NativeArray<byte> output)
        {
            // One job over every block of every mip: per mip, its first block, first texel, width and height.
            var mips = new NativeArray<int4>(mipCount, Allocator.TempJob);
            int pixelOffset = 0, blocks = 0;
            for (var mip = 0; mip < mipCount; mip++)
            {
                var (w, h) = MipSize(width, height, mip);
                mips[mip] = new int4(blocks, pixelOffset, w, h);
                pixelOffset += w * h;
                blocks += Blocks(w) * Blocks(h);
            }
            var handle = new BlockJob { Pixels = pixels, Mips = mips, Output = output }.Schedule(blocks, 64);
            return mips.Dispose(handle);
        }

        [BurstCompile]
        private struct BlockJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<Color32> Pixels;
            [ReadOnly] public NativeArray<int4> Mips;
            [NativeDisableParallelForRestriction] [WriteOnly] public NativeArray<byte> Output;

            public unsafe void Execute(int block)
            {
                var mip = 0;
                while (mip + 1 < Mips.Length && Mips[mip + 1].x <= block) mip++;
                var m = Mips[mip];
                int width = m.z, height = m.w;
                var local = block - m.x;
                var blocksWide = (width + 3) / 4;
                var bx = local % blocksWide * 4;
                var by = local / blocksWide * 4;
                var texels = stackalloc int[64]; // r, g, b, a per texel
                for (var i = 0; i < 16; i++)
                {
                    var x = math.min(bx + (i & 3), width - 1);
                    var y = math.min(by + (i >> 2), height - 1);
                    var c = Pixels[m.y + y * width + x];
                    texels[i * 4] = c.r;
                    texels[i * 4 + 1] = c.g;
                    texels[i * 4 + 2] = c.b;
                    texels[i * 4 + 3] = c.a;
                }
                var output = (byte*)NativeArrayUnsafeUtility.GetUnsafePtr(Output) + block * BlockBytes;
                EncodeAlpha(texels, output);
                EncodeColour(texels, output + 8);
            }
        }

        // ---- alpha: 8-value mode (a0 > a1), 3-bit indices ----

        private static unsafe void EncodeAlpha(int* texels, byte* output)
        {
            int lo = 255, hi = 0;
            for (var i = 0; i < 16; i++)
            {
                var a = texels[i * 4 + 3];
                if (a < lo) lo = a;
                if (a > hi) hi = a;
            }
            output[0] = (byte)hi;
            output[1] = (byte)lo;
            var palette = stackalloc int[8];
            palette[0] = hi;
            palette[1] = lo;
            for (var k = 2; k < 8; k++) palette[k] = ((8 - k) * hi + (k - 1) * lo) / 7;
            ulong bits = 0;
            if (hi != lo)
            {
                for (var i = 0; i < 16; i++)
                {
                    var a = texels[i * 4 + 3];
                    int best = 0, bestError = int.MaxValue;
                    for (var k = 0; k < 8; k++)
                    {
                        var d = a - palette[k];
                        var e = d * d;
                        if (e >= bestError) continue;
                        bestError = e;
                        best = k;
                    }
                    bits |= (ulong)best << (3 * i);
                }
            }
            for (var b = 0; b < 6; b++) output[2 + b] = (byte)(bits >> (8 * b));
        }

        // ---- colour: 4-colour mode (c0 > c1), 2-bit indices ----

        private static unsafe void EncodeColour(int* texels, byte* output)
        {
            // Mean and covariance of the block's colours.
            float mr = 0, mg = 0, mb = 0;
            for (var i = 0; i < 16; i++)
            {
                mr += texels[i * 4];
                mg += texels[i * 4 + 1];
                mb += texels[i * 4 + 2];
            }
            mr /= 16f;
            mg /= 16f;
            mb /= 16f;
            float rr = 0, rg = 0, rb = 0, gg = 0, gb = 0, bb = 0;
            for (var i = 0; i < 16; i++)
            {
                var r = texels[i * 4] - mr;
                var g = texels[i * 4 + 1] - mg;
                var b = texels[i * 4 + 2] - mb;
                rr += r * r;
                rg += r * g;
                rb += r * b;
                gg += g * g;
                gb += g * b;
                bb += b * b;
            }

            // Principal axis by power iteration.
            float vr = 1, vg = 1, vb = 1;
            for (var it = 0; it < 6; it++)
            {
                var nr = vr * rr + vg * rg + vb * rb;
                var ng = vr * rg + vg * gg + vb * gb;
                var nb = vr * rb + vg * gb + vb * bb;
                var len = math.cmax(math.abs(new float3(nr, ng, nb)));
                if (len < 1e-6f) break;
                vr = nr / len;
                vg = ng / len;
                vb = nb / len;
            }

            // The extremes along it.
            float minDot = float.MaxValue, maxDot = float.MinValue;
            int minI = 0, maxI = 0;
            for (var i = 0; i < 16; i++)
            {
                var d = texels[i * 4] * vr + texels[i * 4 + 1] * vg + texels[i * 4 + 2] * vb;
                if (d < minDot) { minDot = d; minI = i; }
                if (d > maxDot) { maxDot = d; maxI = i; }
            }
            var c0 = To565(texels[maxI * 4], texels[maxI * 4 + 1], texels[maxI * 4 + 2]);
            var c1 = To565(texels[minI * 4], texels[minI * 4 + 1], texels[minI * 4 + 2]);

            var indices = stackalloc int[16];
            var error = Indices(texels, c0, c1, indices);
            // Least-squares refinement of the endpoints for the chosen indices, kept when it helps.
            var tryIndices = stackalloc int[16];
            for (var pass = 0; pass < 2 && error > 0; pass++)
            {
                if (!Refine(texels, indices, out var r0, out var r1)) break;
                var e = Indices(texels, r0, r1, tryIndices);
                if (e >= error) break;
                error = e;
                c0 = r0;
                c1 = r1;
                for (var i = 0; i < 16; i++) indices[i] = tryIndices[i];
            }

            // 4-colour mode needs c0 > c1; equal endpoints read as the solid colour (index 0).
            if (c0 < c1)
            {
                (c0, c1) = (c1, c0);
                for (var i = 0; i < 16; i++) indices[i] ^= 1; // 0<->1, 2<->3
            }
            uint bits = 0;
            if (c0 != c1)
                for (var i = 0; i < 16; i++) bits |= (uint)indices[i] << (2 * i);
            output[0] = (byte)c0;
            output[1] = (byte)(c0 >> 8);
            output[2] = (byte)c1;
            output[3] = (byte)(c1 >> 8);
            output[4] = (byte)bits;
            output[5] = (byte)(bits >> 8);
            output[6] = (byte)(bits >> 16);
            output[7] = (byte)(bits >> 24);
        }

        private static int To565(int r, int g, int b) =>
            ((r * 31 + 127) / 255 << 11) | ((g * 63 + 127) / 255 << 5) | ((b * 31 + 127) / 255);

        private static void Expand(int c, out int r, out int g, out int b)
        {
            var r5 = (c >> 11) & 31;
            var g6 = (c >> 5) & 63;
            var b5 = c & 31;
            r = (r5 << 3) | (r5 >> 2);
            g = (g6 << 2) | (g6 >> 4);
            b = (b5 << 3) | (b5 >> 2);
        }

        /// <summary>Each texel's nearest of the four palette colours (as the larger endpoint is c0); total squared error.</summary>
        private static unsafe int Indices(int* texels, int c0, int c1, int* indices)
        {
            // Palette in the order the indices mean once c0 > c1: 0 = c0, 1 = c1, 2 = 2/3 c0, 3 = 1/3 c0.
            var hi = c0 >= c1 ? c0 : c1;
            var lo = c0 >= c1 ? c1 : c0;
            Expand(hi, out var r0, out var g0, out var b0);
            Expand(lo, out var r1, out var g1, out var b1);
            var pr = stackalloc int[4];
            var pg = stackalloc int[4];
            var pb = stackalloc int[4];
            pr[0] = r0; pg[0] = g0; pb[0] = b0;
            pr[1] = r1; pg[1] = g1; pb[1] = b1;
            pr[2] = (2 * r0 + r1) / 3; pg[2] = (2 * g0 + g1) / 3; pb[2] = (2 * b0 + b1) / 3;
            pr[3] = (r0 + 2 * r1) / 3; pg[3] = (g0 + 2 * g1) / 3; pb[3] = (b0 + 2 * b1) / 3;
            var total = 0;
            for (var i = 0; i < 16; i++)
            {
                int best = 0, bestError = int.MaxValue;
                for (var k = 0; k < 4; k++)
                {
                    var dr = texels[i * 4] - pr[k];
                    var dg = texels[i * 4 + 1] - pg[k];
                    var db = texels[i * 4 + 2] - pb[k];
                    var e = dr * dr + dg * dg + db * db;
                    if (e >= bestError) continue;
                    bestError = e;
                    best = k;
                }
                // Stored relative to the endpoints as given (EncodeColour swaps them, and these, if c0 < c1).
                indices[i] = c0 >= c1 ? best : best ^ 1;
                total += bestError;
            }
            return total;
        }

        /// <summary>The endpoints that best fit the texels for their indices (least squares), quantized.</summary>
        private static unsafe bool Refine(int* texels, int* indices, out int c0, out int c1)
        {
            c0 = c1 = 0;
            // Weight of endpoint 0 for each index: 1, 0, 2/3, 1/3.
            float aa = 0, ab = 0, bb = 0;
            float ar = 0, ag = 0, ab_ = 0, br = 0, bg = 0, bbv = 0;
            for (var i = 0; i < 16; i++)
            {
                var w = indices[i] switch { 0 => 1f, 1 => 0f, 2 => 2f / 3f, _ => 1f / 3f };
                var v = 1f - w;
                aa += w * w;
                ab += w * v;
                bb += v * v;
                ar += w * texels[i * 4];
                ag += w * texels[i * 4 + 1];
                ab_ += w * texels[i * 4 + 2];
                br += v * texels[i * 4];
                bg += v * texels[i * 4 + 1];
                bbv += v * texels[i * 4 + 2];
            }
            var det = aa * bb - ab * ab;
            if (math.abs(det) < 1e-6f) return false;
            var inv = 1f / det;
            var r0 = (ar * bb - br * ab) * inv;
            var g0 = (ag * bb - bg * ab) * inv;
            var b0 = (ab_ * bb - bbv * ab) * inv;
            var r1 = (br * aa - ar * ab) * inv;
            var g1 = (bg * aa - ag * ab) * inv;
            var b1 = (bbv * aa - ab_ * ab) * inv;
            c0 = To565(Clamp(r0), Clamp(g0), Clamp(b0));
            c1 = To565(Clamp(r1), Clamp(g1), Clamp(b1));
            return true;
        }

        private static int Clamp(float v) => v < 0f ? 0 : v > 255f ? 255 : (int)(v + 0.5f);
    }
}

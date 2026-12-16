// Upscales one texture for the "Textures" option (TextureLibrary): Catmull-Rom bicubic from the source texels,
// a light unsharp pass against the four texel-spaced neighbours, then clamped to the range of the 2x2 nearest
// source texels so edges come out sharper without ringing or halos. Drawn once per texture with Graphics.Blit.
Shader "Hidden/DeadSpace/Upscale"
{
    Properties
    {
        _MainTex ("Source", 2D) = "white" {}
        _Sharpen ("Sharpen", Range(0, 1)) = 0.35
    }

    SubShader
    {
        Cull Off ZWrite Off ZTest Always

        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment Frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_TexelSize; // 1/w, 1/h, w, h
            float _Sharpen;

            float4 Texel(float2 index)
            {
                return tex2Dlod(_MainTex, float4((index + 0.5) * _MainTex_TexelSize.xy, 0, 0));
            }

            // Catmull-Rom weights for the four texels around a fractional position.
            float4 Weights(float t)
            {
                float t2 = t * t;
                float t3 = t2 * t;
                return float4(
                    -0.5 * t3 + t2 - 0.5 * t,
                    1.5 * t3 - 2.5 * t2 + 1.0,
                    -1.5 * t3 + 2.0 * t2 + 0.5 * t,
                    0.5 * t3 - 0.5 * t2);
            }

            float4 Bicubic(float2 uv)
            {
                float2 p = uv * _MainTex_TexelSize.zw - 0.5;
                float2 i = floor(p);
                float2 f = p - i;
                float4 wx = Weights(f.x);
                float4 wy = Weights(f.y);
                float4 sum = 0;
                [unroll] for (int y = 0; y < 4; y++)
                {
                    float4 row = wx.x * Texel(i + float2(-1, y - 1)) + wx.y * Texel(i + float2(0, y - 1))
                               + wx.z * Texel(i + float2(1, y - 1)) + wx.w * Texel(i + float2(2, y - 1));
                    sum += wy[y] * row;
                }
                return sum;
            }

            float4 Frag(v2f_img input) : SV_Target
            {
                float2 uv = input.uv;
                float2 texel = _MainTex_TexelSize.xy;
                float4 centre = Bicubic(uv);
                float4 around = (Bicubic(uv + float2(texel.x, 0)) + Bicubic(uv - float2(texel.x, 0))
                               + Bicubic(uv + float2(0, texel.y)) + Bicubic(uv - float2(0, texel.y))) * 0.25;
                float4 sharp = centre + _Sharpen * (centre - around);

                // Keep within the 2x2 source texels the point lies between: no overshoot at edges.
                float2 p = floor(uv * _MainTex_TexelSize.zw - 0.5);
                float4 a = Texel(p), b = Texel(p + float2(1, 0)), c = Texel(p + float2(0, 1)), d = Texel(p + float2(1, 1));
                float4 lo = min(min(a, b), min(c, d));
                float4 hi = max(max(a, b), max(c, d));
                return clamp(sharp, lo, hi);
            }
            ENDCG
        }
    }
}

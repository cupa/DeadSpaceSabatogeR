// The pickup card's look: the drawn card with a scanline texture added over it, as the original's card quad
// does with a second texture stage (texture unit 1, FUNC_ADD). The added light only shows where the card is
// drawn: it is scaled by the card's alpha.
Shader "Hidden/DeadSpace/PickupCard"
{
    Properties
    {
        _MainTex ("Card", 2D) = "black" {}
        _Scanlines ("Scanlines", 2D) = "black" {}
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        ZTest Always
        ZWrite Off
        Cull Off

        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            TEXTURE2D(_Scanlines);
            SAMPLER(sampler_Scanlines);
            float4 _Scanlines_ST;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half4 card = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv);
                half3 lines = SAMPLE_TEXTURE2D(_Scanlines, sampler_Scanlines, input.uv * _Scanlines_ST.xy + _Scanlines_ST.zw).rgb;
                return half4(saturate(card.rgb + lines * card.a), card.a);
            }
            ENDHLSL
        }
    }
}

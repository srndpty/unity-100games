Shader "Gate Relay/Portal Window"
{
    Properties
    {
        _PortalColor ("Signal color", Color) = (0.1, 0.6, 1, 1)
        _PortalOpen ("Show link", Float) = 0
        _PortalView ("Linked camera", 2D) = "black" {}
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_PortalView);
            SAMPLER(sampler_PortalView);
            CBUFFER_START(UnityPerMaterial)
                half4 _PortalColor;
                float _PortalOpen;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float4 screen : TEXCOORD0; float2 uv : TEXCOORD1; };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.screen = ComputeScreenPos(output.positionCS);
                output.uv = input.uv;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 fromEdge = min(input.uv, 1 - input.uv);
                float edge = min(fromEdge.x, fromEdge.y * 1.2);
                half3 closed = _PortalColor.rgb * (0.12 + 0.08 * step(0.93, frac(input.uv.y * 32)));
                half3 linked = SAMPLE_TEXTURE2D(_PortalView, sampler_PortalView, input.screen.xy / input.screen.w).rgb;
                half3 fill = lerp(closed, linked, _PortalOpen);
                return half4(lerp(_PortalColor.rgb, fill, smoothstep(0.018, 0.030, edge)), 1);
            }
            ENDHLSL
        }
    }
}

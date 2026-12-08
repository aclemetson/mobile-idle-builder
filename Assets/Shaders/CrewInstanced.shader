Shader "MobileIdleBuilder/CrewInstanced"
{
    // Crew spike (C0): flat colour with a fixed fake light, GPU-instanced for Graphics.RenderMeshInstanced.
    // One material per colour (worker, confused worker, "?" marker, obstacle, ground); no textures, no
    // lighting keywords, so the variant count is one (plus instancing) and nothing gets stripped on Android.
    // Listed in GraphicsSettings m_AlwaysIncludedShaders.
    Properties
    {
        _BaseColor ("Color", Color) = (1, 1, 1, 1)
        _Ambient   ("Ambient", Range(0, 1)) = 0.45
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" "RenderPipeline"="UniversalPipeline" }

        Pass
        {
            Name "CrewUnlit"
            Tags { "LightMode"="UniversalForward" }
            Cull Back
            ZWrite On

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseColor;
                float  _Ambient;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half3  normalWS   : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings vert(Attributes input)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, o);
                o.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                o.normalWS = (half3)TransformObjectToWorldNormal(input.normalOS);
                return o;
            }

            half4 frag(Varyings input) : SV_Target
            {
                half3 l = normalize(half3(0.35h, 0.85h, 0.25h));
                half d = saturate(dot(normalize(input.normalWS), l));
                half lit = (half)_Ambient + (1.0h - (half)_Ambient) * d;
                return half4(_BaseColor.rgb * lit, 1.0h);
            }
            ENDHLSL
        }
    }
}

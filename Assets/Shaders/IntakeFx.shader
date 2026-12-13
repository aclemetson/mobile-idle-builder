Shader "MobileIdleBuilder/IntakeFx"
{
    // Item intake effects (ItemIntakeAnimator): the spark burst and the fading trail of an item going into a building.
    // Additive light in the vertex colour (the item's colour, set per particle / per trail gradient), with a soft
    // falloff so no texture is needed: _Shape 0 = round (particle quads, uv 0..1 both ways), 1 = across only (trail
    // ribbons, uv.y across). Vertex alpha scales the strength, so trails fade along their gradient.
    Properties
    {
        _Intensity ("Intensity", Float) = 1.6
        _Shape     ("Shape (0 round, 1 across)", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent+100" "RenderPipeline"="UniversalPipeline" "IgnoreProjector"="True" }
        Blend One One
        ZWrite Off
        Cull Off

        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _Intensity;
                float _Shape;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                half4  color      : COLOR;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half4  color      : COLOR;
                float2 uv         : TEXCOORD0;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.color = v.color;
                o.uv = v.uv;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float2 p = i.uv * 2.0 - 1.0;
                float d = _Shape > 0.5 ? abs(p.y) : length(p);
                float glow = saturate(1.0 - d);
                glow = glow * glow * (1.0 + 2.0 * glow);   // bright core, soft edge
                half3 col = i.color.rgb * (i.color.a * glow * _Intensity);
                return half4(col, 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}

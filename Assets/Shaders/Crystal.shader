Shader "MobileIdleBuilder/Crystal"
{
    // Chemistry's buildings as growing crystals (Blender mockups scripts/chem_matter/mockup_chem_crystal.py). Unlit maths,
    // no lights or textures. Meshes come from CrystalMeshBuilder; each vertex carries:
    //   colour = linear colour, alpha = the crystal's own phase (below 0: it never moves)
    //   uv0    = distance to each edge of its facet, for the bright edges
    //   uv1    = the crystal's foot, w = how far along the crystal (0..1)
    Properties
    {
        _BaseColor ("Tint (PresenceReceiver writes it on building hosts)", Color) = (1, 1, 1, 1)
        _Charge    ("Charge: light climbing the crystals (craft progress)", Range(0, 1)) = 1
        _Life      ("Life (0 resting, 1 working)", Range(0, 1)) = 1
        _Flash     ("Flash (a finished craft)", Float) = 0
        _Grow      ("Growth: how much shorter an empty crystal is", Range(0, 1)) = 0
        _Wave      ("Wave: crystals rise and sink", Float) = 0
        _Fan       ("Fan: crystals open and close (radians)", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" "RenderPipeline"="UniversalPipeline" "IgnoreProjector"="True" }

        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseColor;
                float _Charge;
                float _Life;
                float _Flash;
                float _Grow;
                float _Wave;
                float _Fan;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 color      : COLOR;
                float4 edges      : TEXCOORD0;
                float4 foot       : TEXCOORD1;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 color      : COLOR;
                float4 edges      : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float4 ws         : TEXCOORD2;   // w = how far along the crystal
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                float3 origin = TransformObjectToWorld(float3(0, 0, 0));
                float  t = _Time.y + frac(dot(floor(origin.xz + 0.5), float2(0.37, 0.73))) * 20.0;   // neighbours out of step
                float  moves = step(0.0, v.color.a) * lerp(0.3, 1.0, _Life);
                float3 d = (v.positionOS.xyz - v.foot.xyz) * (1.0 - _Grow * (1.0 - _Charge) * step(0.0, v.color.a));

                float a = _Fan * moves * sin(t * 1.1) * sign(v.foot.x);
                d.xy = float2(d.x * cos(a) + d.y * sin(a), d.y * cos(a) - d.x * sin(a));
                d.y += _Wave * moves * sin(t * 2.2 + v.color.a * TWO_PI);

                o.ws = float4(TransformObjectToWorld(v.foot.xyz + d), v.foot.w);
                o.positionCS = TransformWorldToHClip(o.ws.xyz);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.color = v.color.rgb;
                o.edges = v.edges;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float3 n = normalize(i.normalWS);
                float3 v = normalize(GetCameraPositionWS() - i.ws.xyz);
                float3 base = i.color * _BaseColor.rgb;

                float wrap  = 0.5 + 0.5 * dot(n, normalize(float3(-0.5, 0.84, -0.2)));
                float inner = saturate(dot(n, normalize(float3(0.6, -0.2, -0.75))));   // light passing through the stone
                float lit   = saturate(wrap * wrap + inner * inner * 0.45);
                float3 col  = base * lerp(float3(0.3, 0.3, 0.55), float3(1.4, 1.37, 1.34), lit);

                // Light climbs the crystal as the craft goes on.
                float along = i.ws.w;
                float front = (along - _Charge) * 9.0;
                col *= lerp(0.65, 1.0, _Life) * (1.0 + 0.3 * _Life * saturate(-front));
                col += base * (1.2 * _Life * exp(-front * front) * step(0.01, _Charge));

                // Bright edges, kept from swallowing crystals that are only a few pixels wide.
                float d = min(min(i.edges.x, i.edges.y), min(i.edges.z, i.edges.w));
                float w = max(fwidth(d), 1e-5);
                float edge = (1.0 - smoothstep(0.004 - w, 0.004 + w, d)) * saturate(0.008 / w);
                col = lerp(col, col + base * 1.3 + 0.05, edge * (0.35 + 0.65 * along));

                // A glint on the facets that catch the camera, and a sheen that passes over now and then.
                float3 h = normalize(v + normalize(float3(-0.75, 0.35, -0.6)));
                float glint = pow(saturate(dot(n, h)), 24.0) * 0.45;
                float sweep = frac(dot(i.ws.xyz, float3(0.3, 0.45, 0.15)) - _Time.y * 0.22) - 0.5;
                glint += exp(-sweep * sweep * 900.0) * 0.35 * saturate(0.3 + n.y);
                col += saturate(glint) * (base * 2.2 + 0.06);   // in its own colour: white turns grey on dark stone
                return half4(col * (1.0 + _Flash * 0.8), 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}

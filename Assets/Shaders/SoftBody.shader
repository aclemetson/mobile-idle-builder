Shader "MobileIdleBuilder/SoftBody"
{
    // Biology's living buildings (Blender mockups scripts/bio_buildings/): wet soft tissue, clear skins and contact shadows.
    // Unlit maths, no lights or textures. Meshes come from BioBodies (baked by scripts/bio_buildings/build_meshes.py), and
    // all soft motion happens here, from what each vertex carries:
    //   colour = sRGB colour, alpha = how open the spot is (0 in a crease)
    //   uv0    = nearest point on the part's centre line, w = how far along the part (0..1)
    //   uv1    = (how much it sways, the part's own phase, how much of _Accent it takes, unused)
    // Biology's items (scripts/bio_items/, BioItemVisuals) use the same shader with a few more motions, all off by default:
    // spin, breathe, a heartbeat, sway weighted per axis, and _Roam: a moving item keeps its own clock (_Seed, per renderer)
    // instead of the building clock, which hashes the tile it stands on and would jump each time it crossed one.
    // scripts/bio_items/motion.py is a numpy copy of vert() for the Blender review: keep the two in step.
    // _Mode: 0 tissue, 1 clear skin, 2 contact shadow. A skin is drawn twice (BioOrganismStructure): depth first, then colour,
    // so only its nearest surface shows.
    Properties
    {
        _BaseColor ("Tint (PresenceReceiver writes it on building hosts)", Color) = (1, 1, 1, 1)
        _Mode      ("Mode", Float) = 0
        _Accent    ("Accent (the field's colour)", Color) = (0.65, 0.91, 0.24, 1)
        _Edge      ("Skin edge", Color) = (1, 1, 1, 1)
        _Clear     ("Skin alpha in the middle", Range(0, 1)) = 0.08
        _Rim       ("Skin alpha at the edge", Range(0, 1)) = 0.85
        _Flash     ("Flash (a finished craft)", Float) = 0
        _Life      ("Life (0 resting, 1 working)", Range(0, 1)) = 1
        _Sway      ("Sway", Float) = 0
        _SwaySpeed ("Sway speed", Float) = 1.4
        _Gulp      ("Gulp: a bulge running from tip to root", Float) = 0
        _Drift     ("Drift: parts float about", Float) = 0
        _Wobble    ("Wobble", Float) = 0
        _Bands     ("Beads sliding along the part", Float) = 0
        _Grow      ("Grown up to here along the part (2 = all)", Float) = 2
        _SwayShape ("Sway per axis (x, up, z)", Vector) = (1, 1, 1, 0)
        _Spin      ("Spin about up (rad/s)", Float) = 0
        _Breathe   ("Breathe: swell and settle", Float) = 0
        _Beat      ("Heartbeat swell", Float) = 0
        _BeatSpeed ("Heartbeats per second", Float) = 1.1
        _RippleScale ("Wobble ripple scale", Float) = 1
        _Roam      ("Moves about: own clock, not the tile's", Float) = 0
        _Seed      ("Clock offset (per renderer)", Float) = 0
        [HideInInspector] _SrcBlend  ("", Float) = 1
        [HideInInspector] _DstBlend  ("", Float) = 0
        [HideInInspector] _ZWrite    ("", Float) = 1
        [HideInInspector] _ColorMask ("", Float) = 15
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" "RenderPipeline"="UniversalPipeline" "IgnoreProjector"="True" }

        Pass
        {
            Blend [_SrcBlend] [_DstBlend]
            ZWrite [_ZWrite]
            ColorMask [_ColorMask]
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseColor;
                float4 _Accent;
                float4 _Edge;
                float _Mode;
                float _Clear;
                float _Rim;
                float _Flash;
                float _Life;
                float _Sway;
                float _SwaySpeed;
                float _Gulp;
                float _Drift;
                float _Wobble;
                float _Bands;
                float _Grow;
                float4 _SwayShape;
                float _Spin;
                float _Breathe;
                float _Beat;
                float _BeatSpeed;
                float _RippleScale;
                float _Roam;
                float _Seed;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                half4  color      : COLOR;
                float4 axis       : TEXCOORD0;
                float4 anim       : TEXCOORD1;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half4  color      : COLOR;
                float3 normalWS   : TEXCOORD0;
                float3 viewWS     : TEXCOORD1;
                float3 band       : TEXCOORD2;   // x: bead strength, y: position in beads, z: accent
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                // Stable per building, so neighbours don't move in step.
                float3 origin = TransformObjectToWorld(float3(0, 0, 0));
                float  t  = _Time.y + (_Roam > 0.5 ? _Seed : frac(dot(floor(origin.xz + 0.5), float2(0.37, 0.73))) * 20.0);
                float3 p  = v.positionOS.xyz;
                float3 c  = v.axis.xyz;
                float3 nOS = v.normalOS;

                float fb = frac(t * _BeatSpeed);
                float swell = 1.0 + _Breathe * sin(t * 2.2)
                            + _Beat * (exp(-(fb - 0.08) * (fb - 0.08) * 600.0) + 0.55 * exp(-(fb - 0.26) * (fb - 0.26) * 600.0));
                p *= swell;
                c *= swell;
                float  s  = v.axis.w;
                float  ph = v.anim.y;
                float  life = lerp(0.35, 1.0, _Life);

                p = lerp(p, c, smoothstep(_Grow - 0.03, _Grow + 0.03, s));

                float beads = s * _Bands - t * 0.9;
                float bead  = _Bands > 0.0 ? pow(0.5 + 0.5 * cos(TWO_PI * beads), 5.0) : 0.0;
                p += (p - c) * bead * 1.1;

                float g = (frac(t * 0.45 + ph * 3.0) * 1.6 - 0.3 - (1.0 - s)) * 9.0;
                p += (p - c) * (exp(-g * g) * _Gulp * _Life * saturate(v.anim.x * 8.0));

                p += (_Drift * life) * float3(sin(t * 0.61 + ph * 17.0), sin(t * 0.47 + ph * 29.0), sin(t * 0.53 + ph * 41.0));
                float a = t * _SwaySpeed + ph * TWO_PI - s * 1.8;
                p += (v.anim.x * _Sway * life) * float3(sin(a), 0.4 * sin(a * 1.31 + 1.0), cos(a * 0.87 + ph * 9.0)) * _SwayShape.xyz;
                float3 r = p * _RippleScale;
                p += nOS * (_Wobble * life * (sin(r.x * 9.0 + t * 1.3) + sin(r.y * 8.0 - t * 1.1) + sin(r.z * 10.0 + t * 0.9)) * 0.333);

                float sa, ca;
                sincos(t * _Spin, sa, ca);
                p   = float3(p.x * ca + p.z * sa, p.y, -p.x * sa + p.z * ca);
                nOS = float3(nOS.x * ca + nOS.z * sa, nOS.y, -nOS.x * sa + nOS.z * ca);

                float3 ws = TransformObjectToWorld(p);
                o.positionCS = TransformWorldToHClip(ws);
                o.normalWS = TransformObjectToWorldNormal(nOS);
                o.viewWS = GetCameraPositionWS() - ws;
                o.color = v.color;
                o.band = float3(bead, beads, v.anim.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                if (_Mode > 1.5) return half4(0.0, 0.012, 0.016, i.color.a * 0.8);

                const float3 L = normalize(float3(-0.5, 0.84, -0.2));
                float3 n = normalize(i.normalWS);
                float3 v = normalize(i.viewWS);
                float3 h = normalize(L + v);
                float  f = 1.0 - saturate(dot(n, v));
                float  nh = saturate(dot(n, h));

                if (_Mode > 0.5)
                {
                    float rim  = pow(f, 1.7);
                    float spec = pow(nh, 130.0) * 0.85;
                    float bounce = pow(saturate(dot(n, normalize(float3(0.55, 0.1, -0.75)))), 10.0) * 0.18;
                    float3 skin = lerp(_BaseColor.rgb, _Edge.rgb, rim) * (1.25 + _Flash * 0.5);
                    return half4(lerp(skin, 1.0, spec), saturate(lerp(_Clear, _Rim, rim) + spec + bounce + _Flash * 0.12));
                }

                float3 base = SRGBToLinear(i.color.rgb);
                base = lerp(base, _Accent.rgb * 1.15, i.band.z);
                float k = frac(floor(i.band.y + 0.5) / 3.0);
                float3 letter = k < 0.2 ? float3(1.0, 0.74, 0.13) : k < 0.5 ? float3(1.0, 0.16, 0.38) : float3(0.45, 1.0, 0.5);
                base = lerp(base, letter, saturate(i.band.x * 1.5)) * _BaseColor.rgb;

                float wrap = saturate(0.5 + 0.5 * dot(n, L));
                float lit  = saturate(pow(wrap, 1.3) * (0.25 + 0.75 * i.color.a));
                float3 col = lerp(base * float3(0.16, 0.2, 0.38), base * float3(1.75, 1.62, 1.46), lit);
                col = lerp(col, float3(0.17, 0.89, 0.79) * _BaseColor.rgb, f * f * f * i.color.a * 0.4);
                col = lerp(col, 1.0, pow(nh, 70.0) * 0.5);
                col += _Accent.rgb * (i.band.z * 0.4);   // the field's colour glows
                return half4(col * (1.0 + _Flash * 0.45), 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}

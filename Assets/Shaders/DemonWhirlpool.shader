Shader "MobileIdleBuilder/DemonWhirlpool"
{
    // Maxwell's Demon as a whirlpool (EntropySinkStructure). The mesh is a static revolved basin: a foam lip at
    // the rim and a funnel that drops steeply into a dark eye. Polar coordinates come from the object-space
    // position (rim = _Rim), so the mesh needs no UVs.
    //
    // Flow model (shared with the CPU embers, keep in step with EntropySinkStructure):
    //   angular speed  w(r) = _Spin / r      (r normalised, 1 = rim)
    //   inward drift   r(s) = exp(-_Sink * s)
    //   so a parcel that enters the rim at angle a0 follows  phi = a0 + (_Spin/_Sink) * (1/r - 1).
    // Water texture: streaky noise in streamline coordinates (psi = phi - (_Spin/_Sink)/r across the flow,
    // -ln(r)/_Sink - time along it), so foam streaks spiral and sink into the eye.
    //
    // Heat: each burn is an injection _InjN = (rim angle, start flow-time, strength, 0). Its warm dye is the
    // parcel set that entered the rim near that angle: it travels the same spiral, shears into an arc, widens
    // and mixes into the streaks, and fades over a few seconds. _Heat (0..1) is an overall warm glow for a busy
    // demon. _BaseColor is the cool foam tint (PresenceReceiver writes it, so hover/power tints show on the foam).
    Properties
    {
        _BaseColor ("Foam Colour (cool)", Color) = (0.78, 0.92, 1.0, 1)
        _DeepColor ("Deep Water", Color) = (0.015, 0.04, 0.10, 1)
        _MidColor  ("Mid Water", Color) = (0.08, 0.27, 0.52, 1)
        _WarmColor ("Warm Dye", Color) = (1.0, 0.36, 0.06, 1)
        _HotColor  ("Hot Dye Crest", Color) = (1.0, 0.82, 0.38, 1)
        _Rim       ("Rim Radius (object units)", Float) = 0.44
        _Spin      ("Spin", Float) = 0.9
        _Sink      ("Sink Rate", Float) = 0.45
        _FlowTime  ("Flow Time", Float) = 0
        _Heat      ("Heat", Range(0, 1)) = 0
        _EyeFlash  ("Eye Flash", Range(0, 1)) = 0
        _Inj0 ("Injection 0", Vector) = (0, -100, 0, 0)
        _Inj1 ("Injection 1", Vector) = (0, -100, 0, 0)
        _Inj2 ("Injection 2", Vector) = (0, -100, 0, 0)
        _Inj3 ("Injection 3", Vector) = (0, -100, 0, 0)
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" "RenderPipeline"="UniversalPipeline" }
        Cull Off
        ZWrite On

        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseColor;
                float4 _DeepColor;
                float4 _MidColor;
                float4 _WarmColor;
                float4 _HotColor;
                float  _Rim;
                float  _Spin;
                float  _Sink;
                float  _FlowTime;
                float  _Heat;
                float  _EyeFlash;
                float4 _Inj0;
                float4 _Inj1;
                float4 _Inj2;
                float4 _Inj3;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings   { float4 positionCS : SV_POSITION; float3 posOS : TEXCOORD0; };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.posOS = v.positionOS.xyz;
                return o;
            }

            float hash13(float3 p3)
            {
                p3 = frac(p3 * 0.1031);
                p3 += dot(p3, p3.zyx + 31.32);
                return frac((p3.x + p3.y) * p3.z);
            }

            float vnoise(float3 p)
            {
                float3 i = floor(p);
                float3 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(lerp(hash13(i), hash13(i + float3(1, 0, 0)), f.x),
                                 lerp(hash13(i + float3(0, 1, 0)), hash13(i + float3(1, 1, 0)), f.x), f.y),
                            lerp(lerp(hash13(i + float3(0, 0, 1)), hash13(i + float3(1, 0, 1)), f.x),
                                 lerp(hash13(i + float3(0, 1, 1)), hash13(i + float3(1, 1, 1)), f.x), f.y), f.z);
            }

            float wrapPi(float x) { return x - TWO_PI * round(x / TWO_PI); }

            // Warm dye left by one injection (see header).
            float dye(float4 inj, float r, float phi, float wobble)
            {
                float a = _FlowTime - inj.y;
                if (a < 0.0 || inj.z <= 0.0 || a > 7.0) return 0.0;

                float r0    = r * exp(_Sink * a);                 // where this parcel entered
                float inner = 1.0 - (0.16 + 0.22 * a);            // the blob thickens as it mixes
                float band  = smoothstep(inner - 0.12, inner, r0) * smoothstep(1.06, 0.98, r0);

                float d = wrapPi(phi - inj.x - (_Spin / _Sink) * (1.0 - exp(-_Sink * a)) / max(r, 0.04));
                d += (wobble - 0.5) * 1.1 * saturate(a);
                float w = 0.22 + 0.32 * a;
                float arc = exp(-d * d / (w * w));

                return arc * band * inj.z * exp(-a / 2.4) * smoothstep(0.03, 0.14, r);
            }

            float4 frag(Varyings i) : SV_Target
            {
                float2 xz  = i.posOS.xz / _Rim;
                float  r   = length(xz);
                float  phi = atan2(xz.y, xz.x);
                float  t   = _FlowTime;
                float  rc  = max(r, 0.035);

                // streamline coordinates
                float psi   = phi - (_Spin / _Sink) / rc;
                float along = -log(rc) / _Sink - t;
                float3 sp   = float3(cos(psi) * 3.6, sin(psi) * 3.6, along * 0.9);
                float n1 = vnoise(sp);
                float n2 = vnoise(sp * float3(2.1, 2.1, 1.6) + 7.3);
                float n3 = vnoise(sp * float3(4.3, 4.3, 3.1) + 2.9);
                float detail = smoothstep(0.06, 0.24, r);                 // streaks blur out near the eye (no moire)
                float n  = lerp(0.45, n1 * 0.52 + n2 * 0.3 + n3 * 0.18, detail);

                float crest = smoothstep(0.56, 0.82, n);                 // foam streaks
                float eye   = smoothstep(0.07, 0.48, r);                 // light dies into the eye
                float lip   = smoothstep(0.93, 1.0, r);                  // churning rim and outer slope

                float3 water = lerp(_DeepColor.rgb, _MidColor.rgb, smoothstep(0.25, 0.75, n) * (0.35 + 0.65 * r));
                float3 col   = water * eye + _BaseColor.rgb * crest * (0.35 + 0.75 * r) * eye;

                // the rim: white water breaking outward
                float spray = vnoise(float3(cos(phi) * 11.0, sin(phi) * 11.0, t * 1.9 + r * 22.0));
                spray = spray * 0.7 + 0.3 * vnoise(float3(cos(phi) * 27.0, sin(phi) * 27.0, t * 3.1 + r * 40.0));
                float breaking = smoothstep(0.35, 0.8, spray);
                float3 rimWater = lerp(_MidColor.rgb * 0.8, _BaseColor.rgb * 1.1, breaking);
                col = lerp(col, rimWater, lip * (0.35 + 0.65 * breaking));
                col *= lerp(1.0, 0.18, smoothstep(1.0, 1.1, r));        // outer slope darkens toward the ground

                // heat
                float wob  = vnoise(sp * 0.7 + 3.1);
                float heat = saturate(dye(_Inj0, r, phi, wob) + dye(_Inj1, r, phi, wob)
                                    + dye(_Inj2, r, phi, wob) + dye(_Inj3, r, phi, wob));
                heat = saturate(heat * (0.55 + 0.9 * n));                // mixes into the streaks
                float3 warm = lerp(_WarmColor.rgb, _HotColor.rgb, crest) * (0.75 + 1.1 * crest);
                col = lerp(col, warm, heat);
                col += _WarmColor.rgb * heat * crest * 0.6;              // bright crests glow (bloom)

                // a busy demon runs warm overall
                col = lerp(col, col * float3(1.25, 0.8, 0.6) + _WarmColor.rgb * 0.08 * eye, _Heat * 0.45);

                // a particle vanishing into the eye
                float core = exp(-r * r / 0.012);
                col += _HotColor.rgb * core * _EyeFlash * 2.2;

                return float4(col, 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}

Shader "MobileIdleBuilder/EnergyGlow"
{
    // The Physics "energy construct" look (2026-11-29; Blender mockups scripts/physics_energy/): belt particles,
    // atoms and buildings drawn as light: soft ribbons and glowing cards, additive, no solid surfaces.
    // Meshes come from EnergyMeshBuilder. Two kinds of geometry share one vertex layout:
    //   ribbon : position = a centreline point, normal = the path tangent; the vertex is pushed sideways by
    //            uv0.x * uv0.z across the camera (side = tangent x view), so a ribbon never shows edge-on from
    //            any camera orbit. uv0.y = distance along the path (0..1) for flow pulses.
    //   card   : position = the glow's centre; the vertex is pushed by uv0.xy * uv0.z in view space, so every
    //            orb faces the camera.
    //   flat   : a card lying in the object's XZ plane (a glow on the ground), uv0.w = 2
    //   uv0 = (across or corner.x, along or corner.y, half width / half size, kind 0 ribbon / 1 card / 2 flat)
    //   uv1 = (flow speed in cycles/s, flow waves along the path, flow phase, brightness)
    //   colour = linear RGB with alpha as a strength multiplier
    // Material-level motion (shared by every vertex of a renderer): spin about local Y, whole-object jitter,
    // breathing, flicker and a production pulse. Per-item variety comes from the object's world position (a
    // phase hash), so pooled belt items need no per-instance setup and stay SRP-batchable.
    Properties
    {
        _BaseColor   ("Tint (multiplies vertex colour; PresenceReceiver writes it on building hosts)", Color) = (1, 1, 1, 1)
        _Intensity   ("Intensity", Float) = 1.6
        _SpinSpeed   ("Spin Speed (rad/s, about local Y)", Float) = 0
        _JitterAmp   ("Jitter Amplitude", Float) = 0
        _JitterFreq  ("Jitter Frequency", Float) = 20
        _Breathe     ("Breathe Amount", Range(0, 1)) = 0
        _BreatheFreq ("Breathe Frequency (Hz)", Float) = 0.8
        _FlickerPeriod ("Flicker Period (s, 0 = steady)", Float) = 0
        _FlickerOpen ("Flicker Lit Fraction", Range(0.05, 1)) = 0.3
        _Pulse       ("Pulse (production flare)", Float) = 0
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
            #pragma target 3.0

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseColor;
                float _Intensity;
                float _SpinSpeed;
                float _JitterAmp;
                float _JitterFreq;
                float _Breathe;
                float _BreatheFreq;
                float _FlickerPeriod;
                float _FlickerOpen;
                float _Pulse;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 color      : COLOR;
                float4 uv0        : TEXCOORD0;
                float4 uv1        : TEXCOORD1;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float4 color      : COLOR;
                float4 uv0        : TEXCOORD0;
                float4 uv1        : TEXCOORD1;
                float  time       : TEXCOORD2;   // seconds + a per-item offset
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                float3 origin = TransformObjectToWorld(float3(0, 0, 0));
                // Stable per item: the position moves smoothly with a belt item, so this offset never jumps.
                float  phase  = dot(origin.xz, float2(2.17, 3.41));
                float  t      = _Time.y;

                float3 p   = v.positionOS.xyz;
                float3 tan = v.normalOS;
                // Only spinning parts take the per-item start angle; static meshes keep their orientation.
                float  a   = abs(_SpinSpeed) > 1e-4 ? _SpinSpeed * t + phase : 0.0;
                float  s = sin(a), c = cos(a);
                p.xz   = float2(c * p.x - s * p.z, s * p.x + c * p.z);
                tan.xz = float2(c * tan.x - s * tan.z, s * tan.x + c * tan.z);
                p += _JitterAmp * float3(sin(t * _JitterFreq + 1.3 + phase), sin(t * _JitterFreq * 1.37 + 2.1 + phase),
                                         sin(t * _JitterFreq * 0.83 + 4.2 + phase));

                float  scale = length(float3(UNITY_MATRIX_M[0].x, UNITY_MATRIX_M[1].x, UNITY_MATRIX_M[2].x));
                if (v.uv0.w > 1.5) p.xz += v.uv0.xy * v.uv0.z;   // flat glow on the object's ground plane
                float3 posWS = TransformObjectToWorld(p);
                if (v.uv0.w > 1.5)
                {
                    o.positionCS = TransformWorldToHClip(posWS);
                }
                else if (v.uv0.w > 0.5)
                {
                    float3 posVS = TransformWorldToView(posWS);
                    posVS.xy += v.uv0.xy * v.uv0.z * scale;
                    o.positionCS = TransformWViewToHClip(posVS);
                }
                else
                {
                    float3 tanWS  = TransformObjectToWorldDir(tan);
                    float3 toCam  = GetCameraPositionWS() - posWS;
                    float3 side   = cross(tanWS, toCam);
                    float  len    = length(side);
                    side = len > 1e-5 ? side / len : float3(1, 0, 0);
                    posWS += side * (v.uv0.x * v.uv0.z * scale);
                    o.positionCS = TransformWorldToHClip(posWS);
                }

                o.color = v.color;
                o.uv0 = v.uv0;
                o.uv1 = v.uv1;
                o.time = t + frac(phase * 0.159) * 10.0;   // offsets flow, breathing and flicker per item
                return o;
            }

            float4 frag(Varyings i) : SV_Target
            {
                float prof;
                if (i.uv0.w > 1.5)
                {
                    float r2 = dot(i.uv0.xy, i.uv0.xy);
                    prof = exp(-r2 * 2.5) * saturate((1.0 - r2) * 2.0);
                }
                else if (i.uv0.w > 0.5)
                {
                    float r2 = dot(i.uv0.xy, i.uv0.xy);
                    prof = (exp(-r2 * 9.0) + 0.3 * exp(-r2 * 3.0)) * saturate((1.0 - r2) * 2.5);
                }
                else
                {
                    float x = i.uv0.x;
                    prof = exp(-x * x * 3.2) * saturate((1.0 - abs(x)) * 4.0);
                }

                float flow = 1.0;
                if (abs(i.uv1.x) > 1e-4)
                {
                    float f = 0.5 + 0.5 * cos(TWO_PI * (i.uv0.y * i.uv1.y - i.time * i.uv1.x + i.uv1.z));
                    flow = 0.35 + 1.3 * f * f * f;
                }

                float breathe = 1.0 + _Breathe * sin(i.time * _BreatheFreq * TWO_PI);
                float flicker = 1.0;
                if (_FlickerPeriod > 0.0)
                    flicker = step(frac(i.time / _FlickerPeriod), _FlickerOpen);

                float3 col = i.color.rgb * _BaseColor.rgb * (i.color.a * prof * flow * i.uv1.w * _Intensity * breathe * flicker * (1.0 + _Pulse));
                return float4(col, 0.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}

Shader "MobileIdleBuilder/FieldEnergy"
{
    // "Flowing energy" resource-field concepts (FieldVisualStyle 1-5). The mesh is static and shared
    // (FieldEnergyMeshBuilder); everything that moves is here, driven by two values FieldWireMesh
    // writes each frame:
    //   _FlowTime : idle clock in seconds (sped up briefly by a pop, so motion surges then settles)
    //   _Pulse    : pop envelope 0..1, decaying after the field yields a particle; _PulseAge = seconds since
    // One loop of the idle motion is 3 s (L = _FlowTime / 3); per-element phases wrap with frac().
    // Premultiplied blend: glow adds light (alpha out 0), the vortex eye darkens (occlusion -> alpha out).
    Properties
    {
        _BaseColor ("Field Color", Color) = (1, 0.42, 0.21, 1)
        _Style     ("Style (1-5)", Float) = 1
        _FlowTime  ("Flow Time", Float) = 0
        _Pulse     ("Pop Pulse", Float) = 0
        _PulseAge  ("Pop Age", Float) = 10
        _Emission  ("Emission", Float) = 1.6
    }

    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" "RenderPipeline"="UniversalPipeline" "IgnoreProjector"="True" }

        Blend One OneMinusSrcAlpha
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
                float  _Style;
                float  _FlowTime;
                float  _Pulse;
                float  _PulseAge;
                float  _Emission;
            CBUFFER_END

            #define TAU 6.28318530718

            // kinds (FieldEnergyMeshBuilder.Kind*)
            #define K_RIBBON   0
            #define K_PARTICLE 1
            #define K_CRACK    2
            #define K_SURFACE  3
            #define K_DARK     4
            #define K_FLOOR    5
            #define K_RISER    6
            #define K_SPRAY    7
            #define K_LATTICE  8
            #define K_BEAD     9

            struct Attributes
            {
                float4 positionOS : POSITION;
                float4 color      : COLOR;      // heat, alpha, occlusion, brightness
                float4 uv0        : TEXCOORD0;  // t, seed, kind, index
                float4 uv1        : TEXCOORD1;  // kind params
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float4 shade       : TEXCOORD0;  // heat, alpha, occlusion, brightness
                float3 surf        : TEXCOORD1;  // xz for the Voronoi web, isSurface flag
            };

            float S01(float x) { x = saturate(x); return x * x * (3.0 - 2.0 * x); }
            float Env(float t, float fi, float fo) { return S01(t / fi) * S01((1.0 - t) / fo); }
            float2 Rot(float2 p, float a) { float c = cos(a), s = sin(a); return float2(p.x * c - p.y * s, p.x * s + p.y * c); }

            // Flow lattice swirl: rotation grows toward the centre, breathes inward, and snaps tighter on a pop.
            float LatticeTwist(float r, float L)
            {
                float core = exp(-r * r / 0.09);
                return 1.6 * core * (1.0 + 0.3 * sin(TAU * L - r * 9.0)) + _Pulse * 1.6 * exp(-r * r / 0.12);
            }

            Varyings vert (Attributes IN)
            {
                Varyings OUT;
                float3 p     = IN.positionOS.xyz;
                float  t     = IN.uv0.x;
                float  seed  = IN.uv0.y;
                int    kind  = (int)round(IN.uv0.z);
                float  idx   = IN.uv0.w;
                float4 prm   = IN.uv1;
                int    style = (int)round(_Style);
                float  heat  = IN.color.r;
                float  alpha = IN.color.g;
                float  L     = _FlowTime / 3.0;           // loops
                float  pulse = _Pulse;
                float  ph    = frac(L + seed);
                float3 cardOffset = float3(p.x, p.y, 0.0);  // particles: POSITION is the corner offset
                bool   isCard = (kind == K_PARTICLE || kind == K_BEAD);
                float  isSurface = 0.0;

                if (style == 1)   // ---------------- A Vortex
                {
                    float spin = -TAU * L / 5.0;          // one arm spacing per loop
                    if (kind == K_RIBBON)
                    {
                        float rp = 0.75 + 0.25 * sin(TAU * 2.0 * L + t * 12.0 + idx);   // brightness runs inward
                        if (prm.x > 0.5) rp = Env(ph, 0.2, 0.3);                       // loose streaks fade in/out
                        p.xz  = Rot(p.xz, spin) * (1.0 + 0.12 * pulse);
                        p.y  -= 0.04 * pulse * (1.0 - t);
                        alpha *= rp * (1.0 + 0.8 * pulse);
                        heat   = heat * rp + 0.5 * pulse;
                    }
                    else if (kind == K_PARTICLE)
                    {
                        float ang = prm.x - 0.8 * ph + spin;
                        float r   = prm.y + 0.18 * ph + 0.3 * pulse;
                        p = float3(r * cos(ang), prm.z + 0.12 * ph + 0.1 * pulse, r * sin(ang)) + cardOffset;
                        alpha *= max(Env(ph, 0.15, 0.5), pulse);
                    }
                }
                else if (style == 2)   // ---------------- B Fountain
                {
                    if (kind == K_RIBBON)
                    {
                        float band = 0.5 + 0.5 * sin(t * 10.0 - TAU * 2.0 * L + seed * TAU);   // bands scroll up
                        band = lerp(band, 1.0, pulse);
                        float wob = 0.012 * sin(t * 9.0 + idx + TAU * L);
                        float rr = length(p.xz);
                        p.xz *= (rr + wob) / max(rr, 1e-4);
                        p.y   = 0.02 + (p.y - 0.02) * (1.0 + 1.2 * pulse);
                        alpha *= (0.45 + 0.55 * band) * (1.0 + pulse);
                        heat   = heat * band + 0.4 * pulse;
                    }
                    else if (kind == K_CRACK)
                    {
                        float surge = 0.5 + 0.5 * sin(TAU * 2.0 * L - t * 7.0 + seed * TAU);  // pulses run outward
                        surge = lerp(surge, 1.0, pulse);
                        p.xz *= 1.0 + 0.12 * pulse;
                        alpha *= 0.35 + 0.65 * surge;
                        heat   = heat * surge + 0.1 + 0.3 * pulse;
                    }
                    else if (kind == K_PARTICLE)
                    {
                        float reach = prm.y * (1.0 + pulse);
                        float lift  = prm.z * (1.0 + 2.0 * pulse);
                        float r = 0.1 + reach * ph;
                        p = float3(r * cos(prm.x), 0.03 + 0.5 * ph * (1.0 - ph) * lift, r * sin(prm.x)) + cardOffset;
                        alpha *= Env(ph, 0.1, 0.25);
                    }
                    else if (kind == K_FLOOR)
                    {
                        alpha *= (0.85 + 0.15 * sin(TAU * 2.0 * L)) * (1.0 + 1.5 * pulse);
                    }
                }
                else if (style == 3)   // ---------------- C Updraft
                {
                    if (kind == K_RISER)
                    {
                        float rph = frac(L * prm.x + seed);
                        p.y += prm.y * rph * (1.0 + pulse);
                        p.x += prm.z * rph * 0.5;
                        alpha *= Env(rph, 0.15, 0.45) * (1.0 + pulse);
                        heat  += 0.3 * pulse;
                    }
                    else if (kind == K_PARTICLE)
                    {
                        p = float3(prm.x + 0.05 * sin(TAU * ph + idx), 0.05 + 0.95 * ph + 0.2 * pulse, prm.y) + cardOffset;
                        alpha *= max(Env(ph, 0.1, 0.4), 0.8 * pulse);
                    }
                    else if (kind == K_FLOOR)
                    {
                        alpha *= (0.85 + 0.15 * sin(TAU * L)) * (1.0 + 2.0 * pulse);
                    }
                }
                else if (style == 4)   // ---------------- D Crackle sea
                {
                    if (kind == K_SURFACE)
                    {
                        float w = (sin(p.x * 9.0 + 1.0 + TAU * L) * cos(p.z * 7.0 - 0.5 + TAU * L)
                                 + 0.6 * sin((p.x + p.z) * 13.0 - TAU * 2.0 * L)) / 1.6;
                        float r = length(p.xz);
                        float ring = pulse * cos(r * 16.0 - _PulseAge * 10.0) * S01(1.0 - r * 1.6);  // pop: ring wave
                        p.y  = 0.06 + 0.035 * w + 0.08 * ring;
                        heat = max(0.0, w) * 0.8 + 0.5 * pulse + max(0.0, ring) * 0.6;
                        alpha *= 1.0 + 0.6 * pulse;
                        isSurface = 1.0;
                    }
                    else if (kind == K_SPRAY)
                    {
                        float3 basePt = prm.xyz;
                        float grow = (0.3 + 0.7 * ph) * (1.0 + 1.5 * pulse);
                        p = basePt + (p - basePt) * grow;
                        alpha *= max(Env(ph, 0.1, 0.6), pulse);
                    }
                }
                else if (style == 5)   // ---------------- E Flow lattice
                {
                    if (kind == K_LATTICE)
                    {
                        float r  = length(p.xz);
                        float tw = LatticeTwist(r, L);
                        p.xz = Rot(p.xz, tw);
                        p.y  = 0.03 + 0.05 * min(tw, 2.0) / 1.6;
                        heat = 0.7 * min(tw, 2.0) / 1.6 + 0.3 * pulse;
                        alpha *= 1.0 + 0.5 * pulse;
                    }
                    else if (kind == K_BEAD)
                    {
                        float r  = 0.45 * (1.0 - ph) + 0.04;
                        float2 xz = float2(r * cos(prm.x), r * sin(prm.x));
                        float tw = LatticeTwist(r, L);
                        xz = Rot(xz, tw);
                        p = float3(xz.x, 0.06 + 0.05 * min(tw, 2.0) / 1.6, xz.y) + cardOffset;
                        alpha *= Env(ph, 0.15, 0.3);
                    }
                }

                if (isCard && style != 1 && style != 2 && style != 3 && style != 5)
                    alpha = 0.0;   // a card with no placement rule stays hidden

                OUT.positionHCS = TransformObjectToHClip(p);
                OUT.shade = float4(saturate(heat), saturate(alpha), IN.color.b, IN.color.a);
                OUT.surf  = float3(p.x, p.z, isSurface);
                return OUT;
            }

            float2 Hash2(float2 p)
            {
                return frac(sin(float2(dot(p, float2(127.1, 311.7)), dot(p, float2(269.5, 183.3)))) * 43758.5453);
            }

            // Distance to the nearest Voronoi cell edge (two-pass, after Inigo Quilez). Cell points
            // orbit slowly with the flow clock so the web shifts; whole loops keep it seamless.
            float VoronoiEdge(float2 x, float L)
            {
                float2 n = floor(x), f = frac(x);
                float2 mg = 0, mr = 0;
                float md = 8.0;
                [unroll] for (int j = -1; j <= 1; j++)
                [unroll] for (int i = -1; i <= 1; i++)
                {
                    float2 g = float2(i, j);
                    float2 o = Hash2(n + g);
                    o = 0.5 + 0.45 * sin(TAU * L + TAU * o);
                    float2 r = g + o - f;
                    float d = dot(r, r);
                    if (d < md) { md = d; mr = r; mg = g; }
                }
                md = 8.0;
                [unroll] for (int j2 = -2; j2 <= 2; j2++)
                [unroll] for (int i2 = -2; i2 <= 2; i2++)
                {
                    float2 g = mg + float2(i2, j2);
                    float2 o = Hash2(n + g);
                    o = 0.5 + 0.45 * sin(TAU * L + TAU * o);
                    float2 r = g + o - f;
                    float2 dr = r - mr;
                    if (dot(dr, dr) > 0.00001)
                        md = min(md, dot(0.5 * (mr + r), normalize(dr)));
                }
                return md;
            }

            half4 frag (Varyings IN) : SV_Target
            {
                float heat  = IN.shade.x;
                float alpha = IN.shade.y;
                if (IN.surf.z > 0.5)
                {
                    float e = VoronoiEdge(IN.surf.xy * 7.0, _FlowTime / 3.0);
                    float web = lerp(1.0, 0.12, saturate(e / (0.06 + 0.04 * _Pulse)));
                    alpha *= web;
                }
                float3 col = lerp(_BaseColor.rgb, float3(1, 1, 1), heat);
                float3 rgb = col * alpha * _Emission * IN.shade.w;
                return half4(rgb, alpha * IN.shade.z);
            }
            ENDHLSL
        }
    }

    Fallback Off
}

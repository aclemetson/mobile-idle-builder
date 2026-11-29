Shader "MobileIdleBuilder/ChemSky"
{
    // Procedural skybox for the Chemistry world (WorldTheme.backdrop = "chemistry"): a primordial-Earth storm.
    // The grid floats over a churning cloud sea lit amber by a low sun; lightning flickers inside the clouds
    // (a few hashed cells flash on their own 4-14 s periods, with a double flicker); magma glows through the
    // rare gaps; amber haze above the horizon. The clouds live on a plane far below, so the camera's usual
    // downward view sees the sea. Everything comes from the view direction, so the sky sits at infinity
    // (panning leaves it still). _SkyTime is written each frame by SpaceBackdrop (seconds).
    // Chosen 2026-11-29 over the "deep solution" (now BioSky.shader) and "molecular nebula" concepts.
    Properties
    {
        _SkyTime  ("Sky Time (s)", Float) = 0
        _Exposure ("Exposure", Float) = 1.2
    }

    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" "RenderPipeline"="UniversalPipeline" }
        Cull Off
        ZWrite Off

        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _SkyTime;
                float _Exposure;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings   { float4 positionCS : SV_POSITION; float3 dir : TEXCOORD0; };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.dir = v.positionOS.xyz;
                return o;
            }

            // ---------------------------------------------------------------- hashing / noise (as SpaceSky)
            float hash13(float3 p3)
            {
                p3 = frac(p3 * 0.1031);
                p3 += dot(p3, p3.zyx + 31.32);
                return frac((p3.x + p3.y) * p3.z);
            }

            float3 hash33(float3 p3)
            {
                p3 = frac(p3 * float3(0.1031, 0.1030, 0.0973));
                p3 += dot(p3, p3.yxz + 33.33);
                return frac((p3.xxy + p3.yxx) * p3.zyx);
            }

            float vnoise(float3 p)
            {
                float3 i = floor(p);
                float3 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = hash13(i);
                float b = hash13(i + float3(1, 0, 0));
                float c = hash13(i + float3(0, 1, 0));
                float d = hash13(i + float3(1, 1, 0));
                float e = hash13(i + float3(0, 0, 1));
                float g = hash13(i + float3(1, 0, 1));
                float h = hash13(i + float3(0, 1, 1));
                float k = hash13(i + float3(1, 1, 1));
                return lerp(lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y),
                            lerp(lerp(e, g, f.x), lerp(h, k, f.x), f.y), f.z);
            }

            float fbm3(float3 p)
            {
                float s = 0.5 * vnoise(p);
                p = p * 2.03 + float3(1.7, 9.2, 3.1);
                s += 0.25 * vnoise(p);
                p = p * 2.01 + float3(5.3, 1.3, 7.7);
                s += 0.125 * vnoise(p);
                return s / 0.875;
            }

            float fbm2(float3 p)
            {
                return (0.5 * vnoise(p) + 0.25 * vnoise(p * 2.03 + 4.1)) / 0.75;
            }

            // ---------------------------------------------------------------- primordial storm
            float3 storm(float3 d, float t, float pix)
            {
                float up = saturate(d.y);
                float3 hazeHigh = float3(0.025, 0.035, 0.05);
                float3 hazeLow  = float3(0.11, 0.055, 0.03);
                float3 col = lerp(hazeLow, hazeHigh, pow(up, 0.55));
                // faint high streaks of cirrus
                col += float3(0.10, 0.06, 0.03) * smoothstep(0.55, 0.8, fbm2(float3(d.xz / max(d.y, 0.1) * 0.8, t * 0.01))) * up;

                // cloud sea on a plane far below
                float dn = -d.y;
                float2 p = d.xz / max(dn, 0.04) * 4.2 + float2(t * 0.05, t * 0.018);
                float2 w = float2(fbm2(float3(p * 0.55, t * 0.035)), fbm2(float3(p * 0.55 + 5.2, t * 0.035 + 2.0)));
                float3 cp = float3(p * 0.8 + w * 0.6, t * 0.025);
                float dens   = fbm3(cp);
                float detail = fbm3(cp * 3.1 + 7.0);
                float body   = dens + 0.18 * detail;
                float cloud  = smoothstep(0.38, 0.60, body);
                // light from a low amber sun: brighter where density falls off toward it
                float lee    = fbm3(cp + float3(0.12, 0.05, 0.0)) + 0.18 * detail;
                float rim    = saturate((body - lee) * 9.0 + 0.35);
                float3 shadowC = float3(0.012, 0.032, 0.042);
                float3 litC    = float3(0.40, 0.22, 0.09);
                float3 cc = lerp(shadowC, litC, rim * smoothstep(0.40, 0.85, body));

                // magma glow showing through the rare gaps
                float lavaN = vnoise(float3(p * 0.3, 1.7));
                float vol = pow(lavaN, 6.0) * 6.0 * (0.8 + 0.2 * sin(t * 0.5 + lavaN * 9.0));
                float3 lava = float3(1.0, 0.30, 0.04) * vol;
                float3 sea = lerp(lava + shadowC * 0.6, cc, cloud);

                // in-cloud lightning: some cells flash now and then, with a double flicker
                float2 lp = p * 0.45;
                float2 ci = floor(lp);
                float lit = 0;
                for (int y = -1; y <= 1; y++)
                for (int x = -1; x <= 1; x++)
                {
                    float2 c = ci + float2(x, y);
                    float3 h = hash33(float3(c, 4.2));
                    float period = 4.0 + 10.0 * h.z;
                    float ph = frac(t / period + h.x);
                    float on = smoothstep(0.0, 0.003, ph) * smoothstep(0.03, 0.012, ph);
                    on *= 0.55 + 0.45 * step(0.5, frac(ph * 70.0));
                    float2 pos = c + 0.2 + 0.6 * h.xy;
                    float dist = length(lp - pos);
                    lit += on * step(h.y, 0.6) * (exp(-dist * dist / 0.04) + 0.3 * exp(-dist * dist / 0.4));
                }
                sea += float3(0.70, 0.80, 1.0) * lit * (0.35 + 1.2 * cloud) * 2.4;

                // the plane fades into horizon haze
                float near = smoothstep(0.02, 0.35, dn);
                return lerp(col, lerp(hazeLow * 1.2, sea, near), smoothstep(-0.02, 0.04, dn));
            }

            // ---------------------------------------------------------------- fragment
            float4 frag(Varyings i) : SV_Target
            {
                float3 d = normalize(i.dir);
                float pix = length(fwidth(d));
                float3 col = storm(d, _SkyTime, pix);
                col = 1.0 - exp(-col * _Exposure);   // soft tonemap keeps highlights from clipping
                return float4(col, 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}

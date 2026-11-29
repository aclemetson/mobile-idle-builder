Shader "MobileIdleBuilder/BioSky"
{
    // Procedural skybox concept saved for the Biology world (2026-11-29, not wired yet): looking down through
    // deep water. Light shafts sway from above, iterated-sine caustic threads ripple on the far floor,
    // suspended motes drift and bubbles rise and wobble past. To use it, add a "biology" entry to
    // SpaceBackdrop's backdrop table, put this shader in Always Included Shaders and set the world's
    // theme.backdrop. _SkyTime is written each frame by SpaceBackdrop (seconds).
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

            // Sparse soft dots, one at most per lattice cell (the SpaceSky star rule, cut down).
            float dotLayer(float3 d, float N, float prob, float size, float pix, float t)
            {
                float3 p  = d * N;
                float3 c  = floor(p);
                float3 h  = hash33(c);
                float3 sp = normalize(c + 0.2 + 0.6 * hash33(c + 19.19)) * N;
                float3 l  = sp - c;
                float edge = min(min(min(l.x, l.y), l.z), min(min(1.0 - l.x, 1.0 - l.y), 1.0 - l.z));
                float sigma = max(size, pix * N);
                float dist = length(p - sp);
                float win = saturate(1.0 - dist / max(edge, 1e-4));
                float tw = 0.6 + 0.4 * sin(t * (0.7 + 1.6 * h.z) + h.y * 30.0);
                return exp(-dist * dist / (sigma * sigma)) * win * win * step(h.x, prob) * step(sigma * 3.0, edge)
                     * (0.3 + h.y) * tw * min(1.0, size / sigma);
            }

            // ---------------------------------------------------------------- deep solution
            // The well-known iterated-sine water caustic: thin bright wavy threads.
            float caustic(float2 uv, float t)
            {
                float2 p = uv * 6.2831 - 250.0;
                float2 i = p;
                float c = 1.0;
                const float inten = 0.005;
                [unroll] for (int n = 0; n < 4; n++)
                {
                    float tt = t * (1.0 - 3.5 / (n + 1.0));
                    i = p + float2(cos(tt - i.x) + sin(tt + i.y), sin(tt - i.y) + cos(tt + i.x));
                    c += 1.0 / length(float2(p.x / (sin(i.x + tt) / inten), p.y / (cos(i.y + tt) / inten)));
                }
                c /= 4.0;
                c = 1.17 - pow(c, 1.4);
                return pow(abs(c), 8.0);
            }

            float bubbleLayer(float3 d, float N, float speed, float pix, float t)
            {
                float3 p = d * N;
                p.y -= t * speed;                         // the lattice slides down, so bubbles rise
                p.x += sin(p.y * 0.7 + t * 0.6) * 0.15;   // and wobble
                float3 c = floor(p);
                float3 h = hash33(c + 3.7);
                float3 ctr = c + 0.3 + 0.4 * hash33(c + 11.1);
                float dist = length(p - ctr);
                float r = 0.08 + 0.14 * h.y;
                float w = max(0.025, pix * N * 1.2);
                float ring = exp(-pow((dist - r) / w, 2.0));
                float glint = exp(-length(p - ctr - float3(-0.35, 0.35, 0.0) * r) / (w * 0.8)) * 0.6;
                return (ring + glint) * step(h.x, 0.30) * step(dist, 0.5);
            }

            float3 solution(float3 d, float t, float pix)
            {
                float y = d.y;
                float3 deep = float3(0.004, 0.022, 0.035);
                float3 mid  = float3(0.015, 0.090, 0.110);
                float3 top  = float3(0.120, 0.460, 0.480);
                float3 col = y < 0.0 ? lerp(mid, deep, saturate(-y * 1.25)) : lerp(mid, top, pow(saturate(y), 0.7));

                // light shafts, sampled around the vertical axis (no seam)
                float2 ring = d.xz / max(length(d.xz), 1e-3);
                float sh = vnoise(float3(ring * 5.0, t * 0.07)) * 0.6 + vnoise(float3(ring * 11.0 + 3.0, t * 0.11)) * 0.4;
                sh = pow(saturate(sh * 1.3 - 0.25), 3.0);
                col += float3(0.25, 0.70, 0.66) * sh * (0.05 + 0.25 * saturate(y + 0.7)) * smoothstep(-1.0, -0.2, y + 0.3);

                // caustics on the far floor
                float dn = -y;
                float2 fp = d.xz / max(dn, 0.05) * 1.2;
                float caust = caustic(fp, t * 0.5);
                float floorFade = smoothstep(0.15, 0.6, dn) * exp(-1.2 / max(dn, 0.05));
                col += float3(0.20, 0.62, 0.58) * caust * floorFade * 0.5;

                // suspended motes and rising bubbles
                col += float3(0.35, 0.75, 0.70) * dotLayer(d, 60.0, 0.35, 0.05, pix, t) * 0.25;
                col += float3(0.55, 0.95, 0.90) * bubbleLayer(d, 14.0, 0.35, pix, t) * 0.55;
                col += float3(0.50, 0.90, 0.85) * bubbleLayer(d, 32.0, 0.55, pix, t + 17.0) * 0.30;
                return col;
            }

            // ---------------------------------------------------------------- fragment
            float4 frag(Varyings i) : SV_Target
            {
                float3 d = normalize(i.dir);
                float pix = length(fwidth(d));
                float3 col = solution(d, _SkyTime, pix);
                col = 1.0 - exp(-col * _Exposure);   // soft tonemap keeps highlights from clipping
                return float4(col, 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}

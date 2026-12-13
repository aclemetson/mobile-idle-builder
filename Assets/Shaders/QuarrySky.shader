Shader "MobileIdleBuilder/QuarrySky"
{
    // Procedural backdrop for the Engineering (crew) world (WorldTheme.backdrop = "quarry"): a red iron-ore pit floor
    // under the map, ringed by drawn hills and mountains under a blue sky (owner pick 2026-12-10: the "red iron pit"
    // floor, with a drawn landscape instead of 3D quarry walls).
    //
    // The floor (red earth, pebbles, truck ruts, a ring of water between the grid and the land) shows through the
    // see-through tiles. Around it stand four painted layers, each a "curtain" on a rounded-rectangle ring at its
    // own distance from the grid (_PitCenter/_PitHalf, globals set by SpaceBackdrop.SetPit from GridRenderer):
    // rust hills, dry tan hills, blue-violet mountains with snow, and a pale far range. Each pixel traces a ray from
    // the real camera (_WorldSpaceCameraPos) to the nearest layer it passes under, so the layers keep their parallax
    // while panning. Layers are drawn flat: a lit and a shadow side by ridge slope, an ink line on the ridge, mist
    // at the foot, and aerial blue with distance. Ridge heights are sums of whole-number waves around the ring, so
    // they join up seamlessly. _SkyTime is written each frame by SpaceBackdrop (seconds).
    Properties
    {
        _SkyTime  ("Sky Time (s)", Float) = 0
        _Exposure ("Exposure", Float) = 1.15
        _FloorY   ("Floor height", Float) = -0.04
        _Corner   ("Ring corner radius", Float) = 6
        _Moat     ("Water ring width", Float) = 2.5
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
                float _FloorY;
                float _Corner;
                float _Moat;
            CBUFFER_END

            // Set globally from the grid (SpaceBackdrop.SetPit): xz centre and xz half extents of the floor.
            float4 _PitCenter;
            float4 _PitHalf;

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings   { float4 positionCS : SV_POSITION; float3 dir : TEXCOORD0; };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.dir = v.positionOS.xyz;
                return o;
            }

            // ---------------------------------------------------------------- hashing / noise (as ChemSky)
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

            // ---------------------------------------------------------------- palette
            static const float3 SkyTop   = float3(0.16, 0.42, 0.86);
            static const float3 SkyLow   = float3(0.66, 0.82, 0.96);
            static const float3 SunDir   = float3(0.42, 0.55, -0.72);   // normalized where used
            static const float3 FloorC   = float3(0.50, 0.26, 0.14);
            static const float3 WaterC   = float3(0.06, 0.40, 0.42);

            // ---------------------------------------------------------------- geometry
            // Signed distance from the floor's edge in xz (negative on the floor, positive out in the land).
            float ringQ(float2 xz)
            {
                float2 p = xz - _PitCenter.xy;
                float  r = _Corner;
                float2 w = abs(p) - max(_PitHalf.xy - r, 0.01);
                return length(max(w, 0.0)) + min(max(w.x, w.y), 0.0) - r;
            }

            float tri(float x) { return abs(frac(x) - 0.5) * 2.0; }   // 1 at whole numbers, 0 halfway

            // Ridge height of layer i at angle a (radians around the grid). Whole-number frequencies so it wraps.
            float ridge(int i, float a)
            {
                float u = a / 6.2831853;
                if (i == 0)   // rust hills: soft and rolling
                    return 5.0 + 2.0 * sin(a * 3.0 + 1.0) + 1.2 * sin(a * 7.0 + 2.3) + 0.6 * sin(a * 13.0 + 0.4);
                if (i == 1)   // dry tan hills: broader, a few knolls
                    return 13.0 + 4.0 * sin(a * 4.0 + 4.1) + 2.2 * sin(a * 9.0 + 0.7) + 1.0 * sin(a * 17.0 + 5.0);
                if (i == 2)   // mountains: peaked
                    return 22.0 + 30.0 * pow(1.0 - tri(u * 5.0 + 0.13), 1.6) + 14.0 * pow(1.0 - tri(u * 11.0 + 0.41), 2.0)
                                + 5.0 * pow(1.0 - tri(u * 23.0 + 0.77), 2.0);
                // far range: tall, soft, pale
                return 40.0 + 36.0 * pow(1.0 - tri(u * 4.0 + 0.62), 1.3) + 16.0 * pow(1.0 - tri(u * 9.0 + 0.2), 1.8);
            }

            float ringDist(int i) { return i == 0 ? 7.0 : i == 1 ? 26.0 : i == 2 ? 90.0 : 200.0; }

            float3 layerBase(int i)
            {
                return i == 0 ? float3(0.66, 0.30, 0.14)
                     : i == 1 ? float3(0.70, 0.54, 0.34)
                     : i == 2 ? float3(0.40, 0.40, 0.62)
                     :          float3(0.60, 0.68, 0.86);
            }

            // Ray parameter where the ray (xz part) first reaches ring distance D, or -1. The rounded-box distance
            // is convex along a line, so once the ray is outside it only grows: bisect between the start and far out.
            float ringHit(float3 ro, float3 d, float D)
            {
                float dl = length(d.xz);
                if (dl < 1e-4) return -1.0;
                float q0 = ringQ(ro.xz);
                if (q0 >= D) return 0.0;
                float sa = 0.0;
                float sb = (D - q0 + 2.0 * length(_PitHalf.xy)) / dl;
                [unroll] for (int b = 0; b < 14; b++)
                {
                    float sm = 0.5 * (sa + sb);
                    if (ringQ(ro.xz + d.xz * sm) < D) sa = sm; else sb = sm;
                }
                return sb;
            }

            // ---------------------------------------------------------------- sky
            float3 sky(float3 d, float t)
            {
                float3 sun = normalize(SunDir);
                float up = saturate(d.y);
                float3 col = lerp(SkyLow, SkyTop, pow(up, 0.5));
                float sd = saturate(dot(d, sun));
                col += float3(1.0, 0.95, 0.8) * (smoothstep(0.9993, 0.9996, sd) * 1.5 + pow(sd, 24.0) * 0.18);
                // drawn clouds: flat shapes with a hard edge and a soft blue underside
                float2 cp = d.xz / max(d.y + 0.25, 0.08) * 0.55 + float2(t * 0.006, t * 0.002);
                float n  = fbm3(float3(cp, 2.0));
                float nb = fbm3(float3(cp + float2(0.0, 0.06), 2.0));
                float cloud = smoothstep(0.585, 0.60, n) * smoothstep(-0.02, 0.12, d.y);
                float3 cc = lerp(float3(0.80, 0.86, 0.96), float3(1.0, 1.0, 1.0), smoothstep(0.60, 0.68, nb));
                return lerp(col, cc, cloud);
            }

            // ---------------------------------------------------------------- the floor
            float3 floorShade(float3 p, float q, float s, float3 d, float t)
            {
                float2 rel = p.xz - _PitCenter.xy;
                float2 rp = float2(rel.x * 0.866 - rel.y * 0.5, rel.x * 0.5 + rel.y * 0.866);
                float near = saturate(1.0 - s / 28.0);
                float fb = fbm3(float3(rp * 0.09, 4.0));
                float fm = lerp(0.5, fbm3(float3(rp * 0.55, 8.0)), saturate(1.0 - s / 50.0));
                float3 col = FloorC * (0.70 + 0.55 * fb + 0.35 * (fm - 0.5));
                // pebbles
                float2 pc = floor(rp * 1.7);
                float3 ph = float3(hash13(float3(pc, 1.0)), hash13(float3(pc, 2.0)), hash13(float3(pc, 3.0)));
                float2 pd = frac(rp * 1.7) - (0.25 + 0.5 * ph.xy);
                float stone = (1.0 - smoothstep(0.10, 0.17, length(pd))) * step(0.45, ph.z) * near;
                col *= 1.0 + stone * (ph.z > 0.75 ? 0.35 : -0.35);
                // two tyre ruts side by side, wandering across the floor
                float wob = (fbm3(float3(rel * 0.03, 1.0)) - 0.5) * 9.0;
                float lane = frac((rel.y + wob) / 11.0) * 11.0;
                float rut = (1.0 - smoothstep(0.25, 0.45, abs(lane - 4.0))) + (1.0 - smoothstep(0.25, 0.45, abs(lane - 5.8)));
                float tread = 0.75 + 0.25 * step(0.5, frac(rel.x * 3.0));
                col *= 1.0 - 0.22 * rut * tread * smoothstep(0.3, 0.6, vnoise(float3(rel * 0.05, 2.0)));

                float3 sun = normalize(SunDir);
                float3 lit = col * (0.30 + 1.0 * saturate(sun.y));

                // the ring of water between the grid and the land
                if (q > -_Moat)
                {
                    float ripple = fbm3(float3(rel * 0.8, t * 0.25));
                    float fres = pow(1.0 - saturate(-d.y), 3.0);
                    float3 r = reflect(d, normalize(float3((ripple - 0.5) * 0.25, 1.0, 0.0)));
                    float glint = pow(saturate(dot(r, sun)), 180.0) * 2.5;
                    float edge = smoothstep(-_Moat, -_Moat + 0.6, q);
                    lit = lerp(lit, WaterC * (0.7 + 0.5 * ripple) + lerp(SkyLow, SkyTop, 0.5) * fres * 0.5 + glint, edge);
                }
                return lit;
            }

            // ---------------------------------------------------------------- a drawn layer
            float3 layerShade(int i, float a, float y, float s, float t)
            {
                float h  = ridge(i, a);
                float dr = h - y;                               // depth below the ridge line
                float da = 0.004;
                float slope = ridge(i, a + da) - ridge(i, a - da);
                // the sun comes from one side of the ring: faces turned toward it are the lit side
                float3 sun = normalize(SunDir);
                float side = sin(a - atan2(sun.z, sun.x));
                bool litSide = slope * side < 0.0;

                float3 base = layerBase(i);
                // mountains split hard into a lit and a shadow face at each peak; hills shade smoothly with slope
                float3 col = i >= 2 ? base * (litSide ? 1.18 : 0.78)
                                    : base * (1.0 + 0.22 * clamp(-slope * side * (i == 0 ? 6.0 : 4.0), -1.0, 1.0));
                // flat bands toward the ridge (lighter near the top, as a painter would)
                col *= lerp(1.08, 0.92, smoothstep(0.0, h * 0.6, dr));
                // snow on the mountains' high peaks
                if (i == 2)
                {
                    float snowLine = 38.0 + 4.0 * sin(a * 31.0);
                    col = lerp(col, litSide ? float3(0.96, 0.97, 1.0) : float3(0.74, 0.78, 0.92), step(snowLine, y) * step(0.0, dr));
                }
                // scattered scrub bushes on the hills: one jittered dot per cell, few cells filled
                if (i <= 1)
                {
                    float2 g = float2(a * (i == 0 ? 70.0 : 120.0), y * (i == 0 ? 0.9 : 1.4));
                    float2 cell = floor(g);
                    float3 hs = float3(hash13(float3(cell, 3.0 + i)), hash13(float3(cell, 5.0 + i)), hash13(float3(cell, 7.0 + i)));
                    float2 f = frac(g) - (0.25 + 0.5 * hs.xy);
                    float bush = step(0.86, hs.z) * (1.0 - smoothstep(0.12, 0.2, length(f))) * step(1.0, dr);
                    col = lerp(col, float3(0.30, 0.26, 0.14), bush * 0.6);
                }
                // ink line along the ridge, a constant width on screen
                float ink = 1.0 - smoothstep(0.0012 * s, 0.0024 * s, dr);
                col = lerp(col, base * 0.45, ink * 0.75);
                // mist gathers at each layer's foot; aerial blue with distance
                col = lerp(col, SkyLow, (1.0 - smoothstep(0.0, h * 0.45, y)) * 0.35 * (i > 0 ? 1.0 : 0.6));
                col = lerp(col, SkyLow, saturate(s / 520.0) * 0.75);
                return col;
            }

            // ---------------------------------------------------------------- fragment
            float4 frag(Varyings i) : SV_Target
            {
                float3 d  = normalize(i.dir);
                float3 ro = _WorldSpaceCameraPos;
                float  t  = _SkyTime;

                float sFloor = d.y < -1e-4 ? (_FloorY - ro.y) / d.y : 1e9;
                float3 col = float3(0, 0, 0);
                bool done = false;

                // the floor inside the first ring
                if (sFloor < 1e8)
                {
                    float3 pf = ro + d * sFloor;
                    float qf = ringQ(pf.xz);
                    if (qf < ringDist(0)) { col = floorShade(pf, qf, sFloor, d, t); done = true; }
                }

                // the drawn layers, nearest first
                [unroll] for (int k = 0; k < 4; k++)
                {
                    if (done) break;
                    float D = ringDist(k);
                    float s = ringHit(ro, d, D);
                    if (s < 0.0) continue;
                    if (s > sFloor)
                    {
                        // the ray reached the ground between this layer and the one before: land of that layer
                        float3 base = layerBase(max(k - 1, 0));
                        col = lerp(base * 0.85, SkyLow, saturate(sFloor / 520.0) * 0.75);
                        done = true;
                        break;
                    }
                    float3 p = ro + d * s;
                    float2 rel = p.xz - _PitCenter.xy;
                    float a = atan2(rel.y, rel.x);
                    float y = p.y - _FloorY;
                    if (y < ridge(k, a)) { col = layerShade(k, a, y, s, t); done = true; }
                }

                if (!done) col = sky(d, t);

                col = 1.0 - exp(-col * _Exposure);   // soft tonemap keeps highlights from clipping
                return float4(col, 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}

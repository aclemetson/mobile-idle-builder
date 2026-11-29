Shader "MobileIdleBuilder/SpaceSky"
{
    // Procedural deep-space skybox for the Physics world (WorldTheme.backdrop = "space").
    // Everything is computed from the view direction, so the sky sits at infinity: panning the map
    // leaves it still, orbiting the camera turns it. No textures.
    //
    // Layers, back to front:
    //   nebula clouds (slow drift) + galactic band with dust lanes
    //   three star layers (twinkling, coloured by temperature)
    //   spiral galaxies (slowly turning)
    //   black hole: gravitational lensing of all of the above, shadow, photon ring,
    //               swirling Doppler-beamed accretion disk, lensed halo, polar jets
    //   shooting stars (spawned by SpaceBackdrop.cs through _Meteor*)
    //
    // _SkyTime is written by SpaceBackdrop each frame (seconds). Sky-space features (black hole,
    // galaxies, nebula) turn together at _SkySpin rad/s; shooting stars live in world space.
    Properties
    {
        _SkyTime        ("Sky Time (s)", Float) = 0
        _Exposure       ("Exposure", Float) = 1.1
        _SkySpin        ("Sky Spin (rad/s)", Float) = 0.001
        _NebulaA        ("Nebula Colour A", Color) = (0.55, 0.14, 0.75, 1)
        _NebulaB        ("Nebula Colour B", Color) = (0.06, 0.42, 0.65, 1)
        _NebulaStrength ("Nebula Strength", Float) = 0.5
        _BandNormal     ("Galactic Band Normal", Vector) = (0.3, 0.55, 0.78, 0)
        _BHDir          ("Black Hole Direction", Vector) = (0.42, -0.30, 0.86, 0)
        _BHSize         ("Black Hole Radius (rad)", Float) = 0.05
        _Galaxy0        ("Galaxy 0 (dir xyz, size)", Vector) = (-0.55, -0.42, 0.72, 0.075)
        _Galaxy1        ("Galaxy 1 (dir xyz, size)", Vector) = (0.30, -0.70, -0.65, 0.06)
        _Galaxy2        ("Galaxy 2 (dir xyz, size)", Vector) = (-0.88, -0.10, -0.45, 0.065)
        _Meteor0        ("Meteor 0 (start xyz, t0)", Vector) = (0, 0, 1, -100)
        _Meteor0V       ("Meteor 0 (arc xyz, duration)", Vector) = (0, 0, 0, 1)
        _Meteor1        ("Meteor 1 (start xyz, t0)", Vector) = (0, 0, 1, -100)
        _Meteor1V       ("Meteor 1 (arc xyz, duration)", Vector) = (0, 0, 0, 1)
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
                float  _SkyTime;
                float  _Exposure;
                float  _SkySpin;
                float4 _NebulaA;
                float4 _NebulaB;
                float  _NebulaStrength;
                float4 _BandNormal;
                float4 _BHDir;
                float  _BHSize;
                float4 _Galaxy0;
                float4 _Galaxy1;
                float4 _Galaxy2;
                float4 _Meteor0;
                float4 _Meteor0V;
                float4 _Meteor1;
                float4 _Meteor1V;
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

            // ---------------------------------------------------------------- hashing / noise
            // sin-free hashes (stable on mobile GPUs)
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

            // ---------------------------------------------------------------- helpers
            float3 rotateAxis(float3 v, float3 axis, float ang)
            {
                float s = sin(ang), c = cos(ang);
                return v * c + cross(axis, v) * s + axis * dot(axis, v) * (1.0 - c);
            }

            void frameOf(float3 c, out float3 u, out float3 v)
            {
                float3 up = abs(c.y) > 0.95 ? float3(1, 0, 0) : float3(0, 1, 0);
                u = normalize(cross(up, c));
                v = cross(c, u);
            }

            float2 rot2(float2 p, float a)
            {
                float s = sin(a), c = cos(a);
                return float2(c * p.x - s * p.y, s * p.x + c * p.y);
            }

            // temperature 0 = cool red/orange, 0.5 = white, 1 = hot blue
            float3 starColor(float t)
            {
                float3 cool = float3(1.0, 0.62, 0.38);
                float3 mid  = float3(1.0, 0.95, 0.88);
                float3 hot  = float3(0.62, 0.76, 1.0);
                return t < 0.5 ? lerp(cool, mid, t * 2.0) : lerp(mid, hot, t * 2.0 - 1.0);
            }

            // ---------------------------------------------------------------- stars
            // One star at most per cell of a 3D lattice of the direction scaled by N. A star is kept only
            // when its point projected onto the sphere sits well inside its cell, so no star is ever clipped.
            // pix = one screen pixel in direction units; stars never shrink below it (no shimmering).
            float3 starLayer(float3 d, float N, float prob, float sMin, float sMax, float pix, float twinkle, float t)
            {
                float3 p  = d * N;
                float3 c  = floor(p);
                float3 h  = hash33(c);
                float3 o  = hash33(c + 19.19);
                float3 sp = normalize(c + 0.2 + 0.6 * o) * N;
                float3 l  = sp - c;
                float edge = min(min(min(l.x, l.y), l.z), min(min(1.0 - l.x, 1.0 - l.y), 1.0 - l.z));

                float target = lerp(sMin, sMax, h.y * h.y * h.y);
                float sigma  = max(target, pix * N);
                float dist   = length(p - sp);
                float core   = exp(-dist * dist / (sigma * sigma));
                float halo   = exp(-dist / (sigma * 2.5)) * 0.1;
                // fade everything to zero before the cell wall so no square cell edge ever shows
                float win    = saturate(1.0 - dist / max(edge, 1e-4));
                win *= win;

                float present = step(h.x, prob) * step(sigma * 3.0, edge) * win;
                float tw      = 1.0 - twinkle * (0.5 + 0.5 * sin(t * (1.3 + 3.5 * o.x) + o.y * 40.0));
                float bright  = (0.25 + 1.8 * h.y * h.y) * tw * min(1.0, 1.5 * target / sigma);
                return starColor(h.z) * (core + halo) * bright * present;
            }

            // ---------------------------------------------------------------- galaxies
            float3 galaxy(float3 d, float4 g, float roll, float incl, float spin, float3 armCol, float3 coreCol, float seed, float t)
            {
                float3 c = normalize(g.xyz);
                float size = g.w;
                if (dot(d, c) < cos(size * 2.0)) return 0;

                float3 u, v;
                frameOf(c, u, v);
                float2 q  = rot2(float2(dot(d, u), dot(d, v)) / size, roll);
                float2 dd = float2(q.x, q.y / incl);
                float  r  = length(dd);
                float  a  = atan2(dd.y, dd.x) - t * 0.035 * spin;

                float arms  = 0.5 + 0.5 * cos(2.0 * a - log(max(r, 0.03)) * 4.2);
                arms        = arms * arms * arms;
                float disk  = exp(-r * 3.2);
                float bulge = exp(-r * r * 9.0);
                float core  = exp(-r * r * 70.0);
                float3 np   = float3(cos(a) * r, sin(a) * r, seed) * 6.0;
                float  dust = vnoise(np);
                float  knots = smoothstep(0.72, 0.95, vnoise(np * 2.6 + 3.0)) * arms;

                float3 col = armCol * disk * (0.2 + 1.5 * arms * (0.5 + dust))
                           + float3(0.75, 0.85, 1.0) * knots * disk * 2.0
                           + coreCol * (bulge * 0.55 + core * 2.6);
                return col * smoothstep(1.9, 1.1, r);
            }

            // ---------------------------------------------------------------- background (lensed)
            float3 background(float3 d, float pix, float t)
            {
                float3 col = float3(0.003, 0.004, 0.011);

                // nebula
                float n    = fbm3(d * 2.3 + float3(0.0, t * 0.004, t * 0.002));
                float m    = fbm2(d * 1.15 + 5.3);
                float neb  = smoothstep(0.38, 0.9, n);
                float mask = smoothstep(0.42, 0.72, m);
                float3 nc  = lerp(_NebulaA.rgb, _NebulaB.rgb, smoothstep(0.35, 0.75, m + 0.25 * (n - 0.5)));
                col += nc * neb * neb * mask * _NebulaStrength;
                col += nc * pow(saturate(n), 6.0) * mask * _NebulaStrength * 1.5;   // bright cores

                // galactic band + dust lanes
                float bandD = dot(d, normalize(_BandNormal.xyz));
                float band  = exp(-bandD * bandD / 0.02);
                float lanes = smoothstep(0.42, 0.68, fbm2(d * 6.5 + 2.0));
                float3 bandCol = lerp(float3(0.30, 0.22, 0.30), float3(0.16, 0.24, 0.42), m);
                col += bandCol * band * (0.03 + 0.12 * n * n) * (1.0 - 0.9 * lanes * band);

                // stars
                col += starLayer(d, 26.0,  0.38, 0.045, 0.11, pix, 0.45, t) * 1.3;
                col += starLayer(d, 70.0,  0.42, 0.040, 0.08, pix, 0.30, t) * 0.65;
                col += starLayer(d, 165.0, 0.45, 0.035, 0.06, pix, 0.15, t) * (0.18 + 0.9 * band * (1.0 - 0.7 * lanes));

                // galaxies
                col += galaxy(d, _Galaxy0,  0.6, 0.45,  1.0, float3(0.45, 0.62, 1.00), float3(1.00, 0.86, 0.62), 1.0, t) * 0.75;
                col += galaxy(d, _Galaxy1, -0.9, 0.80, -1.0, float3(0.95, 0.52, 0.80), float3(1.00, 0.90, 0.75), 7.0, t) * 0.6;
                col += galaxy(d, _Galaxy2,  2.1, 0.30,  1.0, float3(0.55, 0.95, 0.85), float3(1.00, 0.80, 0.55), 3.0, t) * 0.6;
                return col;
            }

            // ---------------------------------------------------------------- shooting stars
            float3 meteor(float3 d, float4 s, float4 arc, float pix, float t)
            {
                float age = (t - s.w) / max(arc.w, 0.01);
                if (age < 0.0 || age > 1.0) return 0;

                float3 head = normalize(s.xyz + arc.xyz * age);
                float3 tail = normalize(s.xyz + arc.xyz * max(age - 0.4, 0.0));
                float3 ab = head - tail;
                float3 ap = d - tail;
                float  h  = saturate(dot(ap, ab) / max(dot(ab, ab), 1e-8));
                float  dist = length(ap - ab * h);
                float  w  = max(0.0014, pix * 0.9);
                float  trail = exp(-dist * dist / (w * w)) * h * h;
                float  hd = length(d - head) / (w * 2.2);
                float  glow = exp(-hd * hd) * 1.6 + exp(-hd * 0.5) * 0.08;
                float  env = smoothstep(0.0, 0.12, age) * smoothstep(1.0, 0.65, age);
                return float3(0.85, 0.93, 1.0) * (trail + glow) * env * 2.2 * step(0.0, dot(d, head));
            }

            // ---------------------------------------------------------------- fragment
            float4 frag(Varyings i) : SV_Target
            {
                float  t  = _SkyTime;
                float3 dw = normalize(i.dir);

                // whole sky turns very slowly
                float3 d = rotateAxis(dw, normalize(float3(0.15, 1.0, 0.1)), t * _SkySpin);

                // ---- black hole frame + lensing
                float3 B = normalize(_BHDir.xyz);
                float3 bu, bv;
                frameOf(B, bu, bv);
                float  bx = dot(d, bu), by = dot(d, bv), bz = dot(d, B);
                float  rxy = length(float2(bx, by));
                float  th = atan2(rxy, bz);
                float  rs = _BHSize;
                float  thE = rs * 1.75;
                float  ths = th - thE * thE / max(th, 1e-4);
                float2 td  = float2(bx, by) / max(rxy, 1e-6);
                float3 dl  = cos(ths) * B + sin(ths) * (td.x * bu + td.y * bv);
                dl = normalize(lerp(dl, d, smoothstep(0.6, 1.2, th)));

                float pix = length(fwidth(dl));          // derivatives in uniform control flow
                float pixW = length(fwidth(dw));

                float shadow = smoothstep(rs * 1.0, rs * 0.94, th);
                float3 col = background(dl, pix, t) * (1.0 - shadow);

                // ---- black hole light (only near it)
                if (th < rs * 14.0)
                {
                    float2 p  = float2(bx, by) / rs;
                    float2 q  = rot2(p, 0.32);
                    float  pr = length(p);

                    // accretion disk, seen nearly edge-on
                    float2 dd = float2(q.x, q.y / 0.2);
                    float  R  = length(dd);
                    float  omega = 1.4 / pow(max(R, 1.0), 1.5);
                    float  ang = atan2(dd.y, dd.x) - t * omega;
                    float3 np  = float3(cos(ang) * R, sin(ang) * R, R * 0.6) * 1.7;
                    float  tex = vnoise(np) * 0.6 + vnoise(np * 2.7 + 1.3) * 0.4;
                    float  radial = smoothstep(1.55, 2.1, R) * exp(-(R - 2.0) * 0.55) * smoothstep(7.5, 5.0, R);
                    float  dop = 1.0 - 0.72 * dd.x / max(R, 1e-3);           // left side comes toward us
                    float  beam = pow(max(dop, 0.0), 2.4);
                    float3 dcol = lerp(float3(1.0, 0.32, 0.07), float3(1.0, 0.82, 0.55), saturate(2.6 / R));
                    dcol = lerp(dcol, float3(0.78, 0.88, 1.0), saturate(dop - 1.2) * 0.8);
                    float  front = smoothstep(0.06, -0.06, q.y);
                    float  vis = front + (1.0 - front) * (1.0 - shadow);
                    col += dcol * radial * (0.35 + 1.3 * tex) * beam * vis * 1.4;

                    // lensed image of the far side, arched over the shadow (and a thin one beneath)
                    float  a2 = atan2(q.y, q.x);
                    float  side = q.y / max(pr, 1e-3);
                    float3 hp = float3(cos(a2 - t * 0.9), sin(a2 - t * 0.9), 0.0) * 3.0;
                    float  htex = 0.5 + 0.8 * vnoise(hp + pr * 2.0);
                    float  hdop = pow(max(1.0 - 0.6 * q.x / max(pr, 1e-3), 0.0), 2.0);
                    float  halo = exp(-pow((pr - 1.4) / 0.32, 2.0)) * smoothstep(-0.25, 0.9, side) * 1.4
                                + exp(-pow((pr - 1.12) / 0.07, 2.0)) * smoothstep(0.1, -0.9, side) * 0.5;
                    col += float3(1.0, 0.62, 0.3) * halo * htex * hdop * (1.0 - shadow) * 1.1;

                    // photon ring
                    float ring = exp(-pow((pr - 1.02) / 0.02, 2.0));
                    col += float3(1.0, 0.88, 0.7) * ring * (0.25 + 0.5 * hdop);

                    // polar jets, flickering outward
                    float ay = abs(q.y);
                    float jw = 0.10 + ay * 0.035;
                    float jet = exp(-pow(q.x / jw, 2.0)) * smoothstep(1.3, 2.4, ay) * exp(-ay * 0.28);
                    float jn = vnoise(float3(q.x * 5.0, ay * 1.4 - t * 2.6, sign(q.y) * 3.0));
                    col += float3(0.45, 0.65, 1.0) * jet * (0.2 + 0.8 * jn * jn) * 0.35;
                }

                // ---- shooting stars (world space, in front of everything)
                col += meteor(dw, _Meteor0, _Meteor0V, pixW, t);
                col += meteor(dw, _Meteor1, _Meteor1V, pixW, t);

                col = 1.0 - exp(-col * _Exposure);   // soft tonemap keeps highlights from clipping
                return float4(col, 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}

Shader "MobileIdleBuilder/MetalForge"
{
    // Metallurgy's "Forge glow" look (owner pick 2026-12-07, Blender mockups scripts/metal_items/): dark iron, molten
    // orange, ores with crystals glowing in their own colour, products that leave the forge white-hot and cool on the
    // belt. Unlit maths, no lights or textures. Meshes are baked by scripts/metal_items/bake_meshes.py (MetalBodies):
    //   colour = linear base colour, a = metallic
    //   uv0    = emission rgb (HDR)
    //   uv1    = x roughness, y heat mask, z part (byte / 255), w spare
    // Parts: 0 solid, 1 molten crust, 2 crystal in _Tint, 3 flickering glow, 4 floating, 5 seam ground (cracks in
    // _Tint), 6 molten in _Tint, 7 iridescent (thin film: titanium, the wafer, chalcopyrite, the metamaterial).
    // Heat: a heat-masked vertex glows by the nearest forge (global _ForgePos / _ForgeCount, set by MetalLook), so an
    // item is white-hot as it leaves the forge and cools to its metal over _CoolDistance; _Heat >= 0 sets a fixed heat
    // instead (the ingots in the forge's moulds).
    Properties
    {
        _BaseColor    ("Tint (PresenceReceiver writes it on building hosts)", Color) = (1, 1, 1, 1)
        _Tint         ("Field colour (crystals, seam cracks, the drill's hole)", Color) = (1, 0.45, 0.1, 1)
        _Heat         ("Heat of heat-masked parts (0 cold, 1 white-hot; -1 = by the nearest forge)", Range(-1, 1)) = -1
        _Glow         ("Glow: molten parts (0.4 idle, 1 working)", Range(0, 1.5)) = 1
        _Pulse        ("Pulse: a finished craft or a tap", Float) = 0
        _CoolDistance ("Cooling distance from a forge (world units)", Float) = 3.5
        _SeamScale    ("Seam crack scale", Float) = 3.2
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
                float4 _Tint;
                float _Heat;
                float _Glow;
                float _Pulse;
                float _CoolDistance;
                float _SeamScale;
            CBUFFER_END

            float4 _ForgePos[16];
            float  _ForgeCount;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 color      : COLOR;
                float4 emit       : TEXCOORD0;
                float4 data       : TEXCOORD1;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float4 color      : COLOR;
                float3 emit       : TEXCOORD0;
                float4 data       : TEXCOORD1;   // rough, heat (resolved), part, phase
                float3 normalWS   : TEXCOORD2;
                float3 ws         : TEXCOORD3;
                float3 os         : TEXCOORD4;
            };

            float Hash21(float2 p)   // Dave Hoskins' hash without sine: stable across the map
            {
                float3 p3 = frac(float3(p.xyx) * 0.1031);
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.x + p3.y) * p3.z);
            }
            float2 Hash22(float2 p) { float n = Hash21(p); return float2(n, Hash21(p + n + 17.1)); }

            float Noise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                float2 u = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(Hash21(i), Hash21(i + float2(1, 0)), u.x), lerp(Hash21(i + float2(0, 1)), Hash21(i + 1), u.x), u.y);
            }

            // Distance to the nearest Voronoi cell edge (two passes, iq).
            float VoronoiEdge(float2 p)
            {
                float2 n = floor(p), f = frac(p), mg = 0, mr = 0;
                float md = 8.0;
                for (int j = -1; j <= 1; j++)
                for (int i = -1; i <= 1; i++)
                {
                    float2 g = float2(i, j);
                    float2 r = g + Hash22(n + g) - f;
                    float d = dot(r, r);
                    if (d < md) { md = d; mr = r; mg = g; }
                }
                md = 8.0;
                for (int j2 = -2; j2 <= 2; j2++)
                for (int i2 = -2; i2 <= 2; i2++)
                {
                    float2 g = mg + float2(i2, j2);
                    float2 r = g + Hash22(n + g) - f;
                    if (dot(mr - r, mr - r) > 0.00001) md = min(md, dot(0.5 * (mr + r), normalize(r - mr)));
                }
                return md;
            }

            float3 Blackbody(float h)   // 0 dull red .. 1 white-hot, as heat_rgb in the mockup
            {
                float3 a = float3(0.5, 0.02, 0.0), b = float3(1.0, 0.18, 0.0), c = float3(1.0, 0.55, 0.12), d = float3(1.0, 0.92, 0.7);
                return h < 0.35 ? lerp(a, b, h / 0.35) : (h < 0.7 ? lerp(b, c, (h - 0.35) / 0.35) : lerp(c, d, (h - 0.7) / 0.3));
            }

            float ForgeHeat(float3 origin)
            {
                float best = 1e6;
                int n = (int)_ForgeCount;
                for (int k = 0; k < 16; k++)
                {
                    if (k >= n) break;
                    best = min(best, distance(origin.xz, _ForgePos[k].xz));
                }
                return saturate(1.0 - (best - 0.45) / max(_CoolDistance, 0.01));
            }

            Varyings vert(Attributes v)
            {
                Varyings o;
                float part = round(v.data.z * 255.0);
                float3 origin = TransformObjectToWorld(float3(0, 0, 0));
                float phase = frac(dot(origin.xz, float2(0.37, 0.73)) + dot(v.positionOS.xyz, float3(3.1, 1.7, 2.3)));
                float3 p = v.positionOS.xyz;
                if (part == 4) p.y += 0.018 * sin(_Time.y * 1.7 + origin.x * 3.0);   // the magnet floats

                float heat = v.data.y > 0.5 ? (_Heat >= 0.0 ? _Heat : ForgeHeat(origin)) : 0.0;

                o.ws = TransformObjectToWorld(p);
                o.positionCS = TransformWorldToHClip(o.ws);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.color = v.color;
                o.emit = v.emit.xyz;
                o.data = float4(v.data.x, heat, part, phase);
                o.os = p;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float part = round(i.data.z);   // interpolated: exact compares flicker without the round
                float t = _Time.y;
                float3 base = i.color.rgb;
                float metal = i.color.a;
                float rough = clamp(i.data.x, 0.05, 1.0);
                float3 emit = i.emit;

                if (part == 2) { float l = max(emit.r, max(emit.g, emit.b)); emit = _Tint.rgb * l * (0.85 + 0.25 * sin(t * 2.3 + i.data.w * 6.28)); base *= _Tint.rgb; }
                if (part == 3) emit *= 0.7 + 0.35 * sin(t * 9.0 + i.data.w * 40.0) + 0.15 * sin(t * 23.0 + i.data.w * 17.0);
                if (part == 1 || part == 6)
                {
                    // Molten metal under drifting crust plates.
                    float2 q = i.os.xz * 18.0 + float2(t * 0.25, t * 0.17);
                    float crack = 1.0 - smoothstep(0.0, 0.09, VoronoiEdge(q));
                    float3 hot = part == 6 ? lerp(_Tint.rgb, float3(1.0, 0.75, 0.4), 0.25) : float3(1.0, 0.42, 0.06);
                    base = float3(0.05, 0.03, 0.02);
                    metal = 0; rough = 0.6;
                    emit = hot * (0.25 + 2.4 * crack) * _Glow * (0.9 + 0.1 * sin(t * 3.0 + i.data.w * 6.0));
                }
                if (part == 5)
                {
                    // Seam ground: rock-coloured noise, glowing cracks along a vein band.
                    float2 q = i.ws.xz * _SeamScale;
                    float n = Noise(i.ws.xz * 2.3) * 0.6 + Noise(i.ws.xz * 7.1) * 0.4;
                    base *= 0.45 + 0.35 * n;   // dark rock, so the cracks carry the seam
                    float crack = 1.0 - smoothstep(0.0, 0.05, VoronoiEdge(q));
                    float band = smoothstep(0.42, 0.58, Noise(i.ws.xz * 0.9 + 7.3));
                    emit = _Tint.rgb * crack * band * (1.3 + 0.5 * sin(t * 1.4 + q.x * 0.7 + q.y * 0.4));
                    metal = 0; rough = 0.9;
                }

                // Lighting: a warm key from the front right, a cool rim from behind, and a warm room for metals to mirror.
                float3 n = normalize(i.normalWS);
                float3 v = normalize(GetCameraPositionWS() - i.ws);
                float3 l = normalize(float3(0.45, 0.85, -0.35));
                float ndl = saturate(dot(n, l) * 0.8 + 0.2);
                float3 key = float3(1.0, 0.88, 0.75);
                float3 diffuse = base * (1.0 - metal) * (float3(0.26, 0.22, 0.2) + key * ndl);

                float3 r = reflect(-v, n);
                float sky = saturate(r.y * 0.5 + 0.5);
                float3 room = lerp(float3(0.05, 0.035, 0.025), float3(0.85, 0.7, 0.55), sky * sky);
                room += float3(1.0, 0.92, 0.82) * 0.7 * exp(-pow((r.y - 0.3) * 5.0, 2.0)) * (1.0 - rough);   // a bright horizon band for metals to catch
                room = lerp(room, float3(0.35, 0.28, 0.22), rough * 0.6);
                float nv = saturate(dot(n, v));
                if (part == 7)
                {
                    // Thin-film colours shifting with the view angle and across the surface.
                    float film = nv * 1.4 + Noise(i.os.xy * 9.0 + i.os.z * 5.0) * 0.8;
                    base *= 0.45 + 0.75 * (0.5 + 0.5 * cos(6.2832 * (film + float3(0.0, 0.33, 0.67))));
                }
                float3 f0 = lerp(float3(0.04, 0.04, 0.04), base, metal);
                float3 fres = f0 + (1.0 - f0) * pow(1.0 - nv, 5.0) * (1.0 - rough);
                float spec = pow(saturate(dot(r, l)), lerp(90.0, 6.0, rough)) * (1.0 - rough) * 2.0;
                float3 specular = fres * room + spec * key * lerp(float3(1, 1, 1), base, metal) * lerp(0.3, 1.0, metal);
                float3 rim = float3(0.55, 0.7, 1.0) * pow(1.0 - nv, 3.0) * 0.18;

                float heat = i.data.y;
                if (heat > 0.001)
                {
                    emit += Blackbody(heat) * (0.4 + 2.6 * heat * heat);
                    diffuse *= 1.0 - heat * 0.7;
                }
                emit *= 1.0 + _Pulse;

                float3 col = (diffuse + specular + rim) * _BaseColor.rgb + emit;
                return half4(col, 1.0);
            }
            ENDHLSL
        }
    }
}

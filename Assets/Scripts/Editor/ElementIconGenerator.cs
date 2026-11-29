using System.Collections.Generic;
using System.IO;
using System.Text;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace MobileIdleBuilder.Editor
{
    // Generates periodic-table-style tile sprites for every ItemSO:
    // a regime-coloured rounded rectangle showing the atomic number (top-left),
    // the element symbol (large, centred) and the atomic mass (below). Isotopes
    // therefore read distinctly from their parent element via the mass line.
    //
    // Output: Assets/Art/Icons/Elements/{id}.png, imported as Sprites. The tiles
    // are wired onto ItemSO.icon by GameDataImporter's convention fallback (it
    // picks up this path when icon_path is still "TODO"), so run
    // "MobileIdleBuilder/Import Game Data" after generating.
    public static class ElementIconGenerator
    {
        const int Size = 256;
        const string FontPath = "Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset";
        internal const string RenderedIconsListPath = "Assets/Art/Icons/rendered_icons.txt";

        // Nuclear creation-regime palette, mirrored from docs/gameplay_loop_data.js
        // (nuclear.regimes) so the in-game tiles match the docs periodic table.
        static readonly Color Genesis   = Hex("#d2a8ff");
        static readonly Color Fusion    = Hex("#3fb950");
        static readonly Color Fission   = Hex("#f0883e");
        static readonly Color Field     = Hex("#58a6ff");
        static readonly Color Breeding  = Hex("#db61a2");
        static readonly Color Synthesis = Hex("#e3b341");
        static readonly Color NonElement = Hex("#6e7681"); // particles / molecules / alloys / components
        static readonly Color BaseDark  = Hex("#0d1117");  // dark backdrop the regime tint sits over

        // Batch entrypoint (-executeMethod): generate all tiles, then re-import game data so
        // the convention fallback assigns them to ItemSO.icon. Exits Unity with a status code.
        // Must run WITHOUT -nographics (TMP text needs a graphics device to render).
        public static void GenerateAndImportBatch()
        {
            int code = 0;
            try
            {
                GenerateAll();
                GameDataImporter.Import();
                AssetDatabase.SaveAssets();
            }
            catch (System.Exception e)
            {
                Debug.LogError($"[ElementIconGenerator] Batch generation failed: {e}");
                code = 1;
            }
            if (Application.isBatchMode) EditorApplication.Exit(code);
        }

        [MenuItem("MobileIdleBuilder/Generate Element Icons")]
        public static void GenerateAll()
        {
            var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
            if (font == null)
            {
                Debug.LogError($"[ElementIconGenerator] Font not found at '{FontPath}'. Aborting.");
                return;
            }

            var items = LoadAllItems();
            if (items.Count == 0)
            {
                Debug.LogWarning("[ElementIconGenerator] No ItemSO assets found under Assets/Resources/Items.");
                return;
            }

            // Items with a Blender-rendered icon (scripts/molecule_icons) keep it.
            var rendered = LoadRenderedIconIds();
            items.RemoveAll(it => rendered.Contains(GameDataImporter.Sanitize(it.id)));
            // The Physics particles' icons are renders of their belt visuals (ParticleIconRenderer, 2026-11-29).
            items.RemoveAll(it => System.Array.IndexOf(ParticleIconRenderer.Ids, it.id) >= 0);

            Directory.CreateDirectory(GameDataImporter.GeneratedIconsDir);

            var rig = new IconRig(font);
            var writtenPaths = new List<string>(items.Count);
            try
            {
                for (int i = 0; i < items.Count; i++)
                {
                    var it = items[i];
                    if (EditorUtility.DisplayCancelableProgressBar(
                            "Generating element icons",
                            $"{it.displayName} ({i + 1}/{items.Count})",
                            (i + 1f) / items.Count))
                    {
                        Debug.LogWarning("[ElementIconGenerator] Cancelled.");
                        return;
                    }

                    var tex = rig.Render(it);
                    string path = $"{GameDataImporter.GeneratedIconsDir}/{GameDataImporter.Sanitize(it.id)}.png";
                    File.WriteAllBytes(path, tex.EncodeToPNG());
                    writtenPaths.Add(path);
                    Object.DestroyImmediate(tex);
                }
            }
            finally
            {
                rig.Dispose();
                EditorUtility.ClearProgressBar();
            }

            AssetDatabase.Refresh();
            foreach (var path in writtenPaths)
                ConfigureAsSprite(path);
            AssetDatabase.SaveAssets();

            Debug.Log($"[ElementIconGenerator] Generated {writtenPaths.Count} tile icons into " +
                      $"{GameDataImporter.GeneratedIconsDir}. Run 'MobileIdleBuilder/Import Game Data' to assign them.");
        }

        static List<ItemSO> LoadAllItems()
        {
            var items = new List<ItemSO>();
            foreach (var guid in AssetDatabase.FindAssets("t:ItemSO", new[] { "Assets/Resources/Items" }))
            {
                var so = AssetDatabase.LoadAssetAtPath<ItemSO>(AssetDatabase.GUIDToAssetPath(guid));
                if (so != null) items.Add(so);
            }
            // Deterministic order: elements by Z, then everything else by itemId.
            items.Sort((a, b) =>
            {
                int za = a.atomicNumber > 0 ? a.atomicNumber : int.MaxValue;
                int zb = b.atomicNumber > 0 ? b.atomicNumber : int.MaxValue;
                return za != zb ? za.CompareTo(zb) : a.itemId.CompareTo(b.itemId);
            });
            return items;
        }

        // One item id per line, written by scripts/molecule_icons/compose_icons.py.
        internal static HashSet<string> LoadRenderedIconIds()
        {
            var ids = new HashSet<string>();
            if (!File.Exists(RenderedIconsListPath)) return ids;
            foreach (var line in File.ReadAllLines(RenderedIconsListPath))
            {
                var id = line.Trim();
                if (id.Length > 0) ids.Add(id);
            }
            return ids;
        }

        static Color RegimeColor(ItemSO it)
        {
            int z = it.atomicNumber;
            if (z <= 0) return NonElement;
            if (z == 1) return Genesis;
            if (z <= 26) return Fusion;
            if (z <= 80) return Fission;
            if (z <= 92) return Field;
            if (z <= 100) return Breeding;
            return Synthesis;
        }

        static void ConfigureAsSprite(string path)
        {
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) return;
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Bilinear;
            importer.maxTextureSize = 256;
            importer.SaveAndReimport();
        }

        static Color Hex(string hex)
        {
            ColorUtility.TryParseHtmlString(hex, out var c);
            return c;
        }

        // ── Offscreen render rig (reused across all tiles) ────────────────────
        // A temporary orthographic camera captures TMP 3D text over a transparent
        // background; the coloured rounded-rect backdrop is drawn procedurally and
        // the text is alpha-composited on top. Rendered via SubmitRenderRequest,
        // the URP-correct on-demand render path in Unity 6.
        sealed class IconRig
        {
            const int Layer = 31;            // dedicated, isolates the rig from scene geometry
            const float Margin = 12f;        // tile inset from the texture edge (px)
            const float CornerRadius = 34f;  // rounded-corner radius (px)
            const float BorderThickness = 6f;

            readonly GameObject _root;
            readonly Camera _cam;
            readonly RenderTexture _rt;
            readonly TextMeshPro _symbol, _mass;

            public IconRig(TMP_FontAsset font)
            {
                _root = new GameObject("~ElementIconRig") { hideFlags = HideFlags.HideAndDontSave };

                var camGo = new GameObject("Cam") { hideFlags = HideFlags.HideAndDontSave };
                camGo.transform.SetParent(_root.transform);
                // 1 world unit == 1 pixel; tile spans [0,Size] on both axes.
                camGo.transform.position = new Vector3(Size / 2f, Size / 2f, -10f);
                _cam = camGo.AddComponent<Camera>();
                _cam.orthographic = true;
                _cam.orthographicSize = Size / 2f;
                _cam.clearFlags = CameraClearFlags.SolidColor;
                _cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
                _cam.cullingMask = 1 << Layer;
                _cam.nearClipPlane = 0.1f;
                _cam.farClipPlane = 100f;
                _cam.enabled = false;

                // No MSAA: SDF text is already smoothly anti-aliased and the CPU-drawn
                // backdrop has its own edge AA, so we avoid MSAA-resolve issues with ReadPixels.
                _rt = new RenderTexture(Size, Size, 24, RenderTextureFormat.ARGB32)
                {
                    antiAliasing = 1
                };

                // NOTE: TMP 3D fontSize is in world units; at this camera scale ~1pt ≈ 0.3px,
                // so sizes are large to read at 256px. The belt tile now renders at half its old
                // size, so the symbol must DOMINATE the tile to stay legible as a small billboard:
                // a huge centred symbol fills nearly the whole tile, with the atomic mass shrunk to
                // a small footer that still lets isotopes read distinctly from their parent element.
                // Sizes are set EXPLICITLY per item (see SymbolFontSize / Render) rather than via
                // TMP auto-sizing, which does not reliably converge in a one-shot editor render and
                // was leaving the text tiny.
                // Symbol centred in the upper region; the mass renders as a lifted footer below it.
                // The mass was previously tiny and pinned to the texture's bottom edge (down in the dark
                // border strip), so on single-char tiles like Hydrogen the '1' was effectively invisible.
                // It is now much larger, and its bottom margin lifts it UP into the tile body, well clear
                // of the symbol (which sits high thanks to its own 56px bottom margin).
                _symbol = MakeLabel(font, "Symbol", TextAlignmentOptions.Center, 980f, Hex("#ffffff"),
                    new Vector4(6f, 2f, 6f, 56f));
                _mass = MakeLabel(font, "Mass", TextAlignmentOptions.Bottom, 450f, Hex("#e6edf3"),
                    new Vector4(10f, 0f, 10f, 46f));
            }

            TextMeshPro MakeLabel(TMP_FontAsset font, string name, TextAlignmentOptions align,
                float fontSize, Color color, Vector4 margin)
            {
                var go = new GameObject(name) { layer = Layer, hideFlags = HideFlags.HideAndDontSave };
                go.transform.SetParent(_root.transform);
                go.transform.position = new Vector3(Size / 2f, Size / 2f, 0f);
                var tmp = go.AddComponent<TextMeshPro>();
                tmp.font = font;
                tmp.fontSize = fontSize;
                tmp.color = color;
                tmp.alignment = align;
                tmp.fontStyle = FontStyles.Bold;
                tmp.textWrappingMode = TextWrappingModes.NoWrap;
                tmp.margin = margin;
                var rt = tmp.rectTransform;
                rt.sizeDelta = new Vector2(Size, Size);
                return tmp;
            }

            public Texture2D Render(ItemSO it)
            {
                bool isElement = it.atomicNumber > 0;
                string sym = NormalizeSymbol(string.IsNullOrEmpty(it.symbol) ? it.displayName : it.symbol);
                _symbol.fontSize = SymbolFontSize(sym.Length);
                SetText(_symbol, sym);
                SetText(_mass, isElement && it.atomicMass > 0 ? it.atomicMass.ToString() : string.Empty);

                // Render the text layer over a transparent background.
                var request = new RenderPipeline.StandardRequest { destination = _rt };
                if (RenderPipeline.SupportsRenderRequest(_cam, request))
                    RenderPipeline.SubmitRenderRequest(_cam, request);
                else
                    _cam.Render(); // built-in RP fallback

                var textLayer = new Texture2D(Size, Size, TextureFormat.RGBA32, false);
                var prev = RenderTexture.active;
                RenderTexture.active = _rt;
                textLayer.ReadPixels(new Rect(0, 0, Size, Size), 0, 0);
                textLayer.Apply();
                RenderTexture.active = prev;

                var result = Composite(RegimeColor(it), textLayer);
                Object.DestroyImmediate(textLayer);
                return result;
            }

            static void SetText(TextMeshPro tmp, string text)
            {
                tmp.text = text;
                tmp.ForceMeshUpdate();
            }

            // Explicit symbol size by character count (no auto-sizing). Short element symbols get
            // huge so they fill the tile; longer isotope/molecule formulas (U-235, SiO2) step down
            // so they still fit the tile width. Values tuned for the 256px tile at ~0.3 px per
            // point. Single-char symbols can go largest; two-char are held back so they don't
            // overrun the tile width.
            static float SymbolFontSize(int len)
            {
                switch (len)
                {
                    case 0:
                    case 1:  return 980f;
                    case 2:  return 720f;
                    case 3:  return 580f;
                    case 4:  return 460f;
                    case 5:  return 380f;
                    default: return Mathf.Max(280f, 1800f / len);
                }
            }

            // The LiberationSans SDF atlas has no subscript/superscript glyphs, so molecule and
            // component formulas (H2O, SiO2, UF6, Fe2O3, Fe-C) would render as boxes. Fold those
            // decorative code points down to ASCII so every symbol renders.
            static string NormalizeSymbol(string s)
            {
                if (string.IsNullOrEmpty(s)) return s;
                var sb = new StringBuilder(s.Length);
                foreach (char c in s)
                {
                    if (c >= '₀' && c <= '₉') sb.Append((char)('0' + (c - '₀')));      // subscript 0-9
                    else if (c == '⁰') sb.Append('0');
                    else if (c == '¹') sb.Append('1');
                    else if (c == '²') sb.Append('2');
                    else if (c == '³') sb.Append('3');
                    else if (c >= '⁴' && c <= '⁹') sb.Append((char)('4' + (c - '⁴'))); // superscript 4-9
                    else if (c == '⁺' || c == '₊') sb.Append('+');                     // super/subscript plus  (proton p⁺)
                    else if (c == '⁻' || c == '₋' || c == '−') sb.Append('-');         // super/subscript / Unicode minus  (electron e⁻)
                    else if (c == '·' || c == '•' || c == '°') sb.Append('-');         // middle dot / bullet / degree
                    else sb.Append(c);
                }
                return sb.ToString();
            }

            // Draws the rounded-rect backdrop and composites the text over it. The tile is fully
            // OPAQUE: outside the rounded rect it fades to the dark base colour rather than to
            // transparency. That dark matches the HUD panel (so menu icons still read as rounded)
            // and, crucially, makes the belt billboard solid so it never washes out over the belt.
            static Texture2D Composite(Color regime, Texture2D textLayer)
            {
                Color inner = Color.Lerp(BaseDark, regime, 0.55f); // solid regime tint
                Color border = regime;
                var pixels = new Color32[Size * Size];
                var textPixels = textLayer.GetPixels32();

                Vector2 center = new Vector2(Size / 2f, Size / 2f);
                Vector2 half = new Vector2((Size - 2f * Margin) / 2f, (Size - 2f * Margin) / 2f);

                for (int y = 0; y < Size; y++)
                {
                    for (int x = 0; x < Size; x++)
                    {
                        float sd = RoundedRectSD(new Vector2(x + 0.5f, y + 0.5f), center, half, CornerRadius);

                        // Coverage: 1 well inside the rounded rect, fading to 0 across the outer edge (AA).
                        float coverage = Mathf.Clamp01(0.5f - sd);
                        Color insideFill;
                        if (-sd <= BorderThickness)
                        {
                            // Blend border->inner across a 1px seam for a clean inner edge.
                            float t = Mathf.Clamp01(-sd - BorderThickness + 1f);
                            insideFill = Color.Lerp(border, inner, t);
                        }
                        else
                        {
                            insideFill = inner;
                        }

                        // Opaque backdrop: corners fade to the dark base, interior is the fill.
                        Color bg = Color.Lerp(BaseDark, insideFill, coverage);

                        Color txt = textPixels[y * Size + x];
                        // Alpha-over: text on top of the opaque backdrop.
                        float ta = txt.a;
                        Color outc;
                        outc.r = txt.r * ta + bg.r * (1f - ta);
                        outc.g = txt.g * ta + bg.g * (1f - ta);
                        outc.b = txt.b * ta + bg.b * (1f - ta);
                        outc.a = 1f; // fully opaque
                        pixels[y * Size + x] = outc;
                    }
                }

                var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, false);
                tex.SetPixels32(pixels);
                tex.Apply();
                return tex;
            }

            // Signed distance to a rounded rectangle (negative inside).
            static float RoundedRectSD(Vector2 p, Vector2 center, Vector2 half, float radius)
            {
                Vector2 q = new Vector2(Mathf.Abs(p.x - center.x), Mathf.Abs(p.y - center.y)) - (half - Vector2.one * radius);
                return Vector2.Max(q, Vector2.zero).magnitude + Mathf.Min(Mathf.Max(q.x, q.y), 0f) - radius;
            }

            public void Dispose()
            {
                if (_rt != null) _rt.Release();
                if (_root != null) Object.DestroyImmediate(_root);
            }
        }
    }
}

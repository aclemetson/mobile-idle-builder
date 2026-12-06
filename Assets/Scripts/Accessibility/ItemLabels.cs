using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Colour-blind mode's item symbols (p3): a small label with the item's symbol (u, d, e-, H, He, H2O, ...) over every
    /// belt item, and the field's symbols painted on every field tile, so no item is told apart by colour alone.
    /// Built with TextMeshPro on the project's default TMP font; sub- and superscript characters become
    /// <c>&lt;sub&gt;</c> / <c>&lt;sup&gt;</c> tags over plain digits and signs, which every font has (Greek letters
    /// come from the font's dynamic fallback). <see cref="ConveyorVisualizer"/> and <see cref="FieldGenerator"/>
    /// attach and remove them when the setting changes.
    /// </summary>
    public static class ItemLabels
    {
        public const string ChildName = "CbLabel";

        /// <summary>Belt label font size (TMP world units: about 0.1 per point) and its lift above the item.</summary>
        internal const float BeltFontSize  = 1.5f;
        internal const float BeltLift      = 0.24f;
        internal const float FieldFontSize = 2.4f;

        // Drawn after the belt items (BeltItemVisuals uses Transparent 3100) so a glow never covers a label.
        const int LabelQueue = 3200;

        static Material s_Material;

        // ── Text (pure, tested) ──────────────────────────────────────────────

        static readonly Dictionary<char, char> s_Super = new()
        {
            ['⁰'] = '0', ['¹'] = '1', ['²'] = '2', ['³'] = '3', ['⁴'] = '4', ['⁵'] = '5', ['⁶'] = '6', ['⁷'] = '7',
            ['⁸'] = '8', ['⁹'] = '9', ['⁺'] = '+', ['⁻'] = '-',
        };

        static readonly Dictionary<char, char> s_Sub = new()
        {
            ['₀'] = '0', ['₁'] = '1', ['₂'] = '2', ['₃'] = '3', ['₄'] = '4', ['₅'] = '5', ['₆'] = '6', ['₇'] = '7',
            ['₈'] = '8', ['₉'] = '9', ['₊'] = '+', ['₋'] = '-',
        };

        /// <summary>
        /// <paramref name="symbol"/> as TMP rich text: runs of superscript characters become one <c>&lt;sup&gt;</c> tag
        /// and runs of subscripts one <c>&lt;sub&gt;</c> tag ("H₂O" -> "H&lt;sub&gt;2&lt;/sub&gt;O"). A literal '&lt;'
        /// is escaped so a symbol can never open a tag.
        /// </summary>
        public static string RichText(string symbol)
        {
            if (string.IsNullOrEmpty(symbol)) return "";
            var sb = new StringBuilder(symbol.Length + 12);
            int mode = 0;   // 0 plain, 1 sup, 2 sub
            foreach (char c in symbol)
            {
                int m = s_Super.ContainsKey(c) ? 1 : s_Sub.ContainsKey(c) ? 2 : 0;
                if (m != mode)
                {
                    if (mode == 1) sb.Append("</sup>"); else if (mode == 2) sb.Append("</sub>");
                    if (m == 1) sb.Append("<sup>");     else if (m == 2) sb.Append("<sub>");
                    mode = m;
                }
                if (m == 1)      sb.Append(s_Super[c]);
                else if (m == 2) sb.Append(s_Sub[c]);
                else if (c == '<') sb.Append("<noparse><</noparse>");
                else sb.Append(c);
            }
            if (mode == 1) sb.Append("</sup>"); else if (mode == 2) sb.Append("</sub>");
            return sb.ToString();
        }

        /// <summary>
        /// What a field tile shows: the symbols of what it drops, most likely first, at most two ("u d" on the quark
        /// field), else the first two letters of its name.
        /// </summary>
        public static string FieldText(FieldSO field)
        {
            if (field == null) return "";
            var symbols = new List<(string sym, float weight)>();
            if (field.drops != null)
                foreach (var d in field.drops)
                {
                    string s = d?.item != null ? d.item.symbol : null;
                    if (string.IsNullOrEmpty(s) || symbols.Exists(x => x.sym == s)) continue;
                    symbols.Add((s, d.weight));
                }
            if (symbols.Count == 0)
            {
                string name = field.displayName ?? field.id ?? "";
                return name.Length <= 2 ? name : name.Substring(0, 2);
            }
            symbols.Sort((a, b) => b.weight.CompareTo(a.weight));
            return symbols.Count == 1 ? symbols[0].sym : symbols[0].sym + " " + symbols[1].sym;
        }

        // ── Labels ───────────────────────────────────────────────────────────

        /// <summary>
        /// Adds a label child to a belt item visual (or returns the one it has). The caller places and turns it each
        /// frame (<see cref="PlaceBeltLabel"/>), since many item visuals spin in their own space.
        /// </summary>
        public static Transform AttachBelt(GameObject visual, string symbol)
        {
            if (visual == null || string.IsNullOrEmpty(symbol)) return null;
            var existing = visual.transform.Find(ChildName);
            if (existing != null) return existing;
            var tmp = Create(visual.transform, RichText(symbol), BeltFontSize);
            return tmp != null ? tmp.transform : null;
        }

        /// <summary>Puts a belt label above its item, facing the camera.</summary>
        public static void PlaceBeltLabel(Transform label, Vector3 itemPosition, float cellSize, Transform cam)
        {
            if (label == null) return;
            var pos = itemPosition + Vector3.up * (BeltLift * cellSize);
            label.position = pos;
            if (cam != null) label.rotation = Quaternion.LookRotation(pos - cam.position, Vector3.up);
            // Same size on every item: icon tiles are scaled down and stream stacks up, the label is not.
            float parentScale = label.parent != null ? label.parent.lossyScale.x : 1f;
            label.localScale = Vector3.one * (parentScale > 1e-4f ? 1f / parentScale : 1f);
        }

        /// <summary>
        /// Paints a field's symbols flat on its tile: <paramref name="fieldObject"/> is the field's GameObject (its
        /// position is the cell centre, 0.5 up), so the label moves and hides with the field.
        /// </summary>
        public static Transform AttachField(GameObject fieldObject, FieldSO field, float cellSize)
        {
            if (fieldObject == null || field == null) return null;
            var existing = fieldObject.transform.Find(ChildName);
            if (existing != null) return existing;
            var tmp = Create(fieldObject.transform, RichText(FieldText(field)), FieldFontSize * cellSize);
            if (tmp == null) return null;
            var t = tmp.transform;
            t.position = new Vector3(fieldObject.transform.position.x, 0.06f, fieldObject.transform.position.z);
            t.rotation = Quaternion.Euler(90f, 0f, 0f);   // flat, reading upright from the default camera
            return t;
        }

        /// <summary>Removes the label child of <paramref name="host"/>, if any.</summary>
        public static void Remove(GameObject host)
        {
            if (host == null) return;
            var t = host.transform.Find(ChildName);
            if (t == null) return;
            if (Application.isPlaying) Object.Destroy(t.gameObject); else Object.DestroyImmediate(t.gameObject);
        }

        static TextMeshPro Create(Transform parent, string richText, float fontSize)
        {
            var font = TMP_Settings.defaultFontAsset;
            if (font == null)
            {
                GameLogger.Warning("[ItemLabels] No default TMP font; colour-blind labels are off.");
                return null;
            }
            var go = new GameObject(ChildName);
            go.transform.SetParent(parent, worldPositionStays: false);
            var tmp = go.AddComponent<TextMeshPro>();
            tmp.font               = font;
            tmp.fontSharedMaterial = SharedMaterial(font);
            tmp.richText           = true;
            tmp.text               = richText;
            tmp.fontSize           = fontSize;
            tmp.fontStyle          = FontStyles.Bold;
            tmp.color              = Color.white;
            tmp.alignment          = TextAlignmentOptions.Center;
            tmp.textWrappingMode   = TextWrappingModes.NoWrap;
            tmp.overflowMode       = TextOverflowModes.Overflow;
            tmp.rectTransform.sizeDelta = new Vector2(2f, 0.5f);
            var r = tmp.GetComponent<MeshRenderer>();
            if (r != null)
            {
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows    = false;
            }
            return tmp;
        }

        /// <summary>One material for every label: the font's, with a dark outline, drawn after the belt items.</summary>
        static Material SharedMaterial(TMP_FontAsset font)
        {
            if (s_Material != null) return s_Material;
            s_Material = new Material(font.material) { name = "ItemLabel (outline)", renderQueue = LabelQueue };
            s_Material.EnableKeyword(ShaderUtilities.Keyword_Outline);
            s_Material.SetFloat(ShaderUtilities.ID_OutlineWidth, 0.3f);
            s_Material.SetColor(ShaderUtilities.ID_OutlineColor, new Color(0.02f, 0.03f, 0.06f, 1f));
            s_Material.SetFloat(ShaderUtilities.ID_FaceDilate, 0.1f);
            return s_Material;
        }
    }
}

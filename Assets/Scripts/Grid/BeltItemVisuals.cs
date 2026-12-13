using System;
using System.Collections.Generic;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Animated 3D belt visuals for particles and atoms. Any other item keeps its camera-facing icon tile on
    /// the belt (<see cref="ConveyorVisualizer"/>).
    ///
    /// <list type="bullet">
    /// <item>electron: a soft teal cloud around a bright core (<c>ElectronCloud</c> shader)</item>
    /// <item>up / down quark: a glossy bead that shakes and squashes ("unstable")</item>
    /// <item>proton / neutron: a solid shell that turns see-through for a moment every few seconds,
    /// showing its quarks (uud / udd) joined by gluon strings and circling inside</item>
    /// <item>alpha: a bare 2p + 2n nucleus in a violet halo; beta: a bright electron with a comet tail;
    /// neutrino: a tiny point whose halo swells and fades; gamma: a yellow-white wave packet in a glow</item>
    /// <item>every element and isotope (<see cref="AtomStructure"/>): a nucleus, one faint ring per electron
    /// shell and the outer electrons orbiting on the outer ring; noble gases glow, radioactive ones spark</item>
    /// <item>every molecule with a structure (<see cref="BeltMoleculeData"/>): an energy construct (2026-11-29), one
    /// glowing nucleus in its element colour plus one shell ring per atom, joined by bond sticks (ionic contacts as
    /// dashed glows)</item>
    /// <item>Chemistry's feedstocks (<see cref="Feedstocks"/>): graphite / sulfur / phosphorus are the Physics atoms,
    /// the gases are two Physics atoms bonded</item>
    /// <item>Biology's products, Protein to Early Humans (<see cref="BioItemVisuals"/>): small soft living things
    /// drawn with the buildings' SoftBody shader; the animals swim head first</item>
    /// <item>Metallurgy's 16 items (<see cref="MetalItemVisuals"/>, 2026-12-07): ores and metal samples in the
    /// "Forge glow" look; products glow white-hot beside a forge and cool along the belt</item>
    /// </list>
    ///
    /// All motion is in the shaders, keyed off each item's world position, so a visual has no
    /// per-instance state: it can be pooled and reused for any item of the same id. Meshes and
    /// materials are shared statics, created on first use.
    /// </summary>
    public static class BeltItemVisuals
    {
        public static readonly Color UpQuark      = Hex(0xFF6B35);
        public static readonly Color DownQuark    = Hex(0x6E7BFF);
        public static readonly Color Electron     = Hex(0x4ECDC4);
        public static readonly Color ElectronCore = Hex(0xE8FFFD);
        public static readonly Color Proton       = Hex(0xD2A8FF);
        public static readonly Color Neutron      = Hex(0xC9D6E3);   // pale silver-blue (2026-11-29; grey read as dead among glows)
        public static readonly Color Gluon        = Hex(0xF2E86D);
        public static readonly Color ShellRing    = Hex(0x9FE8E1);
        public static readonly Color NobleGlow    = Hex(0xC9F7FF);
        public static readonly Color DecaySpark   = Hex(0xE6FF7A);
        public static readonly Color GammaWave    = Hex(0xFFF3B0);
        public static readonly Color GammaGlow    = Hex(0xFFE27A);
        public static readonly Color NeutrinoHalo = Hex(0xDDE6FF);

        /// <summary>How <see cref="ConveyorVisualizer"/> turns an item's visual each frame.</summary>
        public enum Facing
        {
            /// <summary>Left alone: round particles that animate in their own space.</summary>
            Fixed,
            /// <summary>Turned to face the camera (icon tiles, atoms: their rings are built facing the viewer).</summary>
            Camera,
            /// <summary>Local +Z along the item's direction of travel (a comet tail, a wave packet).</summary>
            AlongBelt,
        }

        /// <summary>Belt item diameter in tiles (an icon tile is 0.4).</summary>
        public const float ItemSize  = 0.36f;
        public const float QuarkSize = 0.14f;
        public const float CoreSize  = 0.05f;

        private const string ParticleShader = "MobileIdleBuilder/BeltParticle";
        private const string EnergyShader   = "MobileIdleBuilder/EnergyGlow";
        private const string CloudShader    = "MobileIdleBuilder/ElectronCloud";

        // Draw after the belt lattice (ConveyorField is Transparent+50).
        private const int TransparentQueue = 3100;

        // Energy-construct particles (2026-11-29, scripts/physics_energy/mockup_particles.py): light, not beads.
        private static readonly Dictionary<string, Func<Transform, GameObject>> s_Factories = new()
        {
            { "electron",       BuildElectron },
            { "up_quark",       p => BuildQuark(p, "up_quark",   UpQuark,   0.05f,  1f) },
            { "down_quark",     p => BuildQuark(p, "down_quark", DownQuark, 0.042f, -1f) },
            { "proton",         p => BuildNucleon(p, "proton",  Proton,  UpQuark, UpQuark, DownQuark) },
            { "neutron",        p => BuildNucleon(p, "neutron", ColorBlindPalette.Neutron(Neutron), UpQuark, DownQuark, DownQuark) },
            { "alpha_particle", BuildAlpha },
            { "beta_particle",  BuildBeta },
            { "neutrino",       BuildNeutrino },
            { "gamma_photon",   BuildGamma },
        };

        // Particles face the camera (their glows and rings are drawn in the view plane) except the two that point
        // along their travel.
        private static readonly Dictionary<string, Facing> s_Facing = new()
        {
            { "beta_particle",  Facing.AlongBelt },
            { "gamma_photon",   Facing.AlongBelt },
        };

        private static Material s_FrostMat;
        private static Material s_GlowMat, s_QuarkGlowMat, s_SpinGlowMat, s_OrbitGlowMat, s_SparkGlowMat,
                                s_BreatheGlowMat, s_NeutrinoGlowMat, s_AlphaGlowMat;
        // Atom meshes depend only on Z (and N for light nuclei), so they are shared by every item of an element.
        private static readonly Dictionary<string, Mesh> s_Meshes = new();

        /// <summary>The item ids that get a 3D belt visual.</summary>
        public static IEnumerable<string> RegisteredIds => s_Factories.Keys;

        /// <summary>True when <paramref name="itemId"/> is a registered particle with a 3D belt visual.</summary>
        public static bool Has(string itemId) => itemId != null && s_Factories.ContainsKey(itemId);

        /// <summary>True for an element or isotope: drawn as an atom.</summary>
        public static bool IsAtom(ItemSO item) =>
            item != null && item.atomicNumber > 0 &&
            (item.category == ItemCategory.Element || item.category == ItemCategory.Isotope);

        /// <summary>True for a molecule with a structure (<see cref="BeltMoleculeData"/>), drawn as an energy molecule.</summary>
        public static bool IsMolecule(ItemSO item) => item != null && !IsAtom(item) && BeltMoleculeData.Has(item.id);

        /// <summary>
        /// Chemistry's mined feedstocks (2026-11-27), drawn from the Physics atoms: graphite is the carbon atom; the
        /// gases are two atoms bonded as they really are (H-H single, O=O double, N≡N triple). Values: Z, neutrons
        /// of the common isotope, atoms (1 or 2), bond order.
        /// </summary>
        internal static readonly Dictionary<string, (int z, int neutrons, int atoms, int bonds)> Feedstocks = new()
        {
            { "graphite",     (6, 6, 1, 0) },
            { "hydrogen_gas", (1, 0, 2, 1) },
            { "oxygen_gas",   (8, 8, 2, 2) },
            { "nitrogen_gas", (7, 7, 2, 3) },
            { "native_sulfur",  (16, 16, 1, 0) },   // 2026-11-29: the mined elements are their Physics atoms
            { "red_phosphorus", (15, 16, 1, 0) },
        };

        /// <summary>True for a Chemistry feedstock drawn as an atom or a diatomic molecule (<see cref="Feedstocks"/>).</summary>
        public static bool IsFeedstock(ItemSO item) => item != null && Feedstocks.ContainsKey(item.id);

        /// <summary>True when <paramref name="item"/> gets a 3D belt visual (a registered particle, an atom or a molecule).</summary>
        public static bool Has(ItemSO item) =>
            item != null && (Has(item.id) || IsAtom(item) || IsMolecule(item) || IsFeedstock(item) || BioItemVisuals.Has(item.id)
                             || MetalItemVisuals.Has(item.id));

        /// <summary>How the visual for <paramref name="item"/> should be turned each frame.</summary>
        public static Facing FacingOf(ItemSO item)
        {
            if (item == null) return Facing.Camera;
            if (Has(item.id)) return s_Facing.TryGetValue(item.id, out var f) ? f : Facing.Camera;
            if (BioItemVisuals.Has(item.id)) return BioItemVisuals.FacingOf(item.id);
            if (MetalItemVisuals.Has(item.id)) return Facing.Camera;   // baked in the mockup camera's frame
            return Facing.Camera;   // atoms, molecules (their shell rings are built facing the viewer) and icon tiles
        }

        /// <summary>
        /// Builds the 3D visual for <paramref name="itemId"/> under <paramref name="parent"/>, or returns null
        /// when the id isn't registered or a shader is missing (the caller then uses the icon tile).
        /// </summary>
        public static GameObject TryCreate(string itemId, Transform parent)
        {
            if (!Has(itemId)) return null;
            if (Shader.Find(EnergyShader) == null)
            {
                GameLogger.Warning($"[BeltItemVisuals] Shader '{EnergyShader}' missing; '{itemId}' falls back to its icon tile.");
                return null;
            }
            return s_Factories[itemId](parent);
        }

        /// <summary>
        /// Builds the 3D visual for <paramref name="item"/>: a registered particle by id, otherwise an atom for
        /// any element or isotope. Null when it has none or a shader is missing (the caller uses the icon tile).
        /// </summary>
        public static GameObject TryCreate(ItemSO item, Transform parent)
        {
            if (item == null) return null;
            if (Has(item.id)) return TryCreate(item.id, parent);
            if (BioItemVisuals.Has(item.id)) return BioItemVisuals.TryCreate(item.id, parent);
            // Metallurgy's look wins over the molecule look silica and iron oxide had (2026-12-07).
            if (MetalItemVisuals.Has(item.id)) return MetalItemVisuals.TryCreate(item.id, parent);
            bool feedstock = IsFeedstock(item);
            bool atom = !feedstock && IsAtom(item), molecule = !feedstock && !atom && IsMolecule(item);
            if (!feedstock && !atom && !molecule) return null;
            bool needsEnergy = feedstock || atom || molecule;
            bool needsParticle = feedstock || molecule;   // bond sticks
            if ((needsEnergy && Shader.Find(EnergyShader) == null) ||
                (needsParticle && (Shader.Find(ParticleShader) == null || Shader.Find(CloudShader) == null)))
            {
                GameLogger.Warning($"[BeltItemVisuals] Shaders missing; '{item.id}' falls back to its icon tile.");
                return null;
            }
            if (feedstock) return BuildFeedstock(parent, item.id);
            int marks = item.category == ItemCategory.Isotope
                ? AtomStructure.IsotopeMarks(item.atomicNumber, item.atomicMass) : 0;
            return atom
                ? BuildAtom(parent, item.id, item.atomicNumber, AtomStructure.NeutronCount(item.atomicNumber, item.atomicMass),
                            item.isRadioactive, marks)
                : BuildMolecule(parent, item.id);
        }

        /// <summary>Atomic number of each element symbol used in <c>BeltMolecules.json</c>.</summary>
        internal static readonly Dictionary<string, int> SymbolZ = new()
        {
            { "H", 1 }, { "C", 6 }, { "N", 7 }, { "O", 8 }, { "F", 9 }, { "Na", 11 }, { "Si", 14 }, { "P", 15 },
            { "S", 16 }, { "Cl", 17 }, { "K", 19 }, { "Ca", 20 }, { "Fe", 26 }, { "Ni", 28 }, { "U", 92 },
        };

        /// <summary>
        /// Shell-ring radius (Angstrom) of an atom in a molecule: H's single shell is small, every further period a
        /// little wider. Sized so covalent partners' rings overlap a little (a shared pair, as in the diatomic gases)
        /// while ions in a lattice stay apart.
        /// </summary>
        /// <summary>Tiles per Angstrom cap for small energy molecules (bigger than ball-and-stick: a ring is drawn round each atom).</summary>
        internal const float MoleculeMaxScale = 0.13f;

        internal static float MoleculeShellRadius(int period) => period <= 1 ? 0.5f : 0.68f + 0.1f * (period - 2);

        /// <summary>
        /// An energy molecule (2026-11-29, user-approved "simplified bonded atoms"): every atom is a glowing nucleus
        /// in its element colour (the molecule-icon palette) inside one electron-teal shell ring, and covalent bonds
        /// are the diatomic gases' sticks, one per shared pair. Ionic contacts (bond order 0) are faint dashed glows.
        /// Built facing local -Z like an atom; <see cref="ConveyorVisualizer"/> turns it to the camera.
        /// </summary>
        internal static GameObject BuildMolecule(Transform parent, string id)
        {
            var st = BeltMoleculeData.Get(id);
            if (st == null || st.positions.Length == 0) return null;
            int n = st.positions.Length;

            var ringA = new float[n];
            float extent = 0f;
            for (int i = 0; i < n; i++)
            {
                int z = SymbolZ.TryGetValue(st.symbols[i], out var zz) ? zz : 6;
                ringA[i] = MoleculeShellRadius(AtomStructure.Config(z).period);
                extent = Mathf.Max(extent, st.positions[i].magnitude + ringA[i]);
            }
            float scale = extent > 0f
                ? Mathf.Min(MoleculeMaxScale, BeltMoleculeData.FitRadius / extent)
                : MoleculeMaxScale;
            float k = Mathf.Min(1f, scale / BeltMoleculeData.MaxScale);   // 1 for small molecules, less for big ones
            var pos = new Vector3[n];
            for (int i = 0; i < n; i++) pos[i] = st.positions[i] * scale;
            // Crowded molecules: dim each atom's halo so overlapping glows don't burn out.
            float crowd = Mathf.Clamp(6f / n, 0.45f, 1f);

            var root = Root(parent, id);
            StructureParts.AddMesh("Nuclei", root.transform, CachedMesh($"energy_molecule_nuclei_{id}", () =>
            {
                var b = new EnergyMeshBuilder();
                for (int i = 0; i < n; i++)
                {
                    float core = Mathf.Max(0.012f, ringA[i] * scale * 0.36f);
                    b.Card(pos[i], core * 3.4f, EnergyMeshBuilder.Heat(st.colors[i], 0.1f), 0.42f * crowd);
                    b.Orb(pos[i], core, st.colors[i], 0.45f, 2.0f);
                }
                return b.ToMesh($"MoleculeNuclei_{id}");
            }), BreatheGlowMaterial(), Vector3.zero);

            StructureParts.AddMesh("Shells", root.transform, CachedMesh($"energy_molecule_shells_{id}", () =>
            {
                var b = new EnergyMeshBuilder();
                float width = Mathf.Clamp(0.016f * k, 0.008f, 0.016f);
                for (int i = 0; i < n; i++)
                    b.Ring(pos[i], ringA[i] * scale, Toward, Electron, width, 0.15f, 0.42f * Mathf.Lerp(0.75f, 1f, crowd), 40);
                foreach (var (ia, ib, order) in st.bonds)
                {
                    if (order != 0) continue;
                    // Ionic contact: short dashes across the gap between the two shells.
                    var d = pos[ib] - pos[ia];
                    float len = d.magnitude;
                    if (len < 1e-5f) continue;
                    var dir = d / len;
                    float from = ringA[ia] * scale, to = len - ringA[ib] * scale;
                    const int dashes = 3;
                    float step = (to - from) / dashes;
                    for (int q = 0; q < dashes; q++)
                    {
                        var p0 = pos[ia] + dir * (from + step * (q + 0.2f));
                        var p1 = pos[ia] + dir * (from + step * (q + 0.8f));
                        b.Path(new[] { p0, p1 }, width * 0.9f, Electron, 0.3f, 0.3f, 0.6f, 0.6f, taper: false);
                    }
                }
                return b.ToMesh($"MoleculeShells_{id}");
            }), GlowMaterial(), Vector3.zero);

            bool anyCovalent = false;
            foreach (var bond in st.bonds) anyCovalent |= bond.order > 0;
            if (anyCovalent)
                StructureParts.AddMesh("Bonds", root.transform, CachedMesh($"energy_molecule_bonds_{id}", () =>
                {
                    var b = new BeltParticleMeshes.Builder();
                    var color = ToShaderSpace(Electron);
                    float radius = BondRadius * Mathf.Clamp(k, 0.6f, 1f);
                    float gap = BondGap * Mathf.Clamp(k, 0.5f, 0.8f);
                    foreach (var (ia, ib, order) in st.bonds)
                        if (order > 0) AddBondSticks(b, pos[ia], pos[ib], order, radius, gap, color);
                    return b.ToMesh($"MoleculeBonds_{id}");
                }), BondMaterial(), Vector3.zero);
            return root;
        }

        /// <summary>
        /// <paramref name="order"/> parallel sticks from <paramref name="a"/> to <paramref name="c"/>, spread
        /// <paramref name="gap"/> apart across the view (one per shared electron pair).
        /// </summary>
        internal static void AddBondSticks(BeltParticleMeshes.Builder b, Vector3 a, Vector3 c, int order, float radius,
                                           float gap, Color color)
        {
            order = Mathf.Clamp(order, 1, 3);
            var side = Vector3.Cross(c - a, Toward);
            side = side.sqrMagnitude > 1e-10f ? side.normalized : Vector3.up;
            for (int q = 0; q < order; q++)
            {
                var off = side * ((q - (order - 1) * 0.5f) * gap);
                b.Tube(a + off, c + off, radius, color, 1f, 2f, 0f, 1f, 6);
            }
        }

        // Diatomic gases: the two atoms' outer shells overlap by this much of a ring radius (a covalent bond shares
        // electrons), and the pair is shrunk to fit a stream slot.
        internal const float DiatomicSpacing = 1.4f;    // nucleus-to-nucleus distance, in outer ring radii
        internal const float DiatomicWidth   = 0.40f;   // the whole pair, outer ring to outer ring, in tiles
        internal const float BondRadius      = 0.009f;
        internal const float BondGap         = 0.03f;   // between the parallel sticks of a double / triple bond (reads at belt size)

        /// <summary>
        /// A Chemistry feedstock (<see cref="Feedstocks"/>): one Physics atom (graphite), or two side by side, their
        /// outer shells overlapping, joined by one electron-coloured stick per shared pair. Built facing local -Z like
        /// an atom, so <see cref="ConveyorVisualizer"/> turns it to the camera and the pair reads side by side.
        /// </summary>
        internal static GameObject BuildFeedstock(Transform parent, string id)
        {
            if (!Feedstocks.TryGetValue(id, out var f)) return null;
            if (f.atoms <= 1) return BuildAtom(parent, id, f.z, f.neutrons, radioactive: false);

            var root = Root(parent, id);
            var cfg     = AtomStructure.Config(f.z);
            float ring  = EnergyShellRadius(cfg.period - 1, cfg.period);
            float apart = ring * DiatomicSpacing;
            float scale = DiatomicWidth / (apart + 2f * ring);
            float half  = apart * 0.5f * scale;

            for (int side = 0; side < 2; side++)
            {
                var atom = BuildAtom(root.transform, $"{id}_atom{side}", f.z, f.neutrons, radioactive: false);
                atom.transform.localPosition = new Vector3(side == 0 ? -half : half, 0f, 0f);
                atom.transform.localScale    = Vector3.one * scale;
            }
            StructureParts.AddMesh("Bonds", root.transform,
                CachedMesh($"bonds_{id}", () => BondMesh(f.bonds, half, ToShaderSpace(Electron))),
                BondMaterial(), Vector3.zero);
            return root;
        }

        /// <summary>
        /// <paramref name="order"/> parallel sticks between the two nuclei at x = -half and x = +half, spread
        /// <see cref="BondGap"/> apart in Y (one per shared electron pair).
        /// </summary>
        internal static Mesh BondMesh(int order, float half, Color color)
        {
            var b = new BeltParticleMeshes.Builder();
            AddBondSticks(b, new Vector3(-half, 0f, 0f), new Vector3(half, 0f, 0f), order, BondRadius, BondGap, color);
            return b.ToMesh($"Bonds_{Mathf.Clamp(order, 1, 3)}");
        }

        private static Material s_BondMat;

        private static Material BondMaterial()
        {
            if (s_BondMat != null) return s_BondMat;
            s_BondMat = NewParticleMaterial(Color.white);   // colour comes from the mesh
            s_BondMat.SetFloat("_PhaseSpin", 0f);           // stays between the two atoms
            s_BondMat.SetFloat("_Emission", 0.6f);
            return s_BondMat;
        }

        // ----------------------------------------------------------------
        // Stream stacks: a glow in the stack's colour (StreamStackRules.StackColor)
        // ----------------------------------------------------------------

        private const string StackAuraName = "StackAura";
        internal const float StackAuraRadius = 0.21f;
        private static readonly Material[] s_StackAuraMats = new Material[StreamStackRules.Max + 1];

        /// <summary>
        /// Shows the glow for a stream stack of <paramref name="quantity"/> around <paramref name="visual"/> (any item
        /// visual: particle, atom, molecule or icon tile), or hides it for one unit. <paramref name="rootScale"/> is the
        /// visual's own size before stack scaling, so the glow is the same size around every kind of item.
        /// </summary>
        public static void SetStackAura(GameObject visual, int quantity, float rootScale = 1f)
        {
            if (visual == null) return;
            var existing = visual.transform.Find(StackAuraName);
            int q = StreamStackRules.Clamp(quantity);
            if (q <= 1)
            {
                if (existing != null && existing.gameObject.activeSelf) existing.gameObject.SetActive(false);
                return;
            }
            if (Shader.Find(CloudShader) == null) return;
            var mat = StackAuraMaterial(q);
            if (existing == null)
            {
                existing = StructureParts.AddMesh(StackAuraName, visual.transform,
                    CachedMesh("stack_aura", () => BeltParticleMeshes.ElectronCloud(1, 0f, StackAuraRadius, StackAuraRadius, 1)),
                    mat, Vector3.zero);
            }
            var r = existing.GetComponent<MeshRenderer>();
            if (r != null && r.sharedMaterial != mat) r.sharedMaterial = mat;
            existing.localScale = Vector3.one / Mathf.Max(0.01f, rootScale);
            if (!existing.gameObject.activeSelf) existing.gameObject.SetActive(true);
        }

        private static Material StackAuraMaterial(int quantity)
        {
            ref var cache = ref s_StackAuraMats[quantity];
            return CloudMaterial(ref cache, StreamStackRules.StackColor(quantity), 0.45f, 0.12f, 1.6f);
        }

        // ----------------------------------------------------------------
        // Builders
        // ----------------------------------------------------------------

        private static GameObject Root(Transform parent, string id)
        {
            var root = new GameObject($"BeltParticle_{id}");
            root.transform.SetParent(parent, worldPositionStays: false);
            return root;
        }

        // ---- Energy-construct particles. Built in view space (x right, y up, -z toward the camera), since the
        // ---- visualizer turns them to face it; beta and gamma point along local +Z (their travel).

        private static readonly Vector3 Toward = Vector3.back;   // the camera, in a camera-facing item's space

        /// <summary>An unstable quark: a hot core with three whipping tendrils (up curls one way, down the other).</summary>
        private static GameObject BuildQuark(Transform parent, string id, Color color, float size, float curl)
        {
            var root = Root(parent, id);
            var mesh = CachedMesh($"energy_{id}", () =>
            {
                var b = new EnergyMeshBuilder();
                for (int k = 0; k < 3; k++)
                {
                    float a0 = k * 2f * Mathf.PI / 3f + (AtomStructure.Hash01(k * 7 + (curl > 0 ? 1 : 2)) - 0.5f) * 0.8f;
                    var pts = new List<Vector3>(12);
                    for (int j = 0; j < 12; j++)
                    {
                        float s = j / 11f;
                        float a = a0 + curl * 1.6f * s;
                        float r = size * (0.3f + 1.5f * s);
                        pts.Add(new Vector3(r * Mathf.Cos(a), 0.01f * s, r * Mathf.Sin(a)));   // in the spin plane
                    }
                    b.Path(pts, size * 0.55f, color, 0.5f, 0.1f, 0.95f, 0.05f);
                }
                b.Orb(Vector3.zero, size, color, 0.55f, 2.8f);
                return b.ToMesh($"Quark_{id}");
            });
            // The tendrils whirl in the view plane: the parent turns local Y toward the camera, the shader spins about it.
            var whirl = new GameObject("Whirl");
            whirl.transform.SetParent(root.transform, worldPositionStays: false);
            whirl.transform.localRotation = Quaternion.FromToRotation(Vector3.up, Toward);
            StructureParts.AddMesh("Quark", whirl.transform, mesh, QuarkGlowMaterial(), Vector3.zero);
            return root;
        }

        /// <summary>A nucleon: a skin of light (rim + faint fill) holding its three quarks, tied by gluon threads.</summary>
        private static GameObject BuildNucleon(Transform parent, string id, Color shell, Color q0, Color q1, Color q2)
        {
            const float R = 0.13f;
            var root = Root(parent, id);
            StructureParts.AddMesh("Shell", root.transform, CachedMesh($"energy_shell_{id}{ColorBlindPalette.Key}", () =>
            {
                var b = new EnergyMeshBuilder();
                b.Card(Vector3.zero, R * 2f, EnergyMeshBuilder.Heat(shell, 0.1f), 0.18f);
                b.Ring(Vector3.zero, R, Toward, shell, R * 0.22f, 0.35f, 0.85f);
                return b.ToMesh($"Shell_{id}");
            }), GlowMaterial(), Vector3.zero);

            // The quarks circle inside: their parent turns local Y toward the camera and the shader spins about it.
            var spin = new GameObject("Quarks");
            spin.transform.SetParent(root.transform, worldPositionStays: false);
            spin.transform.localRotation = Quaternion.FromToRotation(Vector3.up, Toward);
            StructureParts.AddMesh("Core", spin.transform, CachedMesh($"energy_quarks_{id}", () =>
            {
                var b = new EnergyMeshBuilder();
                var cols = new[] { q0, q1, q2 };
                var pos = new Vector3[3];
                for (int k = 0; k < 3; k++)
                {
                    float a = Mathf.PI / 2f + k * 2f * Mathf.PI / 3f;
                    pos[k] = new Vector3(0.45f * R * Mathf.Cos(a), 0f, 0.45f * R * Mathf.Sin(a));
                }
                for (int k = 0; k < 3; k++)
                    b.Path(new[] { pos[k], pos[(k + 1) % 3] }, R * 0.12f, Gluon, 0.3f, 0.3f, 0.8f, 0.8f, taper: false);
                for (int k = 0; k < 3; k++) b.Orb(pos[k], R * 0.32f, cols[k], 0.5f, 2f);
                return b.ToMesh($"Quarks_{id}");
            }), SpinGlowMaterial(), Vector3.zero);
            return root;
        }

        /// <summary>An electron: a teal glow wrapped in three loose orbit loops around a bright core.</summary>
        private static GameObject BuildElectron(Transform parent)
        {
            var root = Root(parent, "electron");
            var loops = new GameObject("Loops");
            loops.transform.SetParent(root.transform, worldPositionStays: false);
            loops.transform.localRotation = Quaternion.FromToRotation(Vector3.up, Toward);
            StructureParts.AddMesh("Cloud", loops.transform, CachedMesh("energy_electron_loops", () =>
            {
                var b = new EnergyMeshBuilder();
                var tilts = new[] { Vector3.up, Quaternion.Euler(55f, 0f, 30f) * Vector3.up, Quaternion.Euler(-55f, 0f, -30f) * Vector3.up };
                var radii = new[] { 0.09f, 0.1f, 0.1f };
                for (int k = 0; k < 3; k++)
                    b.Ring(Vector3.zero, radii[k], tilts[k], Electron, 0.018f, 0.2f, 0.45f, 40, 0.05f + 0.3f * k, 0.75f + 0.3f * k);
                return b.ToMesh("ElectronLoops");
            }), SpinGlowMaterial(), Vector3.zero);
            StructureParts.AddMesh("Core", root.transform, CachedMesh("energy_electron_core", () =>
            {
                var b = new EnergyMeshBuilder();
                b.Card(Vector3.zero, 0.32f, EnergyMeshBuilder.Heat(Electron, 0.1f), 0.35f);
                b.Orb(Vector3.zero, 0.05f, ElectronCore, 0.6f, 2.6f);
                return b.ToMesh("ElectronCore");
            }), BreatheGlowMaterial(), Vector3.zero);
            return root;
        }

        private static GameObject BuildAlpha(Transform parent)
        {
            var root = Root(parent, "alpha_particle");
            StructureParts.AddMesh("Nucleus", root.transform, CachedMesh($"energy_alpha{ColorBlindPalette.Key}", () =>
            {
                var b = new EnergyMeshBuilder();
                b.Card(Vector3.zero, 0.4f, EnergyMeshBuilder.Heat(Proton, 0.1f), 0.25f);
                var spots = new[] { new Vector2(-0.045f, 0.045f), new Vector2(0.045f, -0.045f), new Vector2(0.045f, 0.045f), new Vector2(-0.045f, -0.045f) };
                var neutron = ColorBlindPalette.Neutron(Neutron);
                var cols = new[] { Proton, Proton, neutron, neutron };
                for (int k = 0; k < 4; k++)
                {
                    var c = new Vector3(spots[k].x, spots[k].y, 0f);
                    b.Card(c, 0.1f, EnergyMeshBuilder.Heat(cols[k], 0.1f), 0.18f);
                    b.Ring(c, 0.05f, Toward, cols[k], 0.011f, 0.35f, 0.85f, 32);
                    b.Orb(c + new Vector3(0f, 0f, -0.005f), 0.022f, cols[k], 0.5f, 1.6f);
                }
                return b.ToMesh("Alpha");
            }), AlphaGlowMaterial(), Vector3.zero);
            return root;
        }

        /// <summary>A beta electron: a bright core with a shimmering teal comet tail trailing upstream (-Z).</summary>
        private static GameObject BuildBeta(Transform parent)
        {
            var root = Root(parent, "beta_particle");
            StructureParts.AddMesh("Comet", root.transform, CachedMesh("energy_beta", () =>
            {
                var b = new EnergyMeshBuilder();
                var pts = new List<Vector3>(21);
                for (int j = 0; j <= 20; j++)
                {
                    float s = j / 20f;
                    pts.Add(new Vector3(0f, 0.012f * Mathf.Sin(s * 9f), -0.2f + 0.2f * s));
                }
                b.Path(pts, 0.05f, Electron, 0f, 0.7f, 0.05f, 0.95f, taper: false, flowSpeed: 2f, flowWaves: 2f);
                b.Orb(Vector3.zero, 0.05f, ElectronCore, 0.7f, 2.6f);
                return b.ToMesh("Beta");
            }), GlowMaterial(), Vector3.zero);
            return root;
        }

        private static GameObject BuildNeutrino(Transform parent)
        {
            var root = Root(parent, "neutrino");
            StructureParts.AddMesh("Ripple", root.transform, CachedMesh("energy_neutrino", () =>
            {
                var b = new EnergyMeshBuilder();
                b.Ring(Vector3.zero, 0.06f, Toward, NeutrinoHalo, 0.008f, 0.4f, 0.5f, 40);
                b.Ring(Vector3.zero, 0.1f, Toward, NeutrinoHalo, 0.008f, 0.4f, 0.25f, 48);
                b.Ring(Vector3.zero, 0.14f, Toward, NeutrinoHalo, 0.008f, 0.4f, 0.1f, 56);
                b.Orb(Vector3.zero, 0.018f, Color.white, 0f, 3f, 0.9f);
                return b.ToMesh("Neutrino");
            }), NeutrinoGlowMaterial(), Vector3.zero);
            return root;
        }

        /// <summary>A gamma photon: a yellow helical wave packet along +Z in a warm glow.</summary>
        private static GameObject BuildGamma(Transform parent)
        {
            var root = Root(parent, "gamma_photon");
            StructureParts.AddMesh("Wave", root.transform, CachedMesh("energy_gamma", () =>
            {
                var b = new EnergyMeshBuilder();
                var pts = new List<Vector3>(60);
                for (int j = 0; j < 60; j++)
                {
                    float s = j / 59f;
                    float env = Mathf.Exp(-Mathf.Pow((s - 0.5f) / 0.22f, 2f));
                    float a = s * 2f * Mathf.PI * 4f;
                    pts.Add(new Vector3(0.04f * env * Mathf.Sin(a), 0.04f * env * Mathf.Cos(a), -0.17f + 0.34f * s));
                }
                b.Path(pts, 0.022f, GammaWave, 0.6f, 0.6f, 0.95f, 0.95f, flowSpeed: 1.5f, flowWaves: 3f);
                b.Card(Vector3.zero, 0.34f, EnergyMeshBuilder.Heat(GammaGlow, 0.2f), 0.3f);
                return b.ToMesh("Gamma");
            }), BreatheGlowMaterial(), Vector3.zero);
            return root;
        }

        // ---- Atoms (2026-11-29): the periodic table drawn in light. One ring per period, valence sparks on the
        // ---- outer ring, a lit arc for how full the d / f subshell is, regime-coloured nucleus, noble halo,
        // ---- decay sparks, isotope motes. See AtomStructure.Config.

        /// <summary>Ring radius of shell <paramref name="k"/> (0 = innermost) of an atom with <paramref name="period"/> rings.</summary>
        internal static float EnergyShellRadius(int k, int period)
        {
            const float inner = 0.085f, outer = 0.165f;
            if (period <= 1) return 0.11f;
            return inner + (outer - inner) * k / (period - 1);
        }

        /// <summary>Radius of an atom's nucleus glow (grows a little with Z).</summary>
        internal static float EnergyNucleusRadius(int z) => 0.026f + 0.02f * Mathf.Sqrt(Mathf.Clamp(z, 1, 118) / 118f);

        /// <summary>
        /// An atom. Built facing local -Z, which <see cref="ConveyorVisualizer"/> turns toward the camera.
        /// <paramref name="isotopeMarks"/>: neutrons more (+) / fewer (-) than the element (<see cref="AtomStructure.IsotopeMarks"/>).
        /// </summary>
        internal static GameObject BuildAtom(Transform parent, string id, int z, int neutrons, bool radioactive, int isotopeMarks = 0)
        {
            var root = Root(parent, id);
            var cfg = AtomStructure.Config(z);
            int period = Mathf.Max(1, cfg.period);
            float core = EnergyNucleusRadius(z);
            Color hue = ColorBlindPalette.Regime(z);          // colour-blind mode swaps the regime colours (p3)
            Color neutronMark = ColorBlindPalette.Neutron(Neutron);
            bool noble = AtomStructure.IsNoble(z);

            StructureParts.AddMesh("Nucleus", root.transform, CachedMesh($"energy_nucleus_{z}_{isotopeMarks}{ColorBlindPalette.Key}", () =>
            {
                var b = new EnergyMeshBuilder();
                b.Card(Vector3.zero, core * 4.5f, EnergyMeshBuilder.Heat(hue, 0.1f), 0.35f);
                b.Orb(Vector3.zero, core, hue, 0.55f, 2.2f);
                int k = Mathf.Abs(isotopeMarks);
                for (int i = 0; i < k; i++)
                {
                    var p = new Vector3(core * 1.9f, (i - (k - 1) * 0.5f) * core * 1.4f, -0.005f);
                    if (isotopeMarks > 0) b.Orb(p, core * 0.55f, neutronMark, 0.5f, 1.8f);
                    else b.Ring(p, core * 0.45f, Toward, neutronMark, core * 0.2f, 0.4f, 0.95f, 24);
                }
                return b.ToMesh($"Nucleus_{z}");
            }), BreatheGlowMaterial(), Vector3.zero);

            StructureParts.AddMesh("Shells", root.transform, CachedMesh($"energy_shells_{z}", () =>
            {
                var b = new EnergyMeshBuilder();
                int gauge = cfg.block == 'd' ? period - 2 : cfg.block == 'f' ? period - 3 : -1;
                for (int k = 0; k < period; k++)
                {
                    float r = EnergyShellRadius(k, period);
                    var n = AtomStructure.ShellNormal(z, k);
                    bool outer = k == period - 1;
                    if (outer && noble) continue;   // drawn as the noble halo
                    b.Ring(Vector3.zero, r, n, Electron, outer ? 0.016f : 0.012f, 0.15f, outer ? 0.55f : 0.35f);
                    if (k == gauge)
                    {
                        float frac = cfg.fill / (float)AtomStructure.BlockCapacity(cfg.block);
                        b.Ring(Vector3.zero, r, n, cfg.block == 'd' ? DGauge : Gluon, 0.018f, 0.4f, 0.85f, 48,
                               0.25f, 0.25f + frac);
                    }
                }
                return b.ToMesh($"Shells_{z}");
            }), GlowMaterial(), Vector3.zero);

            float outerR = EnergyShellRadius(period - 1, period);
            if (noble)
            {
                StructureParts.AddMesh("Glow", root.transform, CachedMesh($"energy_noble_{z}", () =>
                {
                    var b = new EnergyMeshBuilder();
                    b.Ring(Vector3.zero, outerR, AtomStructure.ShellNormal(z, period - 1), NobleGlow, 0.03f, 0.45f, 0.95f);
                    b.Card(Vector3.zero, outerR * 2.6f, EnergyMeshBuilder.Heat(NobleGlow, 0.2f), 0.18f);
                    return b.ToMesh($"Noble_{z}");
                }), BreatheGlowMaterial(), Vector3.zero);
            }
            else if (cfg.valence > 0)
            {
                // Valence electrons orbit in the outer ring's plane: their parent turns local Y onto the ring's
                // normal and the shader spins them about it.
                var orbit = new GameObject("Orbit");
                orbit.transform.SetParent(root.transform, worldPositionStays: false);
                orbit.transform.localRotation = Quaternion.FromToRotation(Vector3.up, AtomStructure.ShellNormal(z, period - 1));
                StructureParts.AddMesh("Electrons", orbit.transform, CachedMesh($"energy_valence_{cfg.valence}_{outerR:F4}", () =>
                {
                    var b = new EnergyMeshBuilder();
                    for (int e = 0; e < cfg.valence; e++)
                    {
                        float a = e * 2f * Mathf.PI / cfg.valence + 0.35f;
                        b.Orb(new Vector3(outerR * Mathf.Cos(a), 0f, outerR * Mathf.Sin(a)), 0.022f, ElectronCore, 0.6f, 2.4f);
                    }
                    return b.ToMesh($"Valence_{cfg.valence}");
                }), OrbitGlowMaterial(), Vector3.zero);
            }

            if (radioactive)
            {
                StructureParts.AddMesh("Sparks", root.transform, CachedMesh($"energy_sparks_{z}", () =>
                {
                    var b = new EnergyMeshBuilder();
                    for (int k = 0; k < 3; k++)
                    {
                        float a = AtomStructure.Hash01(z * 13 + k * 5) * 2f * Mathf.PI;
                        var d = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                        var p0 = d * (core * 1.5f);
                        var p1 = d * (core * 1.5f + 0.06f);
                        b.Path(new[] { p0, p1 }, 0.012f, DecaySpark, 0.6f, 0.2f, 0.95f, 0.1f, taper: false);
                        b.Orb(p1, 0.01f, DecaySpark, 0.6f, 2f, 0.8f);
                    }
                    return b.ToMesh($"Sparks_{z}");
                }), SparkGlowMaterial(), Vector3.zero);
            }
            return root;
        }

        /// <summary>The d-subshell fill arc (warm white); the f arc uses <see cref="Gluon"/>.</summary>
        public static readonly Color DGauge = Hex(0xFFE9C2);

        // ----------------------------------------------------------------
        // Shared meshes and materials
        // ----------------------------------------------------------------

        private static Mesh CachedMesh(string key, Func<Mesh> build)
        {
            if (!s_Meshes.TryGetValue(key, out var mesh) || mesh == null)
                s_Meshes[key] = mesh = build();
            return mesh;
        }

        private static Material NewParticleMaterial(Color color)
        {
            var mat = new Material(Shader.Find(ParticleShader));
            mat.SetColor("_BaseColor", color);
            // Approved look (2026-11-14, "D3" in the editor look test): glossy, lightly metallic.
            mat.SetFloat("_Metal", 0.4f);
            mat.SetFloat("_Gloss", 0.9f);
            mat.SetFloat("_TopLight", 0.2f);
            mat.SetFloat("_Saturation", 1.15f);
            return mat;
        }

        /// <summary>
        /// See-through particle material: alpha from the vertex colour, no fresnel rim, drawn after the belt. Keeps
        /// the mesh's own orientation (no random per-item turn).
        /// </summary>
        private static Material TransparentParticleMaterial(Color color)
        {
            var mat = NewParticleMaterial(color);
            mat.SetFloat("_PhaseSpin", 0f);
            mat.SetFloat("_RimAlpha", 0f);
            mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_ZWrite", 0f);
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.renderQueue = TransparentQueue;
            return mat;
        }

        /// <summary>Liquid hydrogen's droplet: a faint pale-blue bubble whose edge glows (frost).</summary>
        private static Material FrostMaterial()
        {
            if (s_FrostMat != null) return s_FrostMat;
            var frost = Hex(0xCDEBFF); frost.a = 0.2f;
            s_FrostMat = TransparentParticleMaterial(frost);
            s_FrostMat.SetFloat("_Metal", 0f);
            s_FrostMat.SetFloat("_Gloss", 0.6f);
            s_FrostMat.SetFloat("_RimGlow", 0.9f);
            return s_FrostMat;
        }

        // ---- EnergyGlow materials (shared by every pooled visual; motion lives in the shader) ----

        private static Material EnergyMaterial(ref Material cache, float intensity = 2.4f, float spin = 0f,
                                               float jitterAmp = 0f, float jitterFreq = 20f, float breathe = 0f,
                                               float breatheFreq = 0.8f, float flickerPeriod = 0f, float flickerOpen = 0.3f)
        {
            if (cache != null) return cache;
            cache = new Material(Shader.Find(EnergyShader)) { renderQueue = TransparentQueue };
            cache.SetFloat("_Intensity", intensity);
            cache.SetFloat("_SpinSpeed", spin);
            cache.SetFloat("_JitterAmp", jitterAmp);
            cache.SetFloat("_JitterFreq", jitterFreq);
            cache.SetFloat("_Breathe", breathe);
            cache.SetFloat("_BreatheFreq", breatheFreq);
            cache.SetFloat("_FlickerPeriod", flickerPeriod);
            cache.SetFloat("_FlickerOpen", flickerOpen);
            return cache;
        }

        private static Material GlowMaterial()        => EnergyMaterial(ref s_GlowMat);
        private static Material BreatheGlowMaterial() => EnergyMaterial(ref s_BreatheGlowMat, breathe: 0.12f, breatheFreq: 0.9f);
        private static Material QuarkGlowMaterial()   => EnergyMaterial(ref s_QuarkGlowMat, spin: 2.5f, jitterAmp: 0.012f, jitterFreq: 30f);
        private static Material SpinGlowMaterial()    => EnergyMaterial(ref s_SpinGlowMat, spin: 1.4f, jitterAmp: 0.003f, jitterFreq: 24f);
        private static Material OrbitGlowMaterial()   => EnergyMaterial(ref s_OrbitGlowMat, spin: 1.6f);
        private static Material SparkGlowMaterial()   => EnergyMaterial(ref s_SparkGlowMat, jitterAmp: 0.008f, jitterFreq: 18f,
                                                                       flickerPeriod: 0.9f, flickerOpen: 0.3f);
        // The bare nucleus shakes and breathes but never turns (its four bubbles are drawn in the view plane).
        private static Material AlphaGlowMaterial()   => EnergyMaterial(ref s_AlphaGlowMat, jitterAmp: 0.004f, jitterFreq: 22f,
                                                                       breathe: 0.1f, breatheFreq: 1.4f);
        private static Material NeutrinoGlowMaterial() => EnergyMaterial(ref s_NeutrinoGlowMat, breathe: 0.45f, breatheFreq: 2.2f);

        /// <summary>A soft additive halo (ElectronCloud shader) in <paramref name="color"/>: stack auras.</summary>
        private static Material CloudMaterial(ref Material cache, Color color, float intensity, float breathe, float breatheFreq)
        {
            if (cache != null) return cache;
            cache = new Material(Shader.Find(CloudShader)) { renderQueue = TransparentQueue };
            cache.SetColor("_BaseColor", color);
            cache.SetFloat("_Intensity", intensity);
            cache.SetFloat("_Breathe", breathe);
            cache.SetFloat("_BreatheFreq", breatheFreq);
            cache.SetFloat("_SwirlSpeed", 0.3f);
            cache.SetFloat("_WobbleAmp", 0f);
            return cache;
        }

        private static Color ToShaderSpace(Color c) =>
            QualitySettings.activeColorSpace == ColorSpace.Linear ? c.linear : c;

        private static Color Hex(int rgb) =>
            new Color(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, 1f);
    }
}

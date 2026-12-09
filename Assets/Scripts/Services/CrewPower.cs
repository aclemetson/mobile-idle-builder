using System;
using System.Collections.Generic;

namespace MobileIdleBuilder
{
    /// <summary>A power node of the crew world as the power rules see it: a coal power plant or a power pole, with its footprint.</summary>
    public struct CrewPowerNode
    {
        public int   Key;                          // anchor key (x * 10000 + y)
        public int   MinX, MinY, MaxX, MaxY;       // footprint cells
        public float Influence, Link;              // coverage radius and node-to-node link radius (tiles)
        public bool  IsPlant;
        public float Supply;                       // IsPlant: eV it makes now (<see cref="CrewPower.PlantSupply"/>)
        public bool  UnderConstruction;            // C6b: a site supplies nothing and relays nothing: <see cref="CrewPower.Solve"/> leaves it out
    }

    /// <summary>A crew building that needs power: its footprint, its draw, and whether it is working now (only a working building draws).</summary>
    public struct CrewPowerUser
    {
        public int   Key;
        public int   MinX, MinY, MaxX, MaxY;
        public float Draw;                         // eV when working (<see cref="CrewPower.Draw"/>)
        public bool  Working;
        public bool  UnderConstruction;            // C6b: a site draws nothing and sits on no network
    }

    /// <summary>One power network: the plants and poles that link up, with what the plants make and what the working buildings on it draw.</summary>
    public sealed class CrewPowerNetwork
    {
        public readonly List<int> PlantKeys = new List<int>();   // anchor keys of its plants, ascending
        public readonly List<int> NodeKeys  = new List<int>();   // every node of it (plants and poles)
        public float Supply, Demand;
        public int   Users;                                       // buildings that sit on it and need power (working or not)
        public float Ratio => CrewPower.Ratio(Supply, Demand);
    }

    /// <summary>What <see cref="CrewPower.Solve"/> found: the networks, and which one (if any) each power-class building sits on.</summary>
    public sealed class CrewPowerSolution
    {
        public readonly List<CrewPowerNetwork> Networks = new List<CrewPowerNetwork>();
        public readonly Dictionary<int, int> NetworkOfUser = new Dictionary<int, int>();   // user key -> index into Networks (absent = no network)

        /// <summary>The network a building sits on, or null.</summary>
        public CrewPowerNetwork NetworkFor(int userKey) =>
            NetworkOfUser.TryGetValue(userKey, out int i) ? Networks[i] : null;
    }

    /// <summary>
    /// The crew world's power rules (C6a; docs/agents/tasks/crew-c6a-power.md), pure, no Unity, unit-tested. They mirror
    /// <c>EngSim.Power</c> and <c>EngSim.Produce</c> (the numbers the crew sim tuned), but per network instead of one shared pool:
    /// <list type="bullet">
    /// <item><b>Supply.</b> A plant makes <c>crew_ev_per_operator</c> x the work units of its arrived, non-striking operators, and only while it holds coal.</item>
    /// <item><b>Draw.</b> A building draws only while working. Its class is the recipe's <c>crew_power</c>: 0 none, 1 = <c>crew_draw_ev</c>,
    /// 2 = <c>crew_draw_ev_electro</c>, 3 = <c>crew_draw_ev_antimatter</c>.</item>
    /// <item><b>Networks.</b> The proximity grid's own rules (<see cref="PowerCoverageMath"/>): two nodes link within the larger of their link
    /// radii; a node covers a building whose footprint touches its influence circle. A network needs a plant. A building covered by two
    /// networks joins the one with more supply, as <c>PowerGridSystem</c> does.</item>
    /// <item><b>Ratio.</b> Per network, <c>min(1, supply / demand)</c>; a building's speed is x ratio. A building that needs power and sits on
    /// no network does not run.</item>
    /// <item><b>Coal.</b> <c>min(supply, demand) / 100 x crew_coal_use</c> per minute, taken from the plants that hold coal, evenly.</item>
    /// </list>
    /// <see cref="CrewService"/> wraps them with the buildings, the roster and the plants' input buffers. Physics power is untouched.
    /// </summary>
    public static class CrewPower
    {
        /// <summary>Coal a staffed plant is kept stocked with (EngSim's 10): the board's coal need is this less what it holds and what is on its way.</summary>
        public const int CoalStock = 10;

        /// <summary>Draw in eV of a building of power class <paramref name="powerClass"/> (0 = none).</summary>
        public static float Draw(CrewConfig c, int powerClass) =>
            powerClass <= 0 ? 0f : powerClass == 3 ? c.DrawEvAntimatter : powerClass == 2 ? c.DrawEvElectro : c.DrawEv;

        /// <summary>
        /// eV a plant makes: <c>crew_ev_per_operator</c> x <paramref name="operatorUnits"/> (the work units of its arrived, non-striking
        /// operators, <see cref="CrewRules.WorkUnits(CrewConfig, IEnumerable{CrewWorkerSaveData}, string, ICollection{int})"/>), and 0 with no coal.
        /// C6c: times <see cref="CrewWear.Factor"/> of the plant's <paramref name="condition"/> (a worn plant makes less, a broken one nothing).
        /// </summary>
        public static float PlantSupply(CrewConfig c, float operatorUnits, int coalHeld, float condition = CrewWear.Full) =>
            coalHeld > 0 && operatorUnits > 0f ? c.EvPerOperator * operatorUnits * CrewWear.Factor(condition) : 0f;

        /// <summary>A network's speed: 1 with no demand, else <c>min(1, supply / demand)</c>.</summary>
        public static float Ratio(float supply, float demand) =>
            demand <= 0f ? 1f : Math.Min(1f, Math.Max(0f, supply) / demand);

        /// <summary>
        /// The speed a crew building gets: 1 when it needs no power (class 0); else its network's ratio, and 0 when it sits on no network
        /// (<paramref name="network"/> null), which is "no power".
        /// </summary>
        public static float BuildingRatio(int powerClass, CrewPowerNetwork network) =>
            powerClass <= 0 ? 1f : network == null ? 0f : network.Ratio;

        /// <summary>True when a building of this class runs now: it needs no power, or its ratio is above 0.</summary>
        public static bool Runs(int powerClass, CrewPowerNetwork network) => BuildingRatio(powerClass, network) > 0f;

        /// <summary>Coal burned per second for the power used: <c>min(supply, demand) / 100 x crew_coal_use / 60</c>.</summary>
        public static float CoalPerSecond(CrewConfig c, float supply, float demand) =>
            Math.Max(0f, Math.Min(supply, demand)) / 100f * c.CoalUse / 60f;

        /// <summary>Coal burned per minute for the power used (what the inspector and the worked example quote).</summary>
        public static float CoalPerMinute(CrewConfig c, float supply, float demand) => CoalPerSecond(c, supply, demand) * 60f;

        /// <summary>
        /// Which plant gives up the next unit of coal: the one holding the most (the first of equals), so a network's plants run down
        /// together. -1 when none holds any.
        /// </summary>
        public static int PickPlant(IReadOnlyList<int> coalHeld)
        {
            int best = -1, most = 0;
            for (int i = 0; i < coalHeld.Count; i++)
                if (coalHeld[i] > most) { most = coalHeld[i]; best = i; }
            return best;
        }

        /// <summary>The coal a staffed plant still wants hauled: <see cref="CoalStock"/> less what it holds (the board takes off what is on its way).</summary>
        public static int CoalNeed(int coalHeld) => Math.Max(0, CoalStock - coalHeld);

        /// <summary>
        /// Builds the networks from the plants and poles and puts every power-class building on one (or none), adding the working ones'
        /// draws to their network's demand. The same connectivity as <c>PowerGridSystem</c>: nodes chain link by link; a network with
        /// no plant is nothing.
        /// </summary>
        public static CrewPowerSolution Solve(IReadOnlyList<CrewPowerNode> nodes, IReadOnlyList<CrewPowerUser> users)
        {
            var sol = new CrewPowerSolution();
            // C6b: construction sites are not part of the grid: no supply, no relay, no draw.
            if (nodes != null) { var built = new List<CrewPowerNode>(nodes.Count); foreach (var nd0 in nodes) if (!nd0.UnderConstruction) built.Add(nd0); nodes = built; }
            if (users != null) { var built = new List<CrewPowerUser>(users.Count); foreach (var u0 in users) if (!u0.UnderConstruction) built.Add(u0); users = built; }
            int n = nodes?.Count ?? 0;
            if (n == 0) return sol;

            // Group the nodes: union-find over the link rule.
            var parent = new int[n];
            for (int i = 0; i < n; i++) parent[i] = i;
            int Find(int x) { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }
            for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                {
                    var a = nodes[i]; var b = nodes[j];
                    if (PowerCoverageMath.NodesLinked(a.MinX, a.MinY, a.MaxX, a.MaxY, b.MinX, b.MinY, b.MaxX, b.MaxY, a.Link, b.Link))
                    {
                        int ra = Find(i), rb = Find(j);
                        if (ra != rb) parent[Math.Max(ra, rb)] = Math.Min(ra, rb);
                    }
                }

            // A network is a group with a plant, numbered by its first node so the result is stable.
            var netOfRoot = new Dictionary<int, int>();
            var netOfNode = new int[n];
            for (int i = 0; i < n; i++) netOfNode[i] = -1;
            var hasPlant = new HashSet<int>();
            for (int i = 0; i < n; i++) if (nodes[i].IsPlant) hasPlant.Add(Find(i));
            for (int i = 0; i < n; i++)
            {
                int root = Find(i);
                if (!hasPlant.Contains(root)) continue;
                if (!netOfRoot.TryGetValue(root, out int idx))
                {
                    idx = sol.Networks.Count;
                    netOfRoot[root] = idx;
                    sol.Networks.Add(new CrewPowerNetwork());
                }
                netOfNode[i] = idx;
                var net = sol.Networks[idx];
                net.NodeKeys.Add(nodes[i].Key);
                if (nodes[i].IsPlant) { net.PlantKeys.Add(nodes[i].Key); net.Supply += nodes[i].Supply; }
            }
            foreach (var net in sol.Networks) net.PlantKeys.Sort();

            if (users == null) return sol;
            foreach (var u in users)
            {
                int best = -1;
                for (int i = 0; i < n; i++)
                {
                    int idx = netOfNode[i];
                    if (idx < 0) continue;
                    if (best >= 0 && (idx == best || sol.Networks[idx].Supply <= sol.Networks[best].Supply)) continue;
                    var nd = nodes[i];
                    if (PowerCoverageMath.FootprintWithinRadius(nd.MinX, nd.MinY, nd.MaxX, nd.MaxY, u.MinX, u.MinY, u.MaxX, u.MaxY, nd.Influence))
                        best = idx;
                }
                if (best < 0) continue;
                sol.NetworkOfUser[u.Key] = best;
                var net = sol.Networks[best];
                net.Users++;
                if (u.Working) net.Demand += u.Draw;
            }
            return sol;
        }
    }
}

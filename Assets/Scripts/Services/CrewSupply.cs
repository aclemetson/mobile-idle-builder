using System;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The Ecosystem supply truck's saved state (C11c), in <c>currentRun.crewSupply</c>. Run-scoped: a prestige rebuilds the run, so a new run
    /// starts with no truck on the road and nothing waiting at the dock.
    /// </summary>
    [Serializable]
    public class CrewSupplySaveData
    {
        public bool  active;      // a truck is on the road (or waiting at its stop for stock or money)
        public float timer;       // seconds until it arrives (0 or less while it waits for stock or money)
        public int   waiting;     // Ecosystems that arrived and are not unloaded yet
        public float unloadAcc;   // loaders' unloading progress, in items
        public int   trips;       // trucks that have arrived this run
    }

    /// <summary>What the supply truck needs from the game: money, the player's Biology stock and the dock's stock (the service backs it with ECS; tests with fields).</summary>
    public interface ICrewSupplyHost
    {
        double Money { get; }
        double Payroll { get; }
        bool   TrySpend(double amount);
        /// <summary>The player's stock of the item (Biology's, in the shared player inventory).</summary>
        int    InStock(string item);
        void   TakeFromStock(string item, int qty);
        /// <summary>Items at the dock waiting for the transporters (the dock's output buffer).</summary>
        int    AtDock(string item);
        void   AddToDock(string item, int qty);
    }

    /// <summary>What one <see cref="CrewSupply.Step"/> did.</summary>
    public struct CrewSupplyStep
    {
        public int    Arrived;      // Ecosystems a truck brought this step (0 = none arrived)
        public double Cost;         // what they cost
        public int    Unloaded;     // Ecosystems the loaders put into the dock's stock
        public float  LoadLeft;     // loading capacity left for the trucks (the loaders are busy unloading)
    }

    /// <summary>What the supply truck is doing, for the dock inspector.</summary>
    public enum CrewSupplyPhase
    {
        Off,          // no recipe that takes Ecosystems is unlocked and nothing is left to unload
        Idle,         // the dock holds enough for now
        OnTheRoad,    // away, back in <c>timer</c> seconds
        NoStock,      // back at the stop, and Biology has no Ecosystems
        WaitingMoney, // back at the stop, and the money would not cover the price and the payroll
        Unloading,    // arrived: the loaders are putting <c>waiting</c> Ecosystems into the dock's stock
    }

    /// <summary>
    /// The Ecosystem supply truck's rules (C11c; docs/agents/tasks/archive/crew-c11c-assembly-supply.md), pure and unit-tested. They mirror
    /// <c>EngSim.Supply</c> (the numbers the crew sim tuned), with one change the owner made: the truck buys from the player's Biology stock.
    /// <list type="bullet">
    /// <item><b>When:</b> a truck is sent once a crew recipe that takes the supply item is unlocked (the Dyson Node), and only while the dock's
    /// stock plus what is waiting is at most half a batch.</item>
    /// <item><b>Trip:</b> it arrives <c>crew_supply_trip</c> (300 s) later with min(<c>crew_supply_batch</c> (10), the Biology stock) items,
    /// charged on arrival: count x <c>crew_supply_price</c> x the item's money value. With no stock it waits; it also waits while money
    /// is below the cost plus the payroll.</item>
    /// <item><b>Unloading:</b> the arrived items wait at the dock; the loaders unload them into the dock's stock at their load rate, and
    /// the trucks get no loading while they do (EngSim's rule). Transporters haul the stock to the buildings that take it.</item>
    /// </list>
    /// </summary>
    public static class CrewSupply
    {
        /// <summary>The item the supply truck brings: Biology's Ecosystem.</summary>
        public const string Item = "ecosystem";

        /// <summary>The longest time the offline analyzer assumes Biology's stock has to last: the idle cap (12 h). The stock spread over it is the offline supply limit.</summary>
        public const double OfflineHorizonSeconds = 43200d;

        /// <summary>Items nobody orders or sells: never a truck order, never spot-sold.</summary>
        public static bool IsSupplyItem(string item) => item == Item;

        /// <summary>The dock keeps this many (or fewer) before it sends the next truck: half a batch, rounded down.</summary>
        public static int RestockAt(CrewConfig c) => Math.Max(0, c.SupplyBatch / 2);

        /// <summary>What <paramref name="count"/> items cost: count x <c>crew_supply_price</c> x <paramref name="moneyValue"/>.</summary>
        public static double Cost(CrewConfig c, int count, double moneyValue) => Math.Max(0, count) * c.SupplyPrice * moneyValue;

        /// <summary>
        /// The most items the trucks can bring a second (the steady-state rate the offline analyzer uses): batch / trip.
        /// </summary>
        public static double PerSecond(CrewConfig c) => c.SupplyTrip > 0f ? (double)c.SupplyBatch / c.SupplyTrip : 0d;

        /// <summary>
        /// Advances the truck by <paramref name="dt"/> seconds of factory time. <paramref name="needed"/> = a recipe that takes the item is
        /// unlocked. <paramref name="load"/> = the dock's loaders' items a second; the rest after unloading is returned in
        /// <see cref="CrewSupplyStep.LoadLeft"/>.
        /// </summary>
        public static CrewSupplyStep Step(CrewConfig c, CrewSupplySaveData s, float dt, float load, bool needed, double moneyValue, ICrewSupplyHost host)
        {
            var r = new CrewSupplyStep { LoadLeft = load };
            if (s == null || host == null) return r;

            // 1. The loaders unload what arrived (EngSim: they are busy with it, so the trucks get nothing this step).
            if (s.waiting > 0 && load > 0f)
            {
                s.unloadAcc += load * dt;
                while (s.unloadAcc >= 1f && s.waiting > 0)
                {
                    host.AddToDock(Item, 1);
                    s.waiting--;
                    s.unloadAcc -= 1f;
                    r.Unloaded++;
                }
                r.LoadLeft = 0f;
            }
            else s.unloadAcc = 0f;

            // 2. Send a truck when the stock runs low.
            if (!s.active)
            {
                if (!needed) return r;
                if (host.AtDock(Item) + s.waiting > RestockAt(c)) return r;
                s.active = true;
                s.timer = c.SupplyTrip;
            }

            // 3. On the road; on arrival take what Biology has and pay.
            if (s.timer > 0f) s.timer -= dt;
            if (s.timer <= 0f)
            {
                s.timer = 0f;
                int count = Math.Min(c.SupplyBatch, Math.Max(0, host.InStock(Item)));
                if (count <= 0) return r;                                          // no stock: it waits at the stop
                double cost = Cost(c, count, moneyValue);
                if (host.Money < cost + host.Payroll) return r;                     // money would not cover the price and the payroll: it waits
                if (cost > 0d && !host.TrySpend(cost)) return r;
                host.TakeFromStock(Item, count);
                s.waiting += count;
                s.active = false;
                s.trips++;
                r.Arrived = count;
                r.Cost = cost;
            }
            return r;
        }

        /// <summary>What the truck is doing now (the dock inspector's headline).</summary>
        public static CrewSupplyPhase Phase(CrewConfig c, CrewSupplySaveData s, bool needed, double moneyValue, ICrewSupplyHost host)
        {
            if (s == null || host == null) return CrewSupplyPhase.Off;
            if (s.waiting > 0) return CrewSupplyPhase.Unloading;
            if (s.active)
            {
                if (s.timer > 0f) return CrewSupplyPhase.OnTheRoad;
                int count = Math.Min(c.SupplyBatch, Math.Max(0, host.InStock(Item)));
                if (count <= 0) return CrewSupplyPhase.NoStock;
                return host.Money < Cost(c, count, moneyValue) + host.Payroll ? CrewSupplyPhase.WaitingMoney : CrewSupplyPhase.OnTheRoad;
            }
            return needed ? CrewSupplyPhase.Idle : CrewSupplyPhase.Off;
        }
    }
}

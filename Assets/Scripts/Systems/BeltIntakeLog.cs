using System.Collections.Generic;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Items that left a belt into a building this frame, written by <see cref="ConveyorSystem"/> after its tick and
    /// drained by <see cref="ConveyorVisualizer"/>, which hands each item's own visual to <see cref="ItemIntakeAnimator"/>
    /// so it slides into the building instead of vanishing. Runtime only, never saved; visual only, so a full log just
    /// drops the rest (the items still went in).
    /// </summary>
    public static class BeltIntakeLog
    {
        /// <summary>Kinds: put into an input / sold as surplus at a building's full input / sold at a stream's open mouth.</summary>
        public const byte Deliver = 0, Sold = 1, SoldAtMouth = 2;

        /// <summary>The most intakes kept per frame (the job logs no more than this either).</summary>
        public const int MaxPerFrame = 256;

        static readonly List<BeltTick.Intake> Pending = new();

        internal static int Count => Pending.Count;

        internal static void Record(in BeltTick.Intake intake)
        {
            if (Pending.Count < MaxPerFrame) Pending.Add(intake);
        }

        /// <summary>Moves everything logged into <paramref name="into"/> (cleared first) and empties the log.</summary>
        internal static void Drain(List<BeltTick.Intake> into)
        {
            into.Clear();
            into.AddRange(Pending);
            Pending.Clear();
        }

        public static void Clear() => Pending.Clear();
    }

    /// <summary>
    /// The reverse of <see cref="BeltIntakeLog"/>: items a building put onto a belt or stream this frame, written by
    /// <see cref="ConveyorSystem"/> and drained by <see cref="ConveyorVisualizer"/>, which has the new item grow out
    /// of the building (<see cref="ItemIntakeAnimator"/>) instead of popping up on the belt. Runtime and visual only.
    /// </summary>
    public static class BeltOutflowLog
    {
        /// <summary>The most emissions kept per frame (the job logs no more than this either).</summary>
        public const int MaxPerFrame = 256;

        static readonly List<BeltTick.Emission> Pending = new();

        internal static int Count => Pending.Count;

        internal static void Record(in BeltTick.Emission emission)
        {
            if (Pending.Count < MaxPerFrame) Pending.Add(emission);
        }

        /// <summary>Moves everything logged into <paramref name="into"/> (cleared first) and empties the log.</summary>
        internal static void Drain(List<BeltTick.Emission> into)
        {
            into.Clear();
            into.AddRange(Pending);
            Pending.Clear();
        }

        public static void Clear() => Pending.Clear();
    }

    /// <summary>
    /// Items that moved from one belt tile to the next this frame, written by <see cref="ConveyorSystem"/> and drained by
    /// <see cref="ConveyorVisualizer"/>, which moves each item's own visual with it. Without it the visuals stay with
    /// the slots, so at every tile edge the item behind inherits the leader's visual and the leader gets another from
    /// the pool: anything a visual animates by itself (spin, trails) snapped as items flowed. Runtime and visual only.
    /// </summary>
    public static class BeltTransferLog
    {
        /// <summary>The most transfers kept per frame (the job logs no more than this either).</summary>
        public const int MaxPerFrame = 512;

        static readonly List<BeltTick.Transfer> Pending = new();

        internal static int Count => Pending.Count;

        internal static void Record(in BeltTick.Transfer transfer)
        {
            if (Pending.Count < MaxPerFrame) Pending.Add(transfer);
        }

        /// <summary>Moves everything logged into <paramref name="into"/> (cleared first) and empties the log.</summary>
        internal static void Drain(List<BeltTick.Transfer> into)
        {
            into.Clear();
            into.AddRange(Pending);
            Pending.Clear();
        }

        public static void Clear() => Pending.Clear();
    }
}

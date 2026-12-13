using System;
using System.Reflection;
using NUnit.Framework;
using Unity.Entities;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// For test worlds that hold only a few of the game's systems. Entities' sort checks every
    /// [UpdateBefore]/[UpdateAfter] and logs "Ignoring invalid ..." for each target that is not in the world,
    /// on every run. Instead the group keeps the order the systems were added in (no sort), after this checks
    /// that order against the ordering attributes between the systems that are there, so a test still fails if
    /// it adds them in an order the game would never run.
    /// </summary>
    public static class TestSystemOrder
    {
        /// <param name="group">The group the systems were added to.</param>
        /// <param name="inOrder">The systems' types, in the order they were added.</param>
        public static void Apply(ComponentSystemGroup group, params Type[] inOrder)
        {
            for (int i = 0; i < inOrder.Length; i++)
            for (int j = i + 1; j < inOrder.Length; j++)
            {
                Type first = inOrder[i], later = inOrder[j];
                if (Names<UpdateAfterAttribute>(first, later) || Names<UpdateBeforeAttribute>(later, first))
                    Assert.Fail($"Test world adds {first.Name} before {later.Name}, but the game runs it after: swap them.");
            }
            // The setter is protected (for group subclasses), and World.Update only finds the exact SimulationSystemGroup.
            SortingSetter.Invoke(group, new object[] { false });
        }

        static readonly MethodInfo SortingSetter =
            typeof(ComponentSystemGroup).GetProperty(nameof(ComponentSystemGroup.EnableSystemSorting))
                                        .GetSetMethod(nonPublic: true);

        /// <summary>Whether <paramref name="system"/> carries attribute <typeparamref name="T"/> naming <paramref name="target"/>.</summary>
        static bool Names<T>(Type system, Type target) where T : Attribute
        {
            foreach (var a in system.GetCustomAttributes<T>())
            {
                var t = a is UpdateAfterAttribute after ? after.SystemType
                      : a is UpdateBeforeAttribute before ? before.SystemType : null;
                if (t == target) return true;
            }
            return false;
        }
    }
}

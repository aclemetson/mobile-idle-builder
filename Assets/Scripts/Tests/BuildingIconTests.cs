using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;

namespace MobileIdleBuilder.Tests
{
    public class BuildingIconTests
    {
        [Test]
        public void EveryBuilding_HasItsOwnCardIcon()
        {
            var missing = new List<string>();
            foreach (string guid in AssetDatabase.FindAssets("t:BuildingSO"))
            {
                var b = AssetDatabase.LoadAssetAtPath<BuildingSO>(AssetDatabase.GUIDToAssetPath(guid));
                if (b != null && b.icon == null) missing.Add(b.id);
            }
            Assert.IsEmpty(missing, "Run MobileIdleBuilder/Generate Building Icons, then Import Game Data: " + string.Join(", ", missing));
        }
    }
}

using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;

namespace MobileIdleBuilder.Tests
{
    /// <summary>Settings > Graphics: every step must be a level phone builds include, and each step lighter than the one above.</summary>
    public class GraphicsQualityTests
    {
        static Dictionary<string, SerializedProperty> Levels()
        {
            var so     = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/QualitySettings.asset")[0]);
            var levels = so.FindProperty("m_QualitySettings");
            var found  = new Dictionary<string, SerializedProperty>();
            for (int i = 0; i < levels.arraySize; i++)
            {
                var level = levels.GetArrayElementAtIndex(i);
                found[level.FindPropertyRelative("name").stringValue] = level;
            }
            return found;
        }

        // Read as serialized fields: the test assembly has no reference to URP.
        static SerializedObject Pipeline(int step) =>
            new SerializedObject(Levels()[SettingsService.GraphicsLevels[step]]
                .FindPropertyRelative("customRenderPipeline").objectReferenceValue);

        [Test]
        public void EveryStep_IsInPhoneBuilds()
        {
            var levels = Levels();
            foreach (string name in SettingsService.GraphicsLevels)
            {
                Assert.IsTrue(levels.ContainsKey(name), name);
                var excluded = levels[name].FindPropertyRelative("excludedTargetPlatforms");
                for (int i = 0; i < excluded.arraySize; i++)
                {
                    string platform = excluded.GetArrayElementAtIndex(i).stringValue;
                    Assert.IsFalse(platform == "Android" || platform == "iPhone", $"{name} is left out of {platform} builds");
                }
            }
        }

        [Test]
        public void EachStep_IsLighterThanTheOneAbove()
        {
            SerializedObject low = Pipeline(0), medium = Pipeline(1), high = Pipeline(2);
            const string shadows = "m_MainLightShadowsSupported", msaa = "m_MSAA", scale = "m_RenderScale";
            Assert.IsTrue(high.FindProperty(shadows).boolValue);
            Assert.IsFalse(medium.FindProperty(shadows).boolValue);
            Assert.IsFalse(low.FindProperty(shadows).boolValue);
            Assert.AreEqual(high.FindProperty(msaa).intValue, medium.FindProperty(msaa).intValue);
            Assert.Less(low.FindProperty(msaa).intValue, medium.FindProperty(msaa).intValue);
            Assert.Less(low.FindProperty(scale).floatValue, medium.FindProperty(scale).floatValue);
            Assert.IsTrue(high.FindProperty("m_SupportsHDR").boolValue);
            Assert.IsFalse(medium.FindProperty("m_SupportsHDR").boolValue);
            Assert.IsFalse(low.FindProperty("m_SupportsHDR").boolValue);
        }
    }
}

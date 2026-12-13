using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Written by GameDataImporter to Resources/GameDataIndex.asset. Names the game_data.json this build was made
    /// from, and reaches the two kinds of data no other Resources database lists (the config and the fields), so a
    /// live-ops pack can be applied before GameScene loads (<see cref="GameDataPackService"/>, #765).
    /// </summary>
    public class GameDataIndexSO : ScriptableObject
    {
        public const string ResourcePath = "GameDataIndex";

        [Tooltip("GameDataHash.OfGameData of the imported game_data.json. A pack applies only when its base equals this.")]
        public string dataHash;
        public GameConfigSO config;
        public FieldSO[] fields = System.Array.Empty<FieldSO>();
    }
}

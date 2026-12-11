using System;
using System.Collections.Generic;
using UnityEngine;

namespace MobileIdleBuilder.Engineering
{
    /// <summary>
    /// Data of the Engineering sandbox (Resources/Engineering/engineering_sandbox.json), written by
    /// scripts/crew_sim/export_sandbox.py from the crew sim so the sandbox plays the tuned numbers.
    /// </summary>
    [Serializable]
    public sealed class EngData
    {
        public EngItem[] items;
        public EngRecipe[] recipes;
        public EngResearch[] research;
        public EngBuildingDef[] buildings;
        public EngRoleDef[] roles;
        public EngTune tune;
        public EngMegastructure megastructure;
        public EngSupply supply;

        [NonSerialized] Dictionary<string, EngItem> _items;
        [NonSerialized] Dictionary<string, EngBuildingDef> _buildings;

        public const string ResourcePath = "Engineering/engineering_sandbox";

        public static EngData Load()
        {
            var ta = Resources.Load<TextAsset>(ResourcePath);
            if (ta == null) throw new InvalidOperationException("Missing Resources/" + ResourcePath + ".json");
            return FromJson(ta.text);
        }

        public static EngData FromJson(string json)
        {
            var d = JsonUtility.FromJson<EngData>(json);
            d.Index();
            return d;
        }

        void Index()
        {
            _items = new Dictionary<string, EngItem>();
            foreach (var i in items) _items[i.id] = i;
            _buildings = new Dictionary<string, EngBuildingDef>();
            foreach (var b in buildings) _buildings[b.id] = b;
        }

        public EngItem Item(string id) => _items.TryGetValue(id, out var i) ? i : null;
        public EngBuildingDef Building(string id) => _buildings.TryGetValue(id, out var b) ? b : null;
        public float Price(string id) => _items.TryGetValue(id, out var i) ? i.price : 0f;
        public int RoleIndex(string role) => Array.FindIndex(roles, r => r.id == role);
    }

    [Serializable] public sealed class EngItem { public string id, name; public int depth; public float price; }
    [Serializable] public sealed class EngQty { public string item; public int qty; }

    [Serializable]
    public sealed class EngRecipe
    {
        public string id, output, role, building, unlock;
        public EngQty[] inputs;
        public float craft;
        public int power;           // 0 none, 1 furnace draw, 2 electrolysis draw, 3 antimatter lab draw
        public bool IsMine => inputs == null || inputs.Length == 0;
    }

    [Serializable]
    public sealed class EngResearch
    {
        public string id, name, goods;
        public float cost, timer;
        public int goodsQty;
    }

    [Serializable]
    public sealed class EngBuildingDef
    {
        public string id, name, color, unlock;
        public float cost;
        public int w, h;
        public Color Colour => ColorUtility.TryParseHtmlString(color, out var c) ? c : Color.gray;
    }

    [Serializable] public sealed class EngRoleDef { public string id; public float salary; }

    [Serializable]
    public sealed class EngStage
    {
        public string id, name, reward;          // reward: OutputMultiplier, SpeedMultiplier or PrestigeGainMultiplier
        public EngQty[] costs;
        public float value;
    }

    [Serializable] public sealed class EngMegastructure { public string id, name; public EngStage[] stages; }

    /// <summary>The supply truck: it brings <c>item</c> (from another world's stock) at supplyPrice x its price.</summary>
    [Serializable] public sealed class EngSupply { public string item; public float supplyPrice, supplyBatch, supplyTrip; }

    [Serializable]
    public sealed class EngTune
    {
        public float seedGrant, payday, salaryGrowth, promoCost, promoEffect, crewCap, workRate, orderPremium,
            orderSize, orderSpan, truckTurnaround, loadRate, loadersPerBay, tSpeed, tCapacity, bufferUnits, buildWork,
            evPerOperator, drawEV, drawEVElectro, coalUse, plantSlots, slotsPerBuilding, buildingGrowth, veinPrice,
            hireMargin, bedsPerQuarters, goodsStartAt, drawEVAntimatter, stageBuildWork, outCap;
        public int maxLevel;
    }
}

using UnityEditor;
using UnityEngine;
using MobileIdleBuilder;

/// <summary>
/// MobileIdleBuilder > Field Style: switch resource fields between the shipped wire grid and the
/// "flowing energy" concepts. Works live in Play mode (every field rebuilds). The choice persists
/// in PlayerPrefs (<see cref="FieldVisualStyleSetting"/>). "Pop All Fields" fires every field's
/// tap reaction so pops can be compared without waiting on tap cooldowns.
/// </summary>
public static class FieldStyleMenu
{
    private const string Root = "MobileIdleBuilder/Field Style/";

    private const string Wire    = Root + "Wire Grid (current)";
    private const string Vortex  = Root + "A Vortex";
    private const string Fount   = Root + "B Fountain";
    private const string Updraft = Root + "C Updraft";
    private const string Crackle = Root + "D Crackle Sea";
    private const string Lattice = Root + "E Flow Lattice";
    private const string Mixed   = Root + "Mixed (A-E across the map)";
    private const string Pop     = Root + "Pop All Fields";

    [MenuItem(Wire,    priority = 0)] static void SetWire()    => Set((int)FieldVisualStyle.WireGrid);
    [MenuItem(Vortex,  priority = 1)] static void SetVortex()  => Set((int)FieldVisualStyle.Vortex);
    [MenuItem(Fount,   priority = 2)] static void SetFount()   => Set((int)FieldVisualStyle.Fountain);
    [MenuItem(Updraft, priority = 3)] static void SetUpdraft() => Set((int)FieldVisualStyle.Updraft);
    [MenuItem(Crackle, priority = 4)] static void SetCrackle() => Set((int)FieldVisualStyle.CrackleSea);
    [MenuItem(Lattice, priority = 5)] static void SetLattice() => Set((int)FieldVisualStyle.FlowLattice);
    [MenuItem(Mixed,   priority = 6)] static void SetMixed()   => Set(FieldVisualStyleSetting.Mixed);

    // Validators always return true; Menu.SetChecked shows the active choice (see GameLoggerLevelMenu).
    [MenuItem(Wire,    true)] static bool ValWire()    => Check(Wire,    (int)FieldVisualStyle.WireGrid);
    [MenuItem(Vortex,  true)] static bool ValVortex()  => Check(Vortex,  (int)FieldVisualStyle.Vortex);
    [MenuItem(Fount,   true)] static bool ValFount()   => Check(Fount,   (int)FieldVisualStyle.Fountain);
    [MenuItem(Updraft, true)] static bool ValUpdraft() => Check(Updraft, (int)FieldVisualStyle.Updraft);
    [MenuItem(Crackle, true)] static bool ValCrackle() => Check(Crackle, (int)FieldVisualStyle.CrackleSea);
    [MenuItem(Lattice, true)] static bool ValLattice() => Check(Lattice, (int)FieldVisualStyle.FlowLattice);
    [MenuItem(Mixed,   true)] static bool ValMixed()   => Check(Mixed,   FieldVisualStyleSetting.Mixed);

    [MenuItem(Pop, priority = 100)]
    static void PopAll()
    {
        var fields = Object.FindObjectsByType<FieldWireMesh>(FindObjectsSortMode.None);
        foreach (var f in fields) f.TriggerBounce();
        if (fields.Length == 0) Debug.Log("[FieldStyleMenu] No fields in the scene (enter Play mode first).");
    }

    [MenuItem(Pop, true)] static bool ValPop() => Application.isPlaying;

    static bool Check(string item, int value)
    {
        Menu.SetChecked(item, FieldVisualStyleSetting.Selected == value);
        return true;
    }

    static void Set(int value) => FieldVisualStyleSetting.Selected = value;
}

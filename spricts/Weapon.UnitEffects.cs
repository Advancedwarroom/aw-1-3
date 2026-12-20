using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>兵器对占据格单位的持续修正与每回合油弹增减。空单位白名单=全部单位。</summary>
public partial class Weapon
{
    [ExportGroup("兵器单位增减模块")]
    [Export] public bool unitEffectsEnabled = false;
    [Export] public string[] unitEffectWhitelist = Array.Empty<string>(); // UnitTypeId/类名；空=所有单位
    [Export] public int unitFirepowerDelta = 0;       // 火力百分比增减：10=+10%
    [Export] public int unitFlatDefenseDelta = 0;     // 固定防御力直接加减
    [Export] public int unitPercentDefenseDelta = 0;  // 比例防御：10=最终防御×110%
    [Export] public int unitMovementDelta = 0;
    [Export] public int unitVisionDelta = 0;
    [Export] public int unitFuelDeltaPerTurn = 0;
    [Export] public bool unitFuelCanOverMax = false;
    [Export] public Godot.Collections.Array<bool> unitAmmoKindEnabled = new(new bool[Infantry.AllAmmoKinds.Length]);
    [Export] public int[] unitAmmoDeltaPerTurn = new int[Infantry.AllAmmoKinds.Length];

    public bool AffectsUnit(Infantry unit)
    {
        if (!unitEffectsEnabled || unit == null || !IsInstanceValid(unit) || unit.grid == null) return false;
        if (!IsOccupiedGrid(unit.grid) && unit.grid != grid) return false;
        if (unitEffectWhitelist == null || unitEffectWhitelist.Length == 0) return true;
        return unitEffectWhitelist.Contains(unit.UnitTypeId) || unitEffectWhitelist.Contains(unit.GetType().Name);
    }
}

public static class WeaponUnitEffectRuntime
{
    private static IEnumerable<Weapon> GetEffects(Infantry unit)
    {
        if (unit?.grid?.weapons == null) return Enumerable.Empty<Weapon>();
        return unit.grid.weapons.Where(w => w != null && GodotObject.IsInstanceValid(w)
            && !w.isDestroyed && w.AffectsUnit(unit));
    }

    public static int GetFirepowerDelta(Infantry unit) => GetEffects(unit).Sum(w => w.unitFirepowerDelta);
    public static int GetFlatDefenseDelta(Infantry unit) => GetEffects(unit).Sum(w => w.unitFlatDefenseDelta);
    public static int GetPercentDefenseDelta(Infantry unit) => GetEffects(unit).Sum(w => w.unitPercentDefenseDelta);
    public static int GetMovementDelta(Infantry unit) => GetEffects(unit).Sum(w => w.unitMovementDelta);
    public static int GetVisionDelta(Infantry unit) => GetEffects(unit).Sum(w => w.unitVisionDelta);

    public static void ApplyTurnResources(Infantry unit)
    {
        if (unit == null || !GodotObject.IsInstanceValid(unit) || unit.grid == null) return;
        foreach (var weapon in GetEffects(unit).ToList())
        {
            if (unit.consumeFuel && weapon.unitFuelDeltaPerTurn != 0)
            {
                int next = unit.fuel + weapon.unitFuelDeltaPerTurn;
                unit.fuel = next >= 0
                    ? (weapon.unitFuelCanOverMax ? next : Mathf.Min(unit.maxFuel, next))
                    : 0;
                unit.UpdateNoFuelIcon();
            }

            int count = Infantry.AllAmmoKinds.Length;
            for (int i = 0; i < count; i++)
            {
                bool selected = weapon.unitAmmoKindEnabled != null && i < weapon.unitAmmoKindEnabled.Count
                    && weapon.unitAmmoKindEnabled[i];
                int delta = weapon.unitAmmoDeltaPerTurn != null && i < weapon.unitAmmoDeltaPerTurn.Length
                    ? weapon.unitAmmoDeltaPerTurn[i] : 0;
                if (!selected || delta == 0) continue;
                var kind = Infantry.AllAmmoKinds[i];
                if (unit.GetBaseMaxAmmo(kind) <= 0) continue;
                if (delta > 0) unit.AddAmmo(kind, delta);
                else unit.SetAmmoRaw(kind, Mathf.Max(0, unit.GetAmmo(kind) + delta));
            }
        }
    }
}

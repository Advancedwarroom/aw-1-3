using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public enum DestructionBindingTargetType { Unit, Facility, Terrain, Weapon }

/// <summary>
/// 通用摧毁绑定：单位/设施/格子地形/兵器均可作为源和目标。
/// 只由真实摧毁入口通知；编辑器删除不会触发。活动通知集合负责切断循环绑定。
/// </summary>
public static class DestructionBindingRuntime
{
    private static readonly HashSet<ulong> ActiveSources = new();

    public static void NotifyDestroyed(Node destroyed)
    {
        if (destroyed == null || !GodotObject.IsInstanceValid(destroyed)) return;
        var tree = destroyed.GetTree();
        var gm = tree?.GetFirstNodeInGroup("game_manager") as GameManager;
        if (gm?.gridManager?.map == null) return;
        var editor = tree.GetFirstNodeInGroup("terrain_editor") as TerrainEditor;
        if (editor != null && editor.ShouldBlockUnitOperations()) return;

        ulong id = destroyed.GetInstanceId();
        if (!ActiveSources.Add(id)) return;
        try
        {
            foreach (var source in EnumeratePotentialSources(gm))
            {
                if (source == null || !GodotObject.IsInstanceValid(source) || source.IsQueuedForDeletion() || source == destroyed) continue;
                if (!TryGetBinding(source, out bool enabled, out var targetType, out var targetGrid, out string targetName)) continue;
                if (!enabled || !MatchesTarget(destroyed, targetType, targetGrid, targetName)) continue;
                DestroyBoundSource(source, gm);
            }
        }
        finally
        {
            ActiveSources.Remove(id);
        }
    }

    private static IEnumerable<Node> EnumeratePotentialSources(GameManager gm)
    {
        if (gm.unitManager?.AllUnits != null)
            foreach (var unit in gm.unitManager.AllUnits.ToArray())
                if (unit != null && GodotObject.IsInstanceValid(unit)) yield return unit;
        if (gm.weaponManager?.AllWeapons != null)
            foreach (var weapon in gm.weaponManager.AllWeapons.ToArray())
                if (weapon != null && GodotObject.IsInstanceValid(weapon)) yield return weapon;
        foreach (var grid in gm.gridManager.map)
        {
            if (grid == null || !GodotObject.IsInstanceValid(grid)) continue;
            yield return grid;
            if (grid.city != null && GodotObject.IsInstanceValid(grid.city)) yield return grid.city;
        }
    }

    private static bool TryGetBinding(Node node, out bool enabled, out DestructionBindingTargetType type,
        out Vector2I targetGrid, out string targetName)
    {
        enabled = false; type = default; targetGrid = new Vector2I(-1, -1); targetName = "";
        switch (node)
        {
            case Infantry unit:
                enabled = unit.destroyBindingEnabled; type = unit.destroyBindingTargetType;
                targetGrid = unit.destroyBindingTargetGrid; targetName = unit.destroyBindingTargetName; break;
            case Facility facility:
                enabled = facility.destroyBindingEnabled; type = facility.destroyBindingTargetType;
                targetGrid = facility.destroyBindingTargetGrid; targetName = facility.destroyBindingTargetName; break;
            case Weapon weapon:
                enabled = weapon.destroyBindingEnabled; type = weapon.destroyBindingTargetType;
                targetGrid = weapon.destroyBindingTargetGrid; targetName = weapon.destroyBindingTargetName; break;
            case Grids grid:
                enabled = grid.destroyBindingEnabled; type = grid.destroyBindingTargetType;
                targetGrid = grid.destroyBindingTargetGrid; targetName = grid.destroyBindingTargetName; break;
            default: return false;
        }
        return true;
    }

    private static bool MatchesTarget(Node destroyed, DestructionBindingTargetType type, Vector2I targetGrid, string targetName)
    {
        Grids grid = destroyed switch
        {
            Infantry unit => unit.grid,
            Facility facility => facility.ParentGrid,
            Weapon weapon => weapon.grid,
            Grids terrain => terrain,
            _ => null,
        };
        // 名称绑定可跟随移动单位；坐标填(-1,-1)时不限位置。名称为空则严格按类型+格子匹配。
        if (!string.IsNullOrWhiteSpace(targetName))
        {
            if (destroyed.Name.ToString() != targetName && destroyed.GetType().Name != targetName) return false;
            if (targetGrid.X >= 0 && (grid == null || grid.GridIndex != targetGrid)) return false;
        }
        else if (grid == null || grid.GridIndex != targetGrid) return false;
        return type switch
        {
            DestructionBindingTargetType.Unit => destroyed is Infantry,
            DestructionBindingTargetType.Facility => destroyed is Facility,
            DestructionBindingTargetType.Terrain => destroyed is Grids,
            DestructionBindingTargetType.Weapon => destroyed is Weapon,
            _ => false,
        };
    }

    private static void DestroyBoundSource(Node source, GameManager gm)
    {
        switch (source)
        {
            case Infantry unit:
                unit.health = 0;
                // UnitManager.RemoveUnit 内部统一调用 OnDestroyed/QueueFree，不能在这里再调一次。
                gm.RemovePiece(unit);
                break;
            case Facility facility:
                facility.isDestroyed = true;
                facility.OnDestroyed();
                break;
            case Weapon weapon:
                weapon.isDestroyed = true;
                weapon.OnDestroyed();
                break;
            case Grids terrain:
                // 地形消失=恢复平原并保留格子对象/索引，绝不释放地图数组中的格子。
                terrain.gridType = GridType.GROUND;
                terrain.manualCowTexturePath = "";
                terrain.UpdateTerrainIcon();
                TerrainTarget.SyncGrid(terrain);
                NotifyDestroyed(terrain);
                gm.gridManager.RefreshAllTerrainDirections();
                break;
        }
    }
}

public partial class Infantry
{
    [ExportGroup("摧毁绑定")]
    [Export] public bool destroyBindingEnabled = false;
    [Export] public DestructionBindingTargetType destroyBindingTargetType = DestructionBindingTargetType.Unit;
    [Export] public Vector2I destroyBindingTargetGrid = new Vector2I(-1, -1);
    [Export] public string destroyBindingTargetName = ""; // 空=该格该类型；也可填节点名/类名
}

public partial class Facility
{
    [ExportGroup("摧毁绑定")]
    [Export] public bool destroyBindingEnabled = false;
    [Export] public DestructionBindingTargetType destroyBindingTargetType = DestructionBindingTargetType.Unit;
    [Export] public Vector2I destroyBindingTargetGrid = new Vector2I(-1, -1);
    [Export] public string destroyBindingTargetName = "";
}

public partial class Weapon
{
    [ExportGroup("摧毁绑定")]
    [Export] public bool destroyBindingEnabled = false;
    [Export] public DestructionBindingTargetType destroyBindingTargetType = DestructionBindingTargetType.Unit;
    [Export] public Vector2I destroyBindingTargetGrid = new Vector2I(-1, -1);
    [Export] public string destroyBindingTargetName = "";
}

public partial class Grids
{
    [ExportGroup("摧毁绑定")]
    [Export] public bool destroyBindingEnabled = false;
    [Export] public DestructionBindingTargetType destroyBindingTargetType = DestructionBindingTargetType.Unit;
    [Export] public Vector2I destroyBindingTargetGrid = new Vector2I(-1, -1);
    [Export] public string destroyBindingTargetName = "";
}

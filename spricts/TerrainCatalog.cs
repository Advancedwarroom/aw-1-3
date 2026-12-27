using Godot;
using System.Collections.Generic;

/// <summary>
/// CoW 地形的统一功能别名、连接族与摧毁结果。
/// 变体只改变外观；移动、防御等规则通过 GetFunctionalType 回退，避免在各系统复制分支。
/// </summary>
public static class TerrainCatalog
{
    public static GridType GetFunctionalType(GridType type) => type switch
    {
        GridType.DESERT_ROCK => GridType.DESERT_HILL,
        GridType.PLAINS_DESTROYED or GridType.PLAINS_PLASMA => GridType.GROUND,
        GridType.FOREST1 or GridType.FOREST2 or GridType.FOREST3 => GridType.FOREST,
        GridType.DESERT_FOREST1 => GridType.DESERT_FOREST,
        GridType.SNOW_FOREST1 or GridType.SNOW_FOREST2 => GridType.SNOW_FOREST,
        GridType.BRIDGE1 or GridType.BRIDGE2 => GridType.BRIDGE,
        GridType.STREET1 => GridType.STREET,
        GridType.DESERT_PATH1 => GridType.DESERT_ROAD,
        // CREEPER 只在移动系统别名到 GROUND；防御保持 0，不能套用荒地的 20%。
        _ => type,
    };

    public static bool IsRoad(GridType type) => type is
        GridType.ROAD or GridType.STREET or GridType.STREET1 or GridType.PATH
        or GridType.DESERT_ROAD or GridType.DESERT_PATH1 or GridType.SNOW_ROAD or GridType.WASTE_ROAD;

    public static bool IsBridge(GridType type) => type is
        GridType.BRIDGE or GridType.BRIDGE1 or GridType.BRIDGE2 or GridType.LAVABRIDGE;

    public static bool IsPipeline(GridType type) => type is
        GridType.PIPE or GridType.DESERT_PIPE or GridType.SNOW_PIPE or GridType.WASTE_PIPE;

    public static bool IsWeld(GridType type) => type is
        GridType.PIPESEAM or GridType.DESERT_PIPESEAM or GridType.SNOW_PIPESEAM or GridType.WASTE_PIPESEAM;

    public static bool IsDestroyedWeld(GridType type) => type is
        GridType.BROKENPIPE or GridType.DESERT_BROKENPIPE or GridType.SNOW_BROKENPIPE or GridType.WASTE_BROKENPIPE;

    public static bool IsWall(GridType type) => type is GridType.WALL or GridType.WEAK_WALL;

    /// <summary>海/湖及其水面特征。海岸判断使用基底族，而不是只认枚举完全相同。</summary>
    public static bool IsSeaBased(GridType type) => type is
        GridType.SEA or GridType.LAKE or GridType.BEACH or GridType.REEF or GridType.WHIRLPOOL
        or GridType.ROUGH_SEA or GridType.SEAFOG or GridType.METEORITE;

    /// <summary>岩浆及其水面特征；LAVASIDE 相当于岩浆族的海滩。</summary>
    public static bool IsLavaBased(GridType type) => type is
        GridType.LAVA or GridType.LAVASIDE or GridType.LAVAFOG;

    public static bool IsRiverConnector(GridType type) =>
        type == GridType.RIVER || IsBridge(type) || IsSeaBased(type);

    public static bool IsDestructible(GridType type) =>
        type == GridType.METEORITE || type == GridType.WEAK_WALL || IsWeld(type);

    public static GridType GetDestroyedType(GridType type) => type switch
    {
        GridType.PIPESEAM => GridType.BROKENPIPE,
        GridType.DESERT_PIPESEAM => GridType.DESERT_BROKENPIPE,
        GridType.SNOW_PIPESEAM => GridType.SNOW_BROKENPIPE,
        GridType.WASTE_PIPESEAM => GridType.WASTE_BROKENPIPE,
        GridType.WEAK_WALL => GridType.PLAINS_DESTROYED,
        GridType.METEORITE => GridType.PLAINS_PLASMA,
        _ => type,
    };

    /// <summary>方向邻接使用连接族，而不是要求枚举完全相等。</summary>
    public static bool ConnectsTo(GridType source, GridType neighbor)
    {
        if (source == neighbor) return true;
        if (IsRoad(source) && (IsRoad(neighbor) || IsBridge(neighbor))) return true;
        if (IsBridge(source) && (IsBridge(neighbor) || IsRoad(neighbor))) return true;
        if ((IsPipeline(source) || IsWeld(source) || IsDestroyedWeld(source))
            && (IsPipeline(neighbor) || IsWeld(neighbor) || IsDestroyedWeld(neighbor))) return true;
        if (IsWall(source) && IsWall(neighbor)) return true;
        if (source == GridType.RIVER && IsRiverConnector(neighbor)) return true;
        if (source == GridType.PLASMA && neighbor == GridType.METEORITE) return true;
        if (source == GridType.METEORITE && neighbor == GridType.PLASMA) return true;
        return false;
    }

    /// <summary>等离子消失后的基底。CoW 的平原/雪/沙漠变为破坏平原，其他基底恢复。</summary>
    public static GridType GetPlasmaRemainder(Grids grid)
    {
        if (grid == null) return GridType.PLAINS_PLASMA;
        var gm = grid.GetTree()?.GetFirstNodeInGroup("game_manager") as GameManager;
        var map = gm?.gridManager?.map;
        if (map != null)
        {
            // 旧地图没有单独保存 CoW 的 baseTerrainId；水岸等离子用邻接水体作兼容回退。
            foreach (var d in new[] { Vector2I.Up, Vector2I.Right, Vector2I.Down, Vector2I.Left })
            {
                var p = grid.GridIndex + d;
                if (p.X < 0 || p.X >= map.GetLength(0) || p.Y < 0 || p.Y >= map.GetLength(1)) continue;
                var type = map[p.X, p.Y]?.gridType;
                if (type == GridType.SEA || type == GridType.LAKE) return type.Value;
            }
        }
        return (TerrainStyleManager.Biome)grid.cowBakedBiome == TerrainStyleManager.Biome.Waste
            ? GridType.WASTE_GROUND
            : GridType.PLAINS_PLASMA;
    }

    public static void ApplyDestroyedTerrain(Grids grid)
    {
        if (grid == null || !IsDestructible(grid.gridType)) return;
        grid.gridType = GetDestroyedType(grid.gridType);
        grid.manualCowTexturePath = "";
        grid.UpdateTerrainIcon();
        var gm = grid.GetTree()?.GetFirstNodeInGroup("game_manager") as GameManager;
        gm?.gridManager?.RefreshAllTerrainDirections();
        DestructionBindingRuntime.NotifyDestroyed(grid);
    }
}

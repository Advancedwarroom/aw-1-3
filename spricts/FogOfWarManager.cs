// FogOfWarManager.cs - 战争迷雾系统核心管理器（v4 - 格子视野+全局视野池重构版）
using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public enum VisionMode { Normal, Independent }

// ========== ✅ 照明弹效果数据结构 ==========
public class IlluminationEffect
{
    public Grids centerGrid;
    public int minRange;
    public int maxRange;
    public int remainingTurns;  // 剩余大回合数
    public Grids rangeOriginGrid;
    public bool allowCrossScreens;

    public IlluminationEffect(Grids center, int minR, int maxR, int duration, bool crossScreens = false)
    {
        centerGrid = center;
        minRange = minR;
        maxRange = maxR;
        remainingTurns = duration;
        rangeOriginGrid = center;
        allowCrossScreens = crossScreens;
    }
}

public partial class FogOfWarManager : Node
{
    [Export] public bool isFogOfWarEnabled = true;
    [Export] public Color fogColor = new Color(0.05f, 0.05f, 0.08f, 0.85f);
    [Export] public Color revealedColor = new Color(1, 1, 1, 0);

    private Dictionary<Grids, Sprite2D> fogSprites = new();
    private readonly System.Collections.Generic.Dictionary<string, HashSet<Grids>> exploredByTeam = new();

    // ✅ AI内战观战模式：无视隐身规则，全场可见（否则公共视角把双方隐身单位全灭）
    public bool spectatorViewing;

    // ✅ 可见性清扫器：每帧执行 + 处理优先级压到全场最后——
    // 任何来源（含未定位的引擎层发射源）在本帧绘制前把隐身/迷雾单位翻出来，都会被同帧压回，闪光窗口=0帧
    public override void _Process(double delta)
    {
        ProcessPriority = 999999;   // 低优先级值先处理，最大值=最后处理（在绘制之前）
        if (spectatorViewing) return;
        if (unitManager?.AllUnits != null)
            foreach (var u in unitManager.AllUnits)
                if (u != null && IsInstanceValid(u) && u.Visible && !ShouldShowUnit(u))
                    u.Visible = false;
        if (weaponManager?.AllWeapons != null)
            foreach (var w in weaponManager.AllWeapons)
                if (w != null && IsInstanceValid(w) && w.Visible && !ShouldShowWeapon(w))
                    w.Visible = false;
    }   // ✅ 已探索记忆层（按阵营持久保留）

    // ✅ 敌方单位最后已知残影（AW规则）：消失的单位在最后一眼的位置留下暗色记号，不再"闹鬼"
    private sealed class UnitGhost { public Node Target; public Grids LastGrid; public Label Marker; public bool Dead; }
    private readonly System.Collections.Generic.Dictionary<string, List<UnitGhost>> unitGhostsByTeam = new();

    private List<UnitGhost> GetGhostList(string team)
    {
        if (!unitGhostsByTeam.TryGetValue(team, out var list)) { list = new List<UnitGhost>(); unitGhostsByTeam[team] = list; }
        return list;
    }

    private void MaintainGhosts()
    {
        if (currentTeam == null || !isFogOfWarEnabled) return;
        var ghosts = GetGhostList(currentTeam);

        // 遍历所有非本队单位与兵器
        var seen = new HashSet<Node>();
        if (unitManager?.AllUnits != null)
            foreach (var u in unitManager.AllUnits)
                if (u != null && IsInstanceValid(u) && u.team != currentTeam) { seen.Add(u); UpdateGhostFor(ghosts, u, u.Visible, u.grid, u.health <= 0); }
        if (weaponManager?.AllWeapons != null)
            foreach (var w in weaponManager.AllWeapons)
                if (w != null && IsInstanceValid(w) && w.team != currentTeam) { seen.Add(w); UpdateGhostFor(ghosts, w, w.Visible, w.grid, w.isDestroyed); }

        // 清理：已消失/死亡的残影
        for (int i = ghosts.Count - 1; i >= 0; i--)
        {
            var g = ghosts[i];
            if (!seen.Contains(g.Target) || g.Dead)
            {
                if (IsInstanceValid(g.Marker)) g.Marker.QueueFree();
                ghosts.RemoveAt(i);
            }
        }
    }

    private void UpdateGhostFor(List<UnitGhost> ghosts, Node target, bool visibleNow, Grids currentGrid, bool dead)
    {
        var existing = ghosts.Find(g => g.Target == target);
        if (visibleNow || dead)
        {
            if (existing != null)
            {
                if (dead) { if (IsInstanceValid(existing.Marker)) existing.Marker.QueueFree(); ghosts.Remove(existing); }
                else existing.Dead = false;   // 重新可见：下次循环若又消失，会用新位置重建（先移除再立）
                if (!dead && existing != null && visibleNow) { if (IsInstanceValid(existing.Marker)) existing.Marker.QueueFree(); ghosts.Remove(existing); }
            }
            return;
        }
        if (existing != null) return;   // 已有残影：保留在最后一眼的位置（LAST KNOWN）
        if (currentGrid == null) return;
        var marker = new Label();
        marker.Text = "?";
        marker.AddThemeColorOverride("font_color", new Color(0.65f, 0.65f, 0.72f, 0.75f));
        marker.AddThemeFontSizeOverride("font_size", 18);
        marker.Position = currentGrid.GlobalPosition + new Vector2(6, -8);
        AddChild(marker);
        ghosts.Add(new UnitGhost { Target = target, LastGrid = currentGrid, Marker = marker });
    }
    private HashSet<Grids> visibleGridsThisTurn = new();
    public List<IlluminationEffect> activeIlluminations = new(); // ✅ 活跃照明弹效果

    private GameManager gameManager;
    private GridManager gridManager;
    private UnitManager unitManager;
    private WeaponManager weaponManager;

    private string currentTeam = "Player1";
    private int initRetryCount = 0;
    private const int MAX_INIT_RETRIES = 20;
    public bool isInitialized = false;

    public override void _Ready()
    {
        AddToGroup("fog_of_war_manager");
        CallDeferred(nameof(DeferredInit));
    }

    public void DeferredInit()
    {
        gameManager = GetTree().GetFirstNodeInGroup("game_manager") as GameManager;
        if (gameManager == null)
        {
            initRetryCount++;
            if (initRetryCount < MAX_INIT_RETRIES) { CallDeferred(nameof(DeferredInit)); return; }
        }

        gridManager = gameManager.gridManager;
        unitManager = gameManager.unitManager;
        weaponManager = gameManager.weaponManager;

        if (gridManager?.grids == null || gridManager.grids.Count == 0)
        {
            initRetryCount++;
            if (initRetryCount < MAX_INIT_RETRIES) { CallDeferred(nameof(DeferredInit)); return; }
        }

        CreateFogOverlay();
        isInitialized = true;
        if (isFogOfWarEnabled) CallDeferred(nameof(DelayedRefresh));
        else ClearAllFog();

    }

    private void DelayedRefresh() { RefreshFog(); }

    private ImageTexture CreateSolidTexture(Color color)
    {
        var image = Image.CreateEmpty(1, 1, false, Image.Format.Rgba8);
        image.SetPixel(0, 0, color);
        return ImageTexture.CreateFromImage(image);
    }

    // ========== ✅ 核心：刷新迷雾（全局视野池模式）==========
    public void RefreshFog()
    {
        // ✅ 先同步视角阵营——雾关时也必需：隐身/林地判定依赖 currentTeam，不同步则敌方回合泄隐
        currentTeam = gameManager != null ? TeamHelper.GetPhaseTeamName(gameManager.turnPhase) : "Player1";
        var aiMgr0 = GetTree()?.GetFirstNodeInGroup("ai_manager") as AI_Manager;
        // ✅ 观战判定：双方皆AI → 观战者看全场
        spectatorViewing = aiMgr0 != null && aiMgr0.IsAITeam(TeamHelper.Player1) && aiMgr0.IsAITeam(TeamHelper.Player2);
        if (aiMgr0 != null && aiMgr0.IsAITeam(currentTeam)) currentTeam = TeamHelper.Player;

        if (!isFogOfWarEnabled || gridManager == null) { UpdateUnitVisibility(); ClearAllFog(); return; }   // ✅ 雾关也重估单位可见性

        // ✅ AI 操控时，切换为 P-1 视角（玩家只能看到公开领域）
        var aiManager = GetTree()?.GetFirstNodeInGroup("ai_manager") as AI_Manager;
        if (aiManager != null && aiManager.IsAITeam(currentTeam))
        {
            currentTeam = TeamHelper.Player;
        }

        // ✅ 新：计算全局视野池（单位视野 + 格子视野共享）
        visibleGridsThisTurn = CalculateGlobalVisionPool(currentTeam);

        // ✅ 添加照明弹照亮的格子（所有队伍都可见）
        var illuminatedGrids = CalculateIlluminatedGrids();

        // ✅ 隐身×照明弹：亮格上的隐身单位，永久显形设置则现形
        foreach (var ig in illuminatedGrids)
            if (ig != null)
                foreach (var iu in ig.infantries)
                    if (iu.isStealthed && iu.stealthRevealOnFlare && iu.stealthFlareRevealPermanent)
                        iu.RevealStealth();
        visibleGridsThisTurn.UnionWith(illuminatedGrids);
        var factionEffects = CalculateFactionVisionEffects(currentTeam);
        visibleGridsThisTurn.UnionWith(factionEffects.illuminate);

        if (visibleGridsThisTurn.Count == 0)
        {
            var buildingVision = CalculateBuildingVision(currentTeam);
            visibleGridsThisTurn.UnionWith(buildingVision);
        }

        // 遮盖永远最后结算：普通视野、格子照明和照明弹都不能重新点亮。
        visibleGridsThisTurn.ExceptWith(factionEffects.conceal);

        ApplyFogToGrids();
        // ✅ 探索记忆：本回合可见格并入当前阵营的已探索集合（跨回合保留）
        if (currentTeam != null && visibleGridsThisTurn != null)
        {
            if (!exploredByTeam.TryGetValue(currentTeam, out var exploredSet)) { exploredSet = new HashSet<Grids>(); exploredByTeam[currentTeam] = exploredSet; }
            exploredSet.UnionWith(visibleGridsThisTurn);
        }
        UpdateUnitVisibility();

    }

    // ✅ 核心新增：计算全局视野池（所有单位+格子视野合并）
    public HashSet<Grids> CalculateGlobalVisionPool(string team)
    {
        var visible = new HashSet<Grids>();
        if (gameManager == null) return visible;

        // 1. 收集所有视野提供者（单位+兵器）
        var visionProviders = GetVisionProviders(team);
        foreach (var provider in visionProviders)
        {
            if (provider?.Grid == null) continue;
            var providerVision = CalculateProviderVision(provider);
                // ✅ issue#1 二期：多格单位视野=射程锚点格各自计算取并集（与射程同 Export）
                if (provider is UnitVisionProvider uvp && uvp.Unit != null && uvp.Unit.isMultiTileUnit)
                {
                    foreach (var ac in uvp.Unit.GetAnchorCells())
                    {
                        if (ac == null || ac == provider.Grid) continue;
                        var prevOverride = uvp.OverrideGrid;
                        uvp.OverrideGrid = ac;
                        providerVision.UnionWith(CalculateProviderVision(provider));
                        uvp.OverrideGrid = prevOverride;
                    }
                }
            visible.UnionWith(providerVision);
        }

        // 2. 收集所有格子视野（建筑+瞭望塔）
        var gridVision = CalculateAllGridVision(team);
        visible.UnionWith(gridVision);

        // 2.5 ✅ 兵器雷达模块：己方兵器（或 P-1 公开兵器）的雷达 x-y 范围去雾（开创人令 2026-11-15）
        if (weaponManager?.AllWeapons != null)
            foreach (var w in weaponManager.AllWeapons)
            {
                if (w == null || !IsInstanceValid(w) || w.health <= 0) continue;
                if (w.team != team && !(w.team == TeamHelper.Player && w.isPublicVisionWeapon)) continue;
                if (!w.IsWeaponRadarActive()) continue;
                visible.UnionWith(w.GetWeaponRadarRangeGrids());
            }

        // 2.75 CoW FIRE：火焰为所有势力照亮周围 5 格，不依赖格子上有设施或单位。
        if (gridManager?.grids != null)
            foreach (var fire in gridManager.grids)
                if (fire != null && IsInstanceValid(fire) && fire.gridType == GridType.FIRE)
                    visible.UnionWith(CalculateManhattanVision(fire.GridIndex, 5));

        // 3. 应用特殊格子规则（如需要紧邻视野）
        ApplySpecialGridRulesToSet(visible, visionProviders);

        return visible;
    }

    // ✅ 计算所有格子提供的视野（建筑基础+瞭望塔）
    private HashSet<Grids> CalculateAllGridVision(string team)
    {
        var visible = new HashSet<Grids>();
        if (gridManager?.grids == null) return visible;

        foreach (var grid in gridManager.grids)
        {
            if (grid == null || !IsInstanceValid(grid)) continue;

            if (grid.city == null || string.IsNullOrEmpty(grid.city.facilityTeam)) continue;

            // ✅ 己方建筑提供视野
            if (grid.city.facilityTeam == team)
            {
                var gridVision = grid.CalculateGridVision(gameManager);
                visible.UnionWith(gridVision);
            }
            // ✅ P-1 公共设施：给所有势力提供视野
            else if (grid.city.facilityTeam == TeamHelper.Player || grid.city.isPublicFacility)
            {
                var gridVision = grid.CalculateGridVision(gameManager);
                visible.UnionWith(gridVision);
            }
        }

        return visible;
    }

    // 兼容旧方法
    public HashSet<Grids> CalculateAllVision(string team)
    {
        return CalculateGlobalVisionPool(team);
    }

    public HashSet<Grids> CalculateProviderVision(IVisionProvider provider)
    {
        var visible = new HashSet<Grids>();
        if (provider?.Grid == null || gridManager?.map == null) return visible;

        int baseRange = provider.GetVisionRange();
        if (baseRange < 0) baseRange = 0;

        int bonus = provider.GetVisionBonus();
        int totalRange = baseRange + bonus;

        if (totalRange <= 0) { visible.Add(provider.Grid); return visible; }

        if (provider.VisionMode == VisionMode.Independent && provider is WeaponVisionProvider wvp)
            visible = CalculateIndependentVision(wvp.Weapon, totalRange);
        else
            visible = CalculateManhattanVision(provider.Grid.GridIndex, totalRange);

        bool allowCrossScreens = provider is UnitVisionProvider uv ? uv.Unit?.visionCanCrossScreens == true
            : provider is WeaponVisionProvider wvp2 && wvp2.Weapon?.visionCanCrossScreens == true;
        visible.RemoveWhere(g => !gridManager.IsRangeAllowed(provider.Grid, g, allowCrossScreens));
        ApplySpecialGridRules(visible, provider.Grid.GridIndex);
        return visible;
    }

    private HashSet<Grids> CalculateManhattanVision(Vector2I center, int range)
    {
        var visible = new HashSet<Grids>();
        if (IsValidGrid(center)) { var selfGrid = gridManager.map[center.X, center.Y]; if (selfGrid != null) visible.Add(selfGrid); }
        for (int dx = -range; dx <= range; dx++)
            for (int dy = -range; dy <= range; dy++)
            {
                if (dx == 0 && dy == 0) continue;
                if (Mathf.Abs(dx) + Mathf.Abs(dy) > range) continue;
                var pos = new Vector2I(center.X + dx, center.Y + dy);
                if (IsValidGrid(pos)) { var grid = gridManager.map[pos.X, pos.Y]; if (grid != null) visible.Add(grid); }
            }
        return visible;
    }

    private bool IsValidGrid(Vector2I pos)
    {
        return pos.X >= 0 && pos.X < gridManager.searchRange.X &&
               pos.Y >= 0 && pos.Y < gridManager.searchRange.Y;
    }

    /// <summary>格子势力视野：先汇总照亮与遮盖；调用方必须把遮盖放在所有照明之后扣除。</summary>
    private (HashSet<Grids> illuminate, HashSet<Grids> conceal) CalculateFactionVisionEffects(string team)
    {
        var illuminate = new HashSet<Grids>();
        var conceal = new HashSet<Grids>();
        if (gridManager?.map == null) return (illuminate, conceal);

        foreach (var source in gridManager.map)
        {
            if (source == null || !IsInstanceValid(source) || !source.MatchesFactionVisionTarget(team)) continue;
            int min = Mathf.Max(0, source.factionVisionMinRange);
            int max = Mathf.Max(min, source.factionVisionMaxRange);
            var targetSet = source.factionVisionOperation == FactionVisionOperation.Conceal ? conceal : illuminate;
            for (int dx = -max; dx <= max; dx++)
                for (int dy = -max; dy <= max; dy++)
                {
                    int distance = Mathf.Abs(dx) + Mathf.Abs(dy);
                    if (distance < min || distance > max) continue;
                    var pos = source.GridIndex + new Vector2I(dx, dy);
                    if (!IsValidGrid(pos)) continue;
                    var target = gridManager.map[pos.X, pos.Y];
                    if (target == null || !gridManager.IsRangeAllowed(source, target, source.factionVisionCanCrossScreens)) continue;
                    targetSet.Add(target);
                }
        }
        return (illuminate, conceal);
    }

    public bool IsGridConcealedForTeam(Grids grid, string team)
        => grid != null && CalculateFactionVisionEffects(team).conceal.Contains(grid);

    private List<IVisionProvider> GetVisionProviders(string team)
    {
        var providers = new List<IVisionProvider>();
        if (unitManager?.AllUnits != null)
            foreach (var unit in unitManager.AllUnits)
                if (unit != null && IsInstanceValid(unit) && unit.health > 0)
                {
                    // ✅ P-1 单位：如果 isPublicVisionUnit=true，为所有势力提供视野
                    if (unit.team == team)
                        providers.Add(new UnitVisionProvider(unit));
                    else if (unit.team == TeamHelper.Player && unit.isPublicVisionUnit)
                        providers.Add(new UnitVisionProvider(unit));
                }

        if (weaponManager?.AllWeapons != null)
            foreach (var weapon in weaponManager.AllWeapons)
                if (weapon != null && IsInstanceValid(weapon) && weapon.health > 0)
                {
                    // ✅ P-1 兵器：如果 isPublicVisionWeapon=true，为所有势力提供视野
                    if (weapon.team == team)
                        providers.Add(new WeaponVisionProvider(weapon));
                    else if (weapon.team == TeamHelper.Player && weapon.isPublicVisionWeapon)
                        providers.Add(new WeaponVisionProvider(weapon));
                }
        return providers;
    }

    private HashSet<Grids> CalculateIndependentVision(Weapon weapon, int range)
    {
        var visible = new HashSet<Grids>();
        if (weapon?.grid == null) return visible;
        if (weapon is Laser laser) visible = CalculateLaserVision(laser, range);
        else if (weapon is BlackCannon cannon) visible = CalculateCannonVision(cannon, range);
        else visible = CalculateManhattanVision(weapon.grid.GridIndex, range);
        return visible;
    }

    private HashSet<Grids> CalculateLaserVision(Laser laser, int range)
    {
        var visible = new HashSet<Grids>();
        var center = laser.grid.GridIndex;
        Vector2I[] dirs = { new(0, -1), new(1, 0), new(0, 1), new(-1, 0) };
        foreach (var dir in dirs)
        {
            for (int i = 0; i <= range; i++)
            {
                var pos = center + dir * i;
                if (!IsValidGrid(pos)) break;
                var g = gridManager.map[pos.X, pos.Y];
                if (g != null) visible.Add(g);
                if (g?.gridType == GridType.METEORITE) break;
            }
        }
        visible.Add(laser.grid);
        return visible;
    }

    private HashSet<Grids> CalculateCannonVision(BlackCannon cannon, int range)
    {
        var visible = new HashSet<Grids>();
        if (cannon?.grid == null) return visible;
        var start = cannon.grid.GridIndex;
        var dir = cannon.direction switch
        {
            BlackCannon.CannonDirection.Up => new Vector2I(0, -1),
            BlackCannon.CannonDirection.Right => new Vector2I(1, 0),
            BlackCannon.CannonDirection.Down => new Vector2I(0, 1),
            BlackCannon.CannonDirection.Left => new Vector2I(-1, 0),
            _ => new Vector2I(0, -1)
        };
        var perp = new Vector2I(dir.Y, -dir.X);
        for (int depth = 0; depth <= range; depth++)
        {
            Vector2I center = start + dir * depth;
            int halfWidth = depth;
            for (int w = -halfWidth; w <= halfWidth; w++)
            {
                var pos = center + perp * w;
                if (IsValidGrid(pos)) { var g = gridManager.map[pos.X, pos.Y]; if (g != null) visible.Add(g); }
            }
        }
        return visible;
    }

    private void ApplySpecialGridRules(HashSet<Grids> visible, Vector2I providerPos)
    {
        var toRemove = new List<Grids>();
        foreach (var grid in visible)
        {
            if (grid == null) continue;
            if (grid.requiresAdjacentVision)
            {
                int dist = Mathf.Abs(grid.GridIndex.X - providerPos.X) + Mathf.Abs(grid.GridIndex.Y - providerPos.Y);
                if (dist > 1) toRemove.Add(grid);
            }
        }
        foreach (var grid in toRemove) visible.Remove(grid);
    }

    // ✅ 对集合应用特殊规则（新版本）
    private void ApplySpecialGridRulesToSet(HashSet<Grids> visible, List<IVisionProvider> providers)
    {
        var toRemove = new List<Grids>();
        foreach (var grid in visible)
        {
            if (grid == null || !grid.requiresAdjacentVision) continue;
            // ✅ 强视野豁免：雷达强视野范围内的森林/礁石格免临格判定
            if (Radar.StrongVisionExemptGrids != null && Radar.StrongVisionExemptGrids.Contains(grid)) continue;

            // 检查是否有任何视野提供者紧邻该格子
            bool hasAdjacentProvider = false;
            foreach (var provider in providers)
            {
                if (provider?.Grid == null) continue;
                int dist = Mathf.Abs(grid.GridIndex.X - provider.Grid.GridIndex.X) + 
                          Mathf.Abs(grid.GridIndex.Y - provider.Grid.GridIndex.Y);
                if (dist <= 1) { hasAdjacentProvider = true; break; }
            }

            // 也检查格子自身是否紧邻（格子视野提供者自身就在格子上）
            if (!hasAdjacentProvider)
            {
                int dist = Mathf.Abs(grid.GridIndex.X - grid.GridIndex.X) + 
                          Mathf.Abs(grid.GridIndex.Y - grid.GridIndex.Y);
                if (dist <= 1) hasAdjacentProvider = true; // 格子自身
            }

            if (!hasAdjacentProvider) toRemove.Add(grid);
        }
        foreach (var grid in toRemove) visible.Remove(grid);
    }

    private HashSet<Grids> CalculateBuildingVision(string team)
    {
        var visible = new HashSet<Grids>();
        if (gridManager?.grids == null) return visible;
        foreach (var grid in gridManager.grids)
        {
            if (grid == null || !IsInstanceValid(grid)) continue;

            // ✅ 己方建筑提供视野
            if (grid.city != null && grid.city.facilityTeam == team && TeamHelper.DoesFacilityProvideVision(grid.city.facilityTeam)) 
                visible.Add(grid);

            // ✅ P-1 公共设施：给所有势力提供视野
            if (grid.city != null && (grid.city.facilityTeam == TeamHelper.Player || grid.city.isPublicFacility) && TeamHelper.DoesFacilityProvideVision(grid.city.facilityTeam)) 
                visible.Add(grid);

            // 🗑️ 旧格子瞭望塔系统已退役（2026-11-09 开创人裁决）：isWatchtower/gridVisionMode 字段保留存档兼容，
            // 运行时不再被迷雾消费；环带/方向性视野由 Watchtower 设施（spricts/Watchtower.cs）经
            // grid.CalculateGridVision → city.CalculateFacilityVision 接管（上方两个分支已覆盖）。
        }
        return visible;
    }

    private void ApplyFogToGrids()
    {
        foreach (var kvp in fogSprites)
        {
            var grid = kvp.Key; var sprite = kvp.Value;
            if (grid == null || !IsInstanceValid(grid) || sprite == null || !IsInstanceValid(sprite)) continue;
            bool isVisible = visibleGridsThisTurn.Contains(grid);
            bool isExplored = !isVisible && currentTeam != null
                && exploredByTeam.TryGetValue(currentTeam, out var exSet) && exSet.Contains(grid);
            sprite.Visible = isFogOfWarEnabled && !isVisible;
            // ✅ 三态：可见=无雾块 / 已探索=暗色半透明 / 未知=纯黑默认
            sprite.Modulate = isExplored ? new Color(0.45f, 0.45f, 0.58f, 0.55f) : new Color(1, 1, 1, 1);
        }
    }

    private void UpdateUnitVisibility()
    {
        if (unitManager?.AllUnits != null)
            foreach (var unit in unitManager.AllUnits)
                if (unit != null && IsInstanceValid(unit)) unit.Visible = ShouldShowUnit(unit);
        if (weaponManager?.AllWeapons != null)
            foreach (var weapon in weaponManager.AllWeapons)
                if (weapon != null && IsInstanceValid(weapon)) weapon.Visible = ShouldShowWeapon(weapon);
        MaintainGhosts();   // ✅ 残影维护
    }

    private bool ShouldShowUnit(Infantry unit)
    {
        if (unit.isTransported) return false;
        if (unit.team == currentTeam) return true;
        if (unit.grid == null) return false;
        // ✅ 隐身：按感知规则决定渲染（贴身/同格可见，否则隐藏——AW3规则）。与迷雾开关无关，始终生效
        if (!spectatorViewing && !Infantry.IsVisibleTo(unit, currentTeam, gridManager?.grids)) return false;   // ✅ 隐身门（观战模式豁免）
        if (!isFogOfWarEnabled) return true;   // ✅ 雾关时：隐身门照跑，其余单位照常全显
        return visibleGridsThisTurn.Contains(unit.grid);
    }

    private bool ShouldShowWeapon(Weapon weapon)
    {
        if (weapon.team == currentTeam) return true;
        if (spectatorViewing) return true;   // ✅ 观战模式：兵器全场可见
        if (!isFogOfWarEnabled) return true;   // ✅ 雾关：兵器可见（兵器无隐身概念，AW也如此）
        if (weapon.grid == null) return false;
        return visibleGridsThisTurn.Contains(weapon.grid);
    }

    private void ClearAllFog()
    {
        foreach (var sprite in fogSprites.Values)
            if (sprite != null && IsInstanceValid(sprite)) sprite.Visible = false;
    }

    public void SetFogOfWarEnabled(bool enabled)
    {
        isFogOfWarEnabled = enabled;
        if (!isInitialized || fogSprites == null || fogSprites.Count == 0)
        {
            if (gridManager?.grids != null && gridManager.grids.Count > 0)
            {
                CreateFogOverlay();
                if (fogSprites.Count > 0) isInitialized = true; else return;
            }
            else return;
        }
        if (enabled) RefreshFog();
        else { ClearAllFog(); ShowAllUnits(); }
    }

    private void ShowAllUnits()
    {
        if (unitManager?.AllUnits != null)
            foreach (var unit in unitManager.AllUnits)
                if (unit != null && IsInstanceValid(unit)) unit.Visible = true;
        if (weaponManager?.AllWeapons != null)
            foreach (var weapon in weaponManager.AllWeapons)
                if (weapon != null && IsInstanceValid(weapon)) weapon.Visible = true;
    }

    public void ForceRefresh()
    {
        if (!isInitialized) { DeferredInit(); return; }
        if (isFogOfWarEnabled) RefreshFog();
    }

    private void CreateFogOverlay()
    {
        if (gridManager?.grids == null) return;
        foreach (var kvp in fogSprites)
            if (kvp.Value != null && IsInstanceValid(kvp.Value)) kvp.Value.QueueFree();
        fogSprites.Clear();

        var fogTexture = CreateSolidTexture(fogColor);
        foreach (var grid in gridManager.grids)
        {
            if (grid == null || !IsInstanceValid(grid)) continue;
            var existing = grid.GetNodeOrNull<Sprite2D>("FogOverlay");
            if (existing != null) existing.QueueFree();
            var fogSprite = new Sprite2D();
            fogSprite.Name = "FogOverlay";
            fogSprite.Texture = fogTexture;
            fogSprite.Modulate = fogColor;
            float scaleX = gridManager.gridSize.X;
            float scaleY = gridManager.gridSize.Y;
            fogSprite.Scale = new Vector2(scaleX, scaleY);
            fogSprite.Centered = false;
            fogSprite.ZIndex = 50;
            fogSprite.Position = Vector2.Zero;
            fogSprite.Visible = isFogOfWarEnabled;
            grid.AddChild(fogSprite);
            fogSprites[grid] = fogSprite;
        }
    }

    public bool IsGridVisible(Grids grid)
    {
        if (!isFogOfWarEnabled) return true;
        if (grid == null) return false;
        return visibleGridsThisTurn.Contains(grid);
    }

    public bool IsGridVisibleForTeam(Grids grid, string team)
    {
        if (!isFogOfWarEnabled) return true;
        if (grid == null) return false;
        var vision = CalculateGlobalVisionPool(team);
        vision.UnionWith(CalculateIlluminatedGrids());
        var factionEffects = CalculateFactionVisionEffects(team);
        vision.UnionWith(factionEffects.illuminate);
        vision.ExceptWith(factionEffects.conceal);
        return vision.Contains(grid);
    }

    public void OnTurnChanged() { RefreshFog(); }   // ✅ 统一入口：阵营同步+可见性重估，与雾开关无关
    public void OnUnitMoved() { RefreshFog(); }

    public string GetGridVisionStatus(Grids grid, string team)
    {
        if (!isFogOfWarEnabled) return TranslateGroup.T("无迷雾");
        var vision = CalculateGlobalVisionPool(team);
        if (vision.Contains(grid)) return TranslateGroup.T("视野内");
        if (grid.city != null && grid.city.facilityTeam == team) return TranslateGroup.T("建筑视野");
        return TranslateGroup.T("战争迷雾");
    }


    // ✅ 计算所有照明弹照亮的格子
    // ✅ 供隐身模块查询：某格当前是否被照明弹照亮
    public bool IsGridIlluminated(Grids g)
    {
        if (g == null || activeIlluminations == null || activeIlluminations.Count == 0) return false;
        // ✅ 性能：直接按曼哈顿距离判定，不再每次重建全图照亮集合（结果与 CalculateIlluminatedGrids 一致）
        foreach (var effect in activeIlluminations)
        {
            if (effect?.centerGrid == null) continue;
            if (effect.rangeOriginGrid != null && gridManager != null && !gridManager.IsRangeAllowed(effect.rangeOriginGrid, g, effect.allowCrossScreens)) continue;
            int dist = Mathf.Abs(g.GridIndex.X - effect.centerGrid.GridIndex.X) + Mathf.Abs(g.GridIndex.Y - effect.centerGrid.GridIndex.Y);
            if (dist <= effect.maxRange && dist >= effect.minRange) return true;
        }
        return false;
    }

    private HashSet<Grids> CalculateIlluminatedGrids()
    {
        var visible = new HashSet<Grids>();
        if (gridManager?.map == null) return visible;

        foreach (var effect in activeIlluminations)
        {
            if (effect?.centerGrid == null) continue;
            
            // 使用 Manhattan 距离计算照明范围（maxRange 外圈 - minRange 内圈）
            int maxRange = effect.maxRange;
            int minRange = effect.minRange;
            var center = effect.centerGrid.GridIndex;
            
            for (int dx = -maxRange; dx <= maxRange; dx++)
            {
                for (int dy = -maxRange; dy <= maxRange; dy++)
                {
                    int dist = Mathf.Abs(dx) + Mathf.Abs(dy);
                    if (dist > maxRange) continue;
                    if (dist < minRange) continue; // 排除内圈（与UI黄色范围一致）
                    var pos = new Vector2I(center.X + dx, center.Y + dy);
                    if (pos.X >= 0 && pos.X < gridManager.searchRange.X &&
                        pos.Y >= 0 && pos.Y < gridManager.searchRange.Y)
                    {
                        var g = gridManager.map[pos.X, pos.Y];
                        if (g == null) continue;
                        if (effect.rangeOriginGrid != null && !gridManager.IsRangeAllowed(effect.rangeOriginGrid, g, effect.allowCrossScreens)) continue;
                        visible.Add(g);
                    }
                }
            }
        }
        return visible;
    }

    // ✅ 大回合结束时处理照明弹效果过期
    public void OnBigTurnEnd()
    {
        if (activeIlluminations.Count == 0) return;

        var expired = new List<IlluminationEffect>();
        foreach (var effect in activeIlluminations)
        {
            effect.remainingTurns--;
            if (effect.remainingTurns <= 0)
            {
                expired.Add(effect);
            }
        }

        foreach (var e in expired)
        {
            activeIlluminations.Remove(e);
        }

        if (expired.Count > 0 && isFogOfWarEnabled)
        {
            RefreshFog();
        }
    }

    // ✅ 添加新的照明弹效果
    public void AddIllumination(Grids center, int minR, int maxR, int duration, bool allowCrossScreens = false)
    {
        if (center == null || duration <= 0) return;
        activeIlluminations.Add(new IlluminationEffect(center, minR, maxR, duration, allowCrossScreens));
        if (isFogOfWarEnabled) RefreshFog();
    }

// ========== 视野提供者接口 ==========
public interface IVisionProvider
{
    Grids Grid { get; }
    int GetVisionRange();
    int GetVisionBonus();
    VisionMode VisionMode { get; }
}

public class UnitVisionProvider : IVisionProvider
{
    private Infantry unit;
    /// <summary>issue#1 二期：视野锚点格覆写（null=单位锚点格；多格单位逐锚点计算时临时设置）</summary>
    public Grids OverrideGrid;
    public Grids Grid => OverrideGrid ?? unit?.grid;
    public VisionMode VisionMode => VisionMode.Normal;

    public UnitVisionProvider(Infantry unit) { this.unit = unit; }
    public Infantry Unit => unit;

    public int GetVisionRange()
    {
        if (unit == null) return 0;
        return unit.ActualVisionRange;
    }

    public int GetVisionBonus()
    {
        if (unit == null || unit.grid == null) return 0;
        // ✅ 使用单位专属的地形加成（或全局回退）
        int bonus = 0;
        bonus += unit.GetTerrainVisionBonus(unit.grid.gridType);  // 单位×地形加成
        bonus += unit.grid.visionBonus;                           // 格子额外加成
        if (unit.grid.gridType == GridType.WASTE_PIPESEAM) bonus += 1; // CoW WASTE_WELD：视野 +1
        bonus += VisionConfig.GetUnitTypeVisionBonus(unit.TemplateId); // 单位类型加成
        return bonus;
    }
}

public class WeaponVisionProvider : IVisionProvider
{
    private Weapon weapon;
    public Grids Grid => weapon?.grid;
    public Weapon Weapon => weapon;

    public VisionMode VisionMode
    {
        get
        {
            if (weapon == null) return VisionMode.Normal;
            if (weapon.visionMode == VisionMode.Independent) return VisionMode.Independent;
            if (VisionConfig.IsWeaponIndependentMode(weapon.GetType().Name)) return VisionMode.Independent;
            return VisionMode.Normal;
        }
    }

    public WeaponVisionProvider(Weapon weapon) { this.weapon = weapon; }

    public int GetVisionRange()
    {
        if (weapon == null) return 0;
        return weapon.ActualVisionRange;
    }

    public int GetVisionBonus()
    {
        if (weapon == null || weapon.grid == null) return 0;
        int bonus = 0;
        // ✅ 兵器也使用专属地形加成
        if (weapon is BlackCannon bc && bc.overrideGlobalTerrainBonus && bc.weaponTerrainVisionBonus != null)
        {
            if (bc.weaponTerrainVisionBonus.TryGetValue(weapon.grid.gridType, out int b)) bonus += b;
        }
        else if (weapon is Laser lz && lz.overrideGlobalTerrainBonus && lz.weaponTerrainVisionBonus != null)
        {
            if (lz.weaponTerrainVisionBonus.TryGetValue(weapon.grid.gridType, out int b)) bonus += b;
        }
        else
        {
            bonus += VisionConfig.GetWeaponTerrainVisionBonus(weapon.GetType().Name, weapon.grid.gridType);
        }
        bonus += weapon.grid.visionBonus;
        return bonus;
    }
}
}
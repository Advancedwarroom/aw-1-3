from pathlib import Path
import re
import sys

ROOT = Path(__file__).resolve().parents[1]
SCRIPTS = ROOT / "spricts"
ART = ROOT / "art" / "Grids" / "地形" / "cow"
errors = []
checks = 0


def check(condition, message):
    global checks
    checks += 1
    if not condition:
        errors.append(message)


def read(relative):
    return (ROOT / relative).read_text(encoding="utf-8-sig")


new_types = [
    "DESERT_ROCK", "PLAINS_DESTROYED", "PLAINS_PLASMA",
    "FOREST1", "FOREST2", "FOREST3", "DESERT_FOREST1",
    "SNOW_FOREST1", "SNOW_FOREST2", "BRIDGE1", "BRIDGE2",
    "STREET1", "DESERT_PATH1",
]

grids = read("spricts/Grids.cs")
enum_body = re.search(r"public enum GridType\s*\{(.*?)\}", grids, re.S).group(1)
enum_ordered = [item.strip().split("=")[0].strip() for item in re.sub(r"//.*", "", enum_body).split(",") if item.strip()]
enum_names = set(enum_ordered)
config = read("spricts/TerrainEditor/TerrainEditor.GlobalConfig.cs")
available_body = config.split("private readonly GridType[] availableTerrainTypes", 1)[1].split("};", 1)[0]
style = read("spricts/TerrainStyleManager.cs")
menu = read("spricts/TerrainEditor/TerrainEditor.TerrainMenu.cs")
catalog = read("spricts/TerrainCatalog.cs")

for name in new_types:
    check(name in enum_names, f"枚举缺少 {name}")
    check(f"GridType.{name}" in available_body, f"编辑器列表缺少 {name}")
    check(f"[GridType.{name}]" in style, f"CoW 目录缺少 {name}")
    check(f"GridType.{name} =>" in menu, f"显示名缺少 {name}")
    check(f"GridType.{name}" in catalog, f"功能回退缺少 {name}")

# 与 ResolveUncached 相同的关键候选，直接验证磁盘上的真实素材。
static_assets = {
    "mountain/desert_rock.png",
    "plains/plains+destroyed.png",
    "plains/plains+plasma.png",
    "forest/forest_style1.png",
    "forest/forest_style0.png",
    "forest/forest_style3.png",
    "desert_forest/desert_forest+style0.png",
    "snow_forest/snow_forest+style0.png",
    "snow_forest/snow_forest+style2.png",
}
for relative in sorted(static_assets):
    check((ART / relative).is_file(), f"素材缺失 {relative}")

mask_names = []
for mask in range(16):
    parts = [name for bit, name in ((1, "N"), (2, "E"), (4, "S"), (8, "W")) if mask & bit]
    mask_names.append("+".join(parts))

for directory, base in (
    ("bridge", "bridge+style0"),
    ("bridge", "bridge+style1"),
    ("street", "street+style0"),
    ("street", "street+style1"),
    ("desert_path", "desert_path+style0"),
    ("desert_path", "desert_path+style1"),
    ("plains", "plains+plasma"),
):
    for suffix in mask_names:
        filename = f"{base}+{suffix}.png" if suffix else f"{base}.png"
        check((ART / directory / filename).is_file(), f"方向素材缺失 {directory}/{filename}")

# 桥方向会被折叠为横、竖或四通；旧桥只验证实际会解析到的三种。
for suffix in ("E+W", "N+S", "N+E+S+W"):
    check((ART / "bridge" / f"bridge_river+{suffix}.png").is_file(), f"旧桥素材缺失 {suffix}")

for directory, base in (
    ("pipeline", "weld"),
    ("desert_pipeline", "desert_weld"),
    ("snow_Pipeline", "snow_weld"),
    ("waste_Pipeline", "waste_weld"),
    ("wall", "weak_wall"),
):
    for suffix in ("E+W", "N+S"):
        check((ART / directory / f"{base}+{suffix}.png").is_file(), f"横竖素材缺失 {directory}/{base}+{suffix}.png")

# 加载顺序和编辑器回归点。
for relative in (
    "spricts/TerrainEditor/TerrainEditor.MapBootParse.cs",
    "spricts/TerrainEditor/TerrainEditor.MapCompactFormat.cs",
    "spricts/TerrainEditor/TerrainEditor.MapImport.cs",
    "spricts/TerrainEditor/TerrainEditor.MapImportAWBW.cs",
    "spricts/TerrainEditor/TerrainEditor.MapImportAWME.cs",
    "spricts/TerrainEditor/TerrainEditor.SavedData.cs",
    "spricts/ExtraSave.cs",
):
    check("FinalizeLoadedTerrain" in read(relative), f"加载收尾缺失 {relative}")

visual_method = menu.split("public void UpdateGridVisual(Grids grid)", 1)[1]
check("TerrainTarget.SyncGrid" not in visual_method, "UpdateGridVisual 仍会重复生成地形目标")
check("ApplyFromGameManager(gm)" not in grids, "逐格渲染仍会覆盖编辑器气候画笔")
check("if (gridType == GridType.CREEPER) return GetMoveCost(GridType.GROUND);" in read("spricts/Infantry/Infantry.Movement.cs"), "藤蔓移动别名缺失")
check("GridType.CREEPER => GridType.WASTELAND" not in catalog, "藤蔓仍错误继承荒地规则")

# 轻量词法括号检查：忽略注释和普通/原始字符串内容，不能替代 C# 编译。
def strip_comments_and_literals(text):
    out = []
    i = 0
    state = "code"
    while i < len(text):
        c = text[i]
        n = text[i + 1] if i + 1 < len(text) else ""
        if state == "code":
            if c == "/" and n == "/":
                state = "line_comment"; out.extend("  "); i += 2; continue
            if c == "/" and n == "*":
                state = "block_comment"; out.extend("  "); i += 2; continue
            if c == '@' and n == '"':
                state = "verbatim"; out.extend("  "); i += 2; continue
            if c == '"':
                state = "string"; out.append(" "); i += 1; continue
            if c == "'":
                state = "char"; out.append(" "); i += 1; continue
            out.append(c); i += 1; continue
        if state == "line_comment":
            if c == "\n": state = "code"; out.append("\n")
            else: out.append(" ")
            i += 1; continue
        if state == "block_comment":
            if c == "*" and n == "/": state = "code"; out.extend("  "); i += 2
            else: out.append("\n" if c == "\n" else " "); i += 1
            continue
        if state == "verbatim":
            if c == '"' and n == '"': out.extend("  "); i += 2
            elif c == '"': state = "code"; out.append(" "); i += 1
            else: out.append("\n" if c == "\n" else " "); i += 1
            continue
        if state in ("string", "char"):
            quote = '"' if state == "string" else "'"
            if c == "\\": out.extend("  "); i += 2
            elif c == quote: state = "code"; out.append(" "); i += 1
            else: out.append("\n" if c == "\n" else " "); i += 1
    return "".join(out)

changed_cs = [
    "spricts/Grids.cs", "spricts/GridManager.cs", "spricts/TerrainCatalog.cs",
    "spricts/TerrainStyleManager.cs", "spricts/TerrainTarget.cs",
    "spricts/TerrainEditor/TerrainEditor.GlobalConfig.cs",
    "spricts/TerrainEditor/TerrainEditor.TerrainMenu.cs",
    "spricts/TerrainEditor/TerrainEditor.TerrainPicker.cs",
    "spricts/TerrainEditor/TerrainEditor.BatchTerrain.cs",
    "spricts/TerrainEditor.cs",
    "spricts/MapEditorHelper/MapEditorHelper.SelectPaste.cs",
    "spricts/MapEditorHelper/MapEditorHelper.AreaFill.cs",
    "spricts/MapEditorHelper/MapEditorHelper.ShapeFill.cs",
    "spricts/MapEditorHelper/MapEditorHelper.UndoRedo.cs",
    "spricts/MapEditorTypes.cs",
    "spricts/Infantry/Infantry.Movement.cs",
    "spricts/Infantry/Infantry.Combat.cs",
    "spricts/FogOfWarManager.cs", "spricts/VisionConfig.cs",
    "spricts/COSystem/WeatherSystem.cs", "spricts/Weapon.cs",
    "spricts/Grids.TerrainModules.cs", "spricts/Weapon.UnitEffects.cs",
    "spricts/EntityDestructionBinding.cs", "spricts/ExportPersistenceCodec.cs",
    "spricts/WeaponManager.cs", "spricts/TerrainTarget.cs",
    "spricts/Infantry.cs", "spricts/Infantry/Infantry.Vision.cs",
    "spricts/Infantry/Infantry.Ammo.cs", "spricts/Facility.DeathTransform.cs",
    "spricts/GridManager/GridManager.Movement.cs",
    "spricts/GridManager/GridManager.MoveRange.cs",
    "spricts/GridManager/GridManager.Squad.cs",
    "spricts/GameManager/GameManager.Turn.cs",
    "spricts/GameManager/GameManager.SquadCombat.cs",
    "spricts/TerrainEditor/TerrainEditor.GridPropertyEditor.cs",
    "spricts/TerrainEditor/TerrainEditor.PropertyEditor.cs",
    "spricts/TerrainEditor/TerrainEditor.SpawnDestroy.cs",
]
for relative in changed_cs:
    code = strip_comments_and_literals(read(relative))
    for opening, closing in (("{", "}"), ("(", ")"), ("[", "]")):
        balance = 0
        minimum = 0
        for char in code:
            if char == opening: balance += 1
            elif char == closing: balance -= 1
            minimum = min(minimum, balance)
        check(balance == 0 and minimum == 0, f"括号不平衡 {relative}: {opening}{closing}={balance}, 最低 {minimum}")

# 势力视野、藤蔓、兵器迁移、单位增减与摧毁绑定。
terrain_modules = read("spricts/Grids.TerrainModules.cs")
fog = read("spricts/FogOfWarManager.cs")
weapon = read("spricts/Weapon.cs")
effects = read("spricts/Weapon.UnitEffects.cs")
binding = read("spricts/EntityDestructionBinding.cs")
grid_editor = read("spricts/TerrainEditor/TerrainEditor.GridPropertyEditor.cs")
property_editor = read("spricts/TerrainEditor/TerrainEditor.PropertyEditor.cs")
codec = read("spricts/ExportPersistenceCodec.cs")

for name in (
    "factionVisionEnabled", "factionVisionOperation", "factionVisionOwnerTeam",
    "factionVisionTargetMode", "factionVisionSpecifiedTeam", "factionVisionIncludeFriendly",
    "factionVisionIncludeEnemy", "factionVisionIncludeAllied", "factionVisionMinRange",
    "factionVisionMaxRange", "creeperDamageHp", "creeperMinimumHp", "creeperCanDestroy",
):
    check(f"[Export] public" in terrain_modules and name in terrain_modules, f"格子模块未 Export：{name}")
    check(name in grid_editor, f"格子属性编辑器缺少：{name}")
check("MatchesTeamRelation" in terrain_modules, "势力视野未复用三军关系判定")
check("CalculateFactionVisionEffects" in fog, "势力视野范围计算未接入迷雾")
check("visibleGridsThisTurn.ExceptWith(factionEffects.conceal)" in fog, "遮盖未最终扣除")
check(fog.index("visibleGridsThisTurn.ExceptWith(factionEffects.conceal)") > fog.index("visibleGridsThisTurn.UnionWith(illuminatedGrids)"), "遮盖早于照明弹，结算顺序错误")
check("creeperCanDestroy ? 0 : Mathf.Min(oldHealth" in grids, "藤蔓保底/可摧毁分支缺失")
check("unit.health - 10" not in grids, "藤蔓仍写死扣 1 HP")
check("unit.TryFlee()" in grids and "creeperCanDestroy" in grids, "藤蔓摧毁未走正常死亡流程")

for removed in ("METEORITE", "PIPESEAM", "DESERT_PIPESEAM", "SNOW_PIPESEAM", "WASTE_PIPESEAM"):
    check(f"GridType.{removed}" not in available_body, f"地形列表仍包含兵器入口 {removed}")
weapon_scenes = {
    "MeteoriteWeapon.tscn": ("METEORITE", "Meteor_0.png"),
    "PipeSeamWeapon.tscn": ("PIPESEAM", "PipeSeam.png"),
    "DesertPipeSeamWeapon.tscn": ("DESERT_PIPESEAM", "DesertPipeSeam_0.png"),
    "SnowPipeSeamWeapon.tscn": ("SNOW_PIPESEAM", "SnowPipeSeam_0.png"),
    "WastePipeSeamWeapon.tscn": ("WASTE_PIPESEAM", "WastePipeSeam_0.png"),
}
for filename, (terrain_name, texture_name) in weapon_scenes.items():
    relative = f"Prefabs/{filename}"
    check(f"res://Prefabs/{filename}" in config, f"Weapons 列表缺少 {filename}")
    scene_path = ROOT / relative
    check(scene_path.is_file(), f"兵器场景缺失 {relative}")
    if scene_path.is_file():
        scene = read(relative)
        match = re.search(r"boundTerrain\s*=\s*(\d+)", scene)
        check(match is not None and int(match.group(1)) == enum_ordered.index(terrain_name), f"{filename} 地形枚举错误")
        check("applyTerrainOnBind = true" in scene, f"{filename} 未开启放置绑定地形")
        check(texture_name in scene and (ROOT / "art" / "Grids" / "地形" / texture_name).is_file(), f"{filename} 贴图缺失")
check("applyTerrainOnBind = false" in read("spricts/TerrainTarget.cs"), "自动地形目标会在读档时重置地形")
check("base.AllowsPassage(mover)" in read("spricts/TerrainTarget.cs"), "地形目标绕过兵器白名单")
check("wBlk.AllowsPassage(requestingUnit)" in read("spricts/GridManager/GridManager.Movement.cs"), "移动主链未统一兵器通行判定")
check("movementBlockWhitelist.Contains(mover.UnitTypeId)" in weapon, "兵器基类未实现通行白名单")

for name in (
    "unitFirepowerDelta", "unitFlatDefenseDelta", "unitPercentDefenseDelta", "unitMovementDelta",
    "unitVisionDelta", "unitFuelDeltaPerTurn", "unitFuelCanOverMax", "unitAmmoKindEnabled",
    "unitAmmoDeltaPerTurn", "unitEffectWhitelist",
):
    check(name in effects, f"兵器单位增减字段缺失 {name}")
for relative, token in (
    ("spricts/Infantry/Infantry.Combat.cs", "GetFirepowerDelta"),
    ("spricts/Infantry/Infantry.Combat.cs", "GetFlatDefenseDelta"),
    ("spricts/Infantry/Infantry.Combat.cs", "GetPercentDefenseDelta"),
    ("spricts/Infantry/Infantry.Vision.cs", "GetVisionDelta"),
    ("spricts/GridManager/GridManager.MoveRange.cs", "GetMovementDelta"),
    ("spricts/GridManager/GridManager.Movement.cs", "GetMovementDelta"),
    ("spricts/GridManager/GridManager.Squad.cs", "GetMovementDelta"),
    ("spricts/GameManager/GameManager.Turn.cs", "ApplyTurnResources"),
):
    check(token in read(relative), f"兵器效果未接入 {relative}: {token}")
check("弹种一键全选" in property_editor and "全不选" in property_editor, "弹种一键全选/全不选缺失")
check("CreateWeaponAmmoSelectionEditor" in property_editor and "CreateWeaponAmmoDeltaEditor" in property_editor, "弹种图形编辑器缺失")
check("typeof(bool[])" in codec and "typeof(int[])" in codec, "弹种数组存档类型未注册")
check("JsonSerializer.Deserialize<bool[]>" in codec and "JsonSerializer.Deserialize<int[]>" in codec, "弹种数组读档解码缺失")

for class_name in ("Infantry", "Facility", "Weapon", "Grids"):
    check(f"public partial class {class_name}" in binding, f"摧毁绑定未覆盖 {class_name}")
for relative in (
    "spricts/Infantry.cs", "spricts/Facility.DeathTransform.cs", "spricts/Weapon.cs", "spricts/TerrainCatalog.cs",
):
    check("DestructionBindingRuntime.NotifyDestroyed" in read(relative), f"真实摧毁通知缺失 {relative}")
check("ActiveSources" in binding and "ShouldBlockUnitOperations" in binding, "摧毁绑定防循环/编辑删除保护缺失")
check("source == destroyed" in binding, "摧毁绑定未防止自绑定重复死亡")
check("targetGrid.X >= 0" in binding, "名称绑定不支持跟随移动单位")
check("terrain.gridType = GridType.GROUND" in binding and "terrain.QueueFree" not in binding, "地形消失未安全恢复平原")
check("destroyBindingTargetGrid" in grid_editor, "格子摧毁绑定未接入编辑器")
spawn_destroy = read("spricts/TerrainEditor/TerrainEditor.SpawnDestroy.cs")
check("GridType oldTerrainW = grid.gridType" in spawn_destroy, "新兵器放置未保留旧地形供撤销")
check("PushEditorAction(EditorActionType.PlaceWeapon, grid, oldTerrainW" in spawn_destroy, "新兵器撤销仍使用放置后的地形")
check("GridType oldTerrainBeforeDelete" in spawn_destroy, "删除地形兵器未保留旧地形供撤销")
check('propertyName is "unitEffectsEnabled" or "unitVisionDelta" or "unitEffectWhitelist"' in property_editor, "兵器视野修改后未刷新迷雾预览")

# 格子/单位视觉坐标：根节点统一在格原点，视觉子节点自己承担半格居中。
unit_manager = read("spricts/UnitManager.cs")
spawn_menu = read("spricts/TerrainEditor/TerrainEditor.SpawnMenu.cs")
spawn_saved = read("spricts/TerrainEditor/TerrainEditor.SavedData.cs")
map_serialization = read("spricts/MapEditorHelper/MapEditorHelper.Serialization.cs")
movement = read("spricts/GridManager/GridManager.Movement.cs")
check("public void SnapUnitToGrid(Infantry unit, Grids grid)" in unit_manager, "缺少统一单位落点入口")
check("unit.Position = grid.Position;" in unit_manager, "统一落点未使用格子原点")
check("unit.Position = grid.Position + new Vector2(16" not in unit_manager, "单位根节点被重复补偿半格")
check("if (unit.squadId <= 0) SnapUnitToGrid(unit, unit.grid);" in unit_manager, "已绑定单位错位不会自动纠正")
check("SnapUnitToGrid(unit, targetGrid);" in unit_manager, "绑定结束未统一吸附")
check("SnapUnitToGrid(unit, grid);" in unit_manager, "动态生成未统一吸附")
check("gameManager.unitManager.SnapUnitToGrid(unit, grid);" in spawn_destroy, "编辑器生成未统一吸附")
check("gameManager.unitManager.SnapUnitToGrid(unit, grid);" in spawn_saved, "读档生成未统一吸附")
check(map_serialization.index("SnapUnitToGrid(unit, grid)") < map_serialization.index("BindUnitToGrid(unit, true)"), "复制粘贴仍然先绑定后落位")
check("unitManager.SnapUnitToGrid(infantry, path[0])" in movement, "移动起点未统一吸附")
check("unitManager.SnapUnitToGrid(infantry, to)" in movement, "移动终点未统一吸附")
check("Position = anim.Position" in spawn_menu and "Position = sprite.Position" in spawn_menu, "幽灵预览丢失原场景视觉位置")
check("Centered = info.Centered" in spawn_menu and "Offset = info.Offset" in spawn_menu, "幽灵预览丢失贴图锚点")
check("spawnGhost.Position = grid.Position + spawnGhostVisualPosition;" in spawn_menu, "幽灵预览仍把格原点误当贴图中心")
for scene_name in ("infantry(1).tscn", "light_tank.tscn", "oozium.tscn", "apc.tscn"):
    scene_text = read(f"Prefabs/{scene_name}")
    check("position = Vector2(16, 16)" in scene_text, f"{scene_name} 视觉子节点未按半格居中")
check("position = Vector2(16, 16)" in read("Prefabs/grid.tscn"), "格子碰撞中心与 32×32 格原点不一致")

print(f"地形静态检查：{checks - len(errors)}/{checks} 项通过")
if errors:
    print("\n".join(f"FAIL: {error}" for error in errors))
    sys.exit(1)
print("新增地形、注册入口、方向素材和关键修复链路均通过静态检查。")

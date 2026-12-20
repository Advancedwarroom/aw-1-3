using Godot;
using System.Linq;

/// <summary>可破坏地形自带的 100 HP 中立目标；不显示独立 sprite，只复用地形贴图与 HP 标签。</summary>
public partial class TerrainTarget : Weapon
{
    [ExportGroup("兵器地形绑定")]
    [Export] public bool applyTerrainOnBind = false; // 自动生成的旧地形目标=false，防止读档重置地形
    [Export] public GridType boundTerrain = GridType.GROUND;

    public override bool AllowsPassage(Infantry mover) => base.AllowsPassage(mover);

    public static void SyncGrid(Grids grid)
    {
        if (grid == null || !GodotObject.IsInstanceValid(grid) || !grid.IsInsideTree()) return;
        var gm = grid.GetTree()?.GetFirstNodeInGroup("game_manager") as GameManager;
        var manager = gm?.weaponManager;
        if (manager == null) return;

        grid.weapons.RemoveAll(w => w == null || !GodotObject.IsInstanceValid(w));
        if (grid.weapon != null && !GodotObject.IsInstanceValid(grid.weapon)) grid.weapon = null;
        if (grid.weapon == null) grid.weapon = grid.weapons.FirstOrDefault();
        var generated = grid.weapons.OfType<TerrainTarget>().ToList();
        bool hasLegacyWeapon = grid.weapons.Any(w => w is not TerrainTarget);
        if (!TerrainCatalog.IsDestructible(grid.gridType) || hasLegacyWeapon)
        {
            foreach (var old in generated)
            {
                manager.UnregisterWeapon(old);
                if (grid.weapon == old)
                    grid.weapon = grid.weapons.FirstOrDefault(w => w != null && GodotObject.IsInstanceValid(w));
            }
            return;
        }
        if (generated.Count > 0) return;

        var target = new TerrainTarget
        {
            Name = $"TerrainTarget_{grid.GridIndex.X}_{grid.GridIndex.Y}",
            team = TeamHelper.Player0,
            maxHealth = 100,
            health = 100,
            maxAttacksPerTurn = 0,
            remainingAttacks = 0,
            canRotate = false,
            contributesToVictory = false,
            allowAllPass = true,
            useConfigVision = false,
            visionRange = 0,
            Position = grid.Position,
        };
        var hpLabel = new Label
        {
            Name = "HpLabel",
            Position = new Vector2(2, -10),
            Size = new Vector2(28, 22),
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        hpLabel.AddThemeFontSizeOverride("font_size", 12);
        target.AddChild(hpLabel);
        manager.weaponsNode ??= manager.GetNodeOrNull("Weapons") ?? manager;
        manager.weaponsNode.AddChild(target);
        if (!manager.BindWeaponToGrid(target))
        {
            target.QueueFree();
            return;
        }
        if (!manager.AllWeapons.Contains(target)) manager.AllWeapons.Add(target);
        target.OnClickWeapon = gm.OnSelectWeapon;
    }

    public static void SyncAll(GridManager gridManager)
    {
        if (gridManager?.map == null) return;
        foreach (var grid in gridManager.map) SyncGrid(grid);
    }
}

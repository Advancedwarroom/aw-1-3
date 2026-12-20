using Godot;
using System.Diagnostics;
using System.Threading.Tasks;

// ✅ 方案甲（2026-11-15）：分帧版 ResizeMap——逐行实例化格子并上报 BootMapLoader 进度。
// 与 GridManager.ResizeMap（同步权威版）逐步对应：改生成逻辑需两边同步改。
// 目的：消灭 change_scene_to_packed 携带 700+ 格子子节点时的原子实例化黑块（开盘加载大头）。
public partial class GridManager
{
    public async Task ResizeMapChunked(int newWidth, int newHeight, BootMapLoader boot)
    {
        teleportLinks.Clear();
        if (GridsNode == null) return;

        // 1. 删除旧格子（同 ResizeMap）
        var oldChildren = GridsNode.GetChildren();
        foreach (var child in oldChildren)
        {
            if (child is Grids g)
            {
                GridsNode.RemoveChild(g);
                g.Free();
            }
        }
        grids.Clear();
        map = null;

        // 2. 设置尺寸
        searchRange = new Vector2I(newWidth, newHeight);

        // 3. 逐格实例化并上报进度；按时间片让帧，避免宽地图整行生成造成长时间卡顿。
        var gridScene = GD.Load<PackedScene>("res://Prefabs/grid.tscn");
        if (gridScene == null) { GD.PushError("[Boot] grid.tscn 缺失"); return; }
        var frameBudget = Stopwatch.StartNew();

        for (int y = 0; y < newHeight; y++)
        {
            for (int x = 0; x < newWidth; x++)
            {
                if (IsInsideAnyScreen(x, y))
                {
                    var grid = gridScene.Instantiate<Grids>();
                    grid.Name = $"Grid_{x}_{y}";
                    grid.Position = new Godot.Vector2(startPos.X + x * gridSize.X, startPos.Y + y * gridSize.Y);
                    grid.gridType = GridType.GROUND;
                    grid.GridIndex = new Vector2I(x, y);
                    GridsNode.AddChild(grid);
                }
                // 分母包含全部地图坐标；屏幕外的坐标也记为已检查，保证最终能到 500。
                boot?.Tick(1);
                if (frameBudget.ElapsedMilliseconds >= 8)
                {
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    frameBudget.Restart();
                }
            }
        }

        // 4. 重建索引（同 ResizeMap 尾部）
        Init();
    }
}

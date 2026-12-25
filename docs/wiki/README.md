# AW1-3 格战 · Code Wiki

> 本 Wiki 面向接手本项目的工程师 / AI：从整体架构到关键类与函数，说明这套 Godot 4.7 + C# 回合制策略游戏是如何组织、启动、运行与扩展的。
>
> 代码规模：约 374 个 C# 文件、8.4 万行；97 个 `.tscn` 场景；10 个 GDScript（入口/测试）。全部玩法代码位于 [`spricts/`](../../spricts)。

## 目录

| 章节 | 内容 |
|---|---|
| [01 架构总览](01-架构总览.md) | 技术栈、分层、核心对象关系、模块化组织方式 |
| [02 启动流程与场景结构](02-启动流程与场景结构.md) | Autoload、loading_screen → main 两级启动、main.tscn 节点树 |
| [03 核心游戏循环](03-核心游戏循环.md) | GameManager 回合/阶段、GridManager、Grids、TeamHelper、Facility |
| [04 单位与战斗系统](04-单位与战斗系统.md) | Infantry、Weapon、伤害公式、ActionMenu、特殊兵器 |
| [05 AI 系统](05-AI系统.md) | AI_Manager 的分阶段规划、寻路、估值、执行 |
| [06 地图编辑器与存档系统](06-地图编辑器与存档系统.md) | TerrainEditor 42 个 partial、紧凑地图格式、ExtraSave 持久化 |
| [07 元系统](07-元系统-CO-生存-战役-天气-迷雾.md) | CO 三十模块、生存模式、战役记账、天气、迷雾、天赋、周挑战 |
| [08 可插拔模块体系](08-可插拔模块体系.md) | Export 字段驱动的机制模块（隐身/推动/生产/ActionResource…） |
| [09 本地化与 UI](09-本地化与UI.md) | TranslateGroup 翻译引擎、7 语言、UI 交互约定 |
| [10 构建、运行与测试](10-构建运行与测试.md) | 本地 / 云端构建、Android 打包、CI 与测试场景 |
| [11 类与文件索引](11-类与文件索引.md) | 按目录与职责速查全部主要类型 |

## 一句话概括

这是一个以 **格子（`Grids`）+ 单位（`Infantry`）+ 兵器（`Weapon`）+ 设施（`Facility`）** 为四类战场实体，以 **`GameManager` 驱动「阶段(turnPhase) → 大回合(turns)」** 的 Advance Wars 风格战棋引擎；几乎全部玩法机制都通过 **Godot `[Export]` 字段 + `partial class` 模块文件** 实现「默认关闭 = 零行为变化」的可插拔开关。

## 关键事实速查

- 引擎：Godot **4.7.1**（Forward Plus / gl_compatibility），主语言 **C#（net10.0，Mono）**，少量 GDScript 负责入口与测试。
- 主场景：`res://scene/loading_screen.tscn`，加载完成后切换到 `res://scene/main.tscn`。
- 五个 Autoload：`BootMapLoader`、`TranslateGroup`、`CampaignProfile`、`CampaignSettlement`、`SurvivalSession`。
- 势力命名：`Player`(P-1 玩家/紫) / `Player0`(P0 中立/灰) / `Player1`(红) / `Player2`(蓝) / `Player3~8`，最多 100 个动态势力。
- 地形：`GridType` 约 100 种（含气候皮肤与 CoW 补充地形），每格 32×32。
- 兵种：`UnitRegistry` 登记 36 种，配置优先读 `.tscn` 检查器，注册表为兜底。
- 存档：`user://ExtraSaveData.json` 为主，另有自定义移动/地形类型与战役档案 JSON。
- 扩展铁律：新增机制做成 `[Export]` 字段并写进对应 partial 模块文件，文件首个 `[Export]` 前必须有 `[ExportGroup(...)]`（详见 [08](08-可插拔模块体系.md)）。

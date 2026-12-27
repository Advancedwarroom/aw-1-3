using Godot;
using System;
using System.Linq;
using System.IO;
using System.Diagnostics;
using System.Collections.Generic;
using System.Reflection;

// TerrainEditor · BatchTerrain（由 TerrainEditor.cs 按模块拆分；partial class，Export 分组已显式标注）
public partial class TerrainEditor
{

    // ========== ✅ 批量地形放置模式 ==========
    private bool isBatchTerrainMode = false;
    private GridType batchTerrainType = GridType.GROUND;
    private Grids lastBatchGrid = null;
    private Button batchTerrainBtn;
    private Panel batchTerrainPanel;
    private VBoxContainer batchTerrainButtonContainer;
    private Label batchTerrainTitleLabel;
    private Button batchTerrainCloseBtn;
    private Label batchTerrainHint;
    private OptionButton batchStyleOption;
    private OptionButton batchBiomeOption;
    private OptionButton batchVariantOption;
    private OptionButton variantCountLabel; // 贴图配置计数诊断
    private bool batchVariantAuto = true;
    private string batchVariantTexturePath = "";
    private bool batchShowLavaLandEdges = false;
    private Label batchLavaEdgesLabel;
    private CheckBox batchLavaEdgesCheck;

    // ========== ✅ 提取地形功能 ==========
    public SavedGridTerrainData ExtractedTerrain { get; private set; } = null;

    // ========== ✅ 批量地形放置系统 ==========
    private void CreateBatchTerrainButton()
    {
        batchTerrainBtn = new Button();
        batchTerrainBtn.Name = "BatchTerrainBtn";
        TranslateGroup.SetText(batchTerrainBtn, "🗺️ 地形编辑");
        batchTerrainBtn.CustomMinimumSize = new Vector2(140, 50);

        var style = new StyleBoxFlat();
        style.BgColor = new Color(0.3f, 0.5f, 0.5f, 0.9f);
        style.SetCornerRadiusAll(8);
        batchTerrainBtn.AddThemeStyleboxOverride("normal", style);

        var hoverStyle = new StyleBoxFlat();
        hoverStyle.BgColor = new Color(0.4f, 0.6f, 0.6f, 0.95f);
        hoverStyle.SetCornerRadiusAll(8);
        batchTerrainBtn.AddThemeStyleboxOverride("hover", hoverStyle);

        batchTerrainBtn.AddThemeFontSizeOverride("font_size", 14);
        batchTerrainBtn.AddThemeColorOverride("font_color", Colors.White);
        batchTerrainBtn.Pressed += OnBatchTerrainBtnPressed;

        AddChild(batchTerrainBtn);
    }

    private void OnBatchTerrainBtnPressed()
    {
        if (isBatchTerrainMode)
        {
            StopBatchTerrainMode();
        }
        else
        {
            OpenBatchTerrainPanel();
        }
    }

    private void CreateBatchTerrainPanel()
    {
        batchTerrainPanel = new Panel();
        batchTerrainPanel.Name = "BatchTerrainPanel";
        batchTerrainPanel.CustomMinimumSize = new Vector2(340, 600);
        batchTerrainPanel.SetAnchorsPreset(LayoutPreset.Center);
        batchTerrainPanel.Visible = false;
        batchTerrainPanel.ZIndex = 1000;

        var panelStyle = new StyleBoxFlat();
        panelStyle.BgColor = new Color(0.1f, 0.12f, 0.18f, 0.97f);
        panelStyle.SetCornerRadiusAll(16);
        panelStyle.SetBorderWidthAll(3);
        panelStyle.BorderColor = new Color(0.5f, 0.8f, 0.6f);
        batchTerrainPanel.AddThemeStyleboxOverride("panel", panelStyle);

        // 标题
        batchTerrainTitleLabel = new Label();
        TranslateGroup.SetText(batchTerrainTitleLabel, "🗺️ 地形编辑");
        batchTerrainTitleLabel.HorizontalAlignment = HorizontalAlignment.Center;
        batchTerrainTitleLabel.AddThemeFontSizeOverride("font_size", 20);
        batchTerrainTitleLabel.AddThemeColorOverride("font_color", new Color(0.5f, 0.9f, 0.7f));
        batchTerrainTitleLabel.CustomMinimumSize = new Vector2(0, 40);
        batchTerrainTitleLabel.Position = new Vector2(0, 15);
        batchTerrainTitleLabel.Size = new Vector2(340, 40);
        batchTerrainPanel.AddChild(batchTerrainTitleLabel);

        // 关闭按钮
        batchTerrainCloseBtn = new Button();
        batchTerrainCloseBtn.Text = "✕";
        batchTerrainCloseBtn.CustomMinimumSize = new Vector2(32, 32);
        batchTerrainCloseBtn.Position = new Vector2(300, 12);
        batchTerrainCloseBtn.Pressed += CloseBatchTerrainPanel;
        batchTerrainPanel.AddChild(batchTerrainCloseBtn);

        // 提示
        var hint = new Label();
        TranslateGroup.SetText(hint, "🖱️ 点击地形选择，在地图滑动铺设\nESC 结束批量放置");
        hint.HorizontalAlignment = HorizontalAlignment.Center;
        hint.AddThemeFontSizeOverride("font_size", 11);
        hint.AddThemeColorOverride("font_color", new Color(0.7f, 0.8f, 0.6f));
        hint.Position = new Vector2(10, 55);
        hint.Size = new Vector2(320, 40);
        batchTerrainPanel.AddChild(hint);

        CreateBatchConfigRow("🎨 风格",100,out batchStyleOption);
        foreach(var s in Enum.GetValues<TerrainStyleManager.Style>())batchStyleOption.AddItem(s.ToString());
        batchStyleOption.Selected=(int)TerrainStyleManager.CurrentStyle;
        batchStyleOption.ItemSelected+=idx=>{if(Enum.IsDefined(typeof(TerrainStyleManager.Style),(int)idx))TerrainStyleManager.CurrentStyle=(TerrainStyleManager.Style)(int)idx;};
        CreateBatchConfigRow("🌦️ 天气",132,out batchBiomeOption);
        string[] biomeNames={"常规","雪","雨","废土","沙漠"};
        foreach(var n in biomeNames)batchBiomeOption.AddItem(n);
        batchBiomeOption.Selected=(int)TerrainStyleManager.CurrentBiome;
        batchBiomeOption.ItemSelected+=idx=>{if(Enum.IsDefined(typeof(TerrainStyleManager.Biome),(int)idx))TerrainStyleManager.CurrentBiome=(TerrainStyleManager.Biome)(int)idx;};
        CreateBatchConfigRow("🧩 贴图配置",164,out batchVariantOption);
        batchVariantOption.ItemSelected+=OnBatchVariantSelected;
        var rebakeLab=new Label();TranslateGroup.SetText(rebakeLab,"🔁 邻域重算");rebakeLab.AddThemeFontSizeOverride("font_size",12);
        rebakeLab.AddThemeColorOverride("font_color",new Color(0.7f,0.85f,0.75f));rebakeLab.Position=new Vector2(16,200);
        rebakeLab.Size=new Vector2(76,24);batchTerrainPanel.AddChild(rebakeLab);
        var rebakeCheck=new CheckBox();rebakeCheck.Position=new Vector2(96,196);rebakeCheck.Size=new Vector2(28,28);
        rebakeCheck.ButtonPressed=refreshNeighborDirectionAfterBrush;rebakeCheck.AddThemeFontSizeOverride("font_size",11);
        rebakeCheck.Toggled+=on=>{refreshNeighborDirectionAfterBrush=on;};batchTerrainPanel.AddChild(rebakeCheck);
        batchLavaEdgesLabel=new Label();TranslateGroup.SetText(batchLavaEdgesLabel,"🔥 保留毛边");
        batchLavaEdgesLabel.AddThemeFontSizeOverride("font_size",12);
        batchLavaEdgesLabel.AddThemeColorOverride("font_color",new Color(0.95f,0.75f,0.55f));
        batchLavaEdgesLabel.Position=new Vector2(132,200);batchLavaEdgesLabel.Size=new Vector2(122,24);
        batchTerrainPanel.AddChild(batchLavaEdgesLabel);
        batchLavaEdgesCheck=new CheckBox();batchLavaEdgesCheck.Position=new Vector2(258,196);batchLavaEdgesCheck.Size=new Vector2(28,28);
        batchLavaEdgesCheck.ButtonPressed=batchShowLavaLandEdges;
        batchLavaEdgesCheck.Toggled+=on=>{batchShowLavaLandEdges=on;};batchTerrainPanel.AddChild(batchLavaEdgesCheck);
        UpdateBatchLavaEdgeOptionVisibility();
        var scroll=new ScrollContainer();
        scroll.Position=new Vector2(10,232);scroll.Size=new Vector2(320,248);
        scroll.HorizontalScrollMode=ScrollContainer.ScrollMode.Disabled;

        batchTerrainButtonContainer = new VBoxContainer();
        batchTerrainButtonContainer.AddThemeConstantOverride("separation", 6);
        batchTerrainButtonContainer.Size = new Vector2(320, 0);

        foreach (var terrainType in availableTerrainTypes)
        {
            var btn = CreateBatchTerrainSelectButton(terrainType);
            batchTerrainButtonContainer.AddChild(btn);
        }

        scroll.AddChild(batchTerrainButtonContainer);
        batchTerrainPanel.AddChild(scroll);
        CreateBatchBrushBar(batchTerrainPanel);

        // 提取当前地形按钮
        var extractBtn = new Button();
        TranslateGroup.SetText(extractBtn, "📋 提取当前选中地形");
        extractBtn.CustomMinimumSize = new Vector2(300, 36);
        extractBtn.Position = new Vector2(20, 525);
        extractBtn.AddThemeFontSizeOverride("font_size", 12);
        var extractStyle = new StyleBoxFlat();
        extractStyle.BgColor = new Color(0.3f, 0.5f, 0.7f, 0.9f);
        extractStyle.SetCornerRadiusAll(8);
        extractBtn.AddThemeStyleboxOverride("normal", extractStyle);
        extractBtn.Pressed += () => {
            if (selectedGrid != null)
                ExtractTerrainFromGrid(selectedGrid);
            else
                TranslateGroup.SetText(spawnHintLabel, "❌ 请先点击地图选择一个格子");
        };
        batchTerrainPanel.AddChild(extractBtn);

        // 明确的绘制入口：贴图配置不再只保存状态，用户也可以从这里主动开始绘制。
        var paintBtn = new Button();
        TranslateGroup.SetText(paintBtn, "🖱️ 开始绘制");
        paintBtn.CustomMinimumSize = new Vector2(190, 40);
        paintBtn.Position = new Vector2(20, 565);
        paintBtn.AddThemeFontSizeOverride("font_size", 14);
        var paintStyle = new StyleBoxFlat();
        paintStyle.BgColor = new Color(0.2f, 0.45f, 0.3f, 0.95f);
        paintStyle.SetCornerRadiusAll(8);
        paintBtn.AddThemeStyleboxOverride("normal", paintStyle);
        paintBtn.Pressed += BeginBatchPaintingFromPanel;
        batchTerrainPanel.AddChild(paintBtn);

        var endBtn = new Button();
        TranslateGroup.SetText(endBtn, "❌ 结束");
        endBtn.CustomMinimumSize = new Vector2(95, 40);
        endBtn.Position = new Vector2(220, 565);
        endBtn.AddThemeFontSizeOverride("font_size", 14);
        endBtn.AddThemeColorOverride("font_color", new Color(1f, 0.6f, 0.6f));
        var endStyle = new StyleBoxFlat();
        endStyle.BgColor = new Color(0.4f, 0.2f, 0.2f, 0.9f);
        endStyle.SetCornerRadiusAll(8);
        endBtn.AddThemeStyleboxOverride("normal", endStyle);
        endBtn.Pressed += StopBatchTerrainMode;
        batchTerrainPanel.AddChild(endBtn);

        // ✅ 拖拽手柄（只在标题栏区域可拖拽）
        var dragHandle = new Panel();
        dragHandle.Name = "DragHandle";
        dragHandle.CustomMinimumSize = new Vector2(340, 55);
        dragHandle.Position = new Vector2(0, 0);
        dragHandle.MouseFilter = MouseFilterEnum.Pass;
        var handleStyle = new StyleBoxFlat();
        handleStyle.BgColor = new Color(0.3f, 0.3f, 0.4f, 0.3f);
        handleStyle.SetCornerRadiusAll(16);
        dragHandle.AddThemeStyleboxOverride("panel", handleStyle);
        var dragHint = new Label();
        TranslateGroup.SetText(dragHint, "⋮⋮ 拖拽移动");
        dragHint.AddThemeFontSizeOverride("font_size", 10);
        dragHint.AddThemeColorOverride("font_color", new Color(0.6f, 0.7f, 0.8f));
        dragHint.Position = new Vector2(8, 2);
        dragHandle.AddChild(dragHint);
        batchTerrainPanel.AddChild(dragHandle);

        AddChild(batchTerrainPanel);
        MakeMenuDraggable(batchTerrainPanel, dragHandle);
    }

    private void CreateBatchConfigRow(string labelText,int y,out OptionButton option)
    {
        var label=new Label();TranslateGroup.SetText(label,labelText);label.AddThemeFontSizeOverride("font_size",12);
        label.AddThemeColorOverride("font_color",new Color(0.7f,0.85f,0.75f));label.Position=new Vector2(16,y+4);
        label.Size=new Vector2(76,24);batchTerrainPanel.AddChild(label);
        option=new OptionButton();option.Position=new Vector2(96,y);option.Size=new Vector2(228,28);
        option.AddThemeFontSizeOverride("font_size",11);batchTerrainPanel.AddChild(option);
    }
    private void UpdateBatchLavaEdgeOptionVisibility()
    {
        bool visible = batchTerrainType is GridType.LAVA or GridType.LAVASIDE;
        if (batchLavaEdgesLabel != null) batchLavaEdgesLabel.Visible = visible;
        if (batchLavaEdgesCheck != null)
        {
            batchLavaEdgesCheck.Visible = visible;
            batchLavaEdgesCheck.ButtonPressed = batchShowLavaLandEdges;
        }
    }

    private void RebuildBatchVariantOptions()
    {
        UpdateBatchLavaEdgeOptionVisibility();
        if(batchVariantOption==null)return;
        batchVariantOption.Clear();
        batchVariantOption.AddItem("🔄 自动优化（邻格适配）");
        variantCountLabel = batchVariantOption; // 诊断句柄
        if(TerrainStyleManager.TryGetCowMapping(batchTerrainType,out string cowDir,out _))
        {
            // ✅ 三重兜底: DirAccess直扫res:// → cow_index.txt清单(1130张,FileAccess不受中文路径/沙箱影响) → 文件系统
            var files=new System.Collections.Generic.List<string>();
            using(var dir=DirAccess.Open($"{TerrainStyleManager.CowRoot}/{cowDir}"))
            {
                if(dir!=null)
                {
                    dir.ListDirBegin();
                    while(true){var f=dir.GetNext();if(f=="")break;if(!dir.CurrentIsDir()&&f.EndsWith(".png"))files.Add(f);}
                    dir.ListDirEnd();
                }
            }
            if(files.Count==0) // 兜底2: 索引清单
            {
                using(var f=Godot.FileAccess.Open($"{TerrainStyleManager.CowRoot}/cow_index.txt",Godot.FileAccess.ModeFlags.Read))
                {
                    if(f!=null)
                        foreach(var line in f.GetAsText().Split('\n',System.StringSplitOptions.RemoveEmptyEntries))
                            if(line.StartsWith(cowDir+"/")&&line.EndsWith(".png"))
                                files.Add(line.Substring(cowDir.Length+1));
                }
            }
            if(files.Count==0) // 兜底3: 文件系统
            {
                string dirFs=ProjectSettings.GlobalizePath($"{TerrainStyleManager.CowRoot}/{cowDir}");
                if(Directory.Exists(dirFs))files.AddRange(Directory.GetFiles(dirFs,"*.png").Select(System.IO.Path.GetFileName));
            }
            // ✅ 诊断: 首项显示变体计数(0=全兜底失败, 反馈时直接报这个数)
            if(variantCountLabel!=null)variantCountLabel.SetItemText(0,$"🔄 自动优化（邻格适配）·变体{files.Count}");
            int idx=1;
            foreach(var f in files.OrderBy(f=>f,System.StringComparer.Ordinal))
            {
                string resPath=$"{TerrainStyleManager.CowRoot}/{cowDir}/{f}";
                string display=System.IO.Path.GetFileNameWithoutExtension(f);if(display.Length>30)display=display[..30]+"…";
                batchVariantOption.AddItem(display);
                var tex=ResourceLoader.Exists(resPath)?GD.Load<Texture2D>(resPath):null;
                if(tex!=null)batchVariantOption.SetItemIcon(idx,tex);
                batchVariantOption.SetItemMetadata(idx,resPath);
                idx++;
            }
        }
        batchVariantOption.Selected=0;
        batchVariantAuto=true;
        batchVariantTexturePath="";
    }
    private void OnBatchVariantSelected(long idx)
    {
        if(idx==0)
        {
            // 只修改之后的画笔，绝不清空全图已有格子的手动贴图。
            batchVariantAuto=true;
            batchVariantTexturePath="";
        }
        else
        {
            batchVariantAuto=false;
            batchVariantTexturePath=batchVariantOption.GetItemMetadata((int)idx).AsString();
        }
        // 手机端不再要求用户猜测“还要再点一次地形”：选定配置后立即收起面板进入画笔。
        BeginBatchPaintingFromPanel();
    }

    private void BeginBatchPaintingFromPanel()
    {
        isBatchTerrainMode = true;
        lastBatchGrid = null;
        CloseBatchTerrainPanel();
        isMenuOpen = false; // 面板已收起，必须让地图点击与拖动重新进入画笔管线。
        UpdateBatchTerrainButtonVisual();
        string variant = batchVariantAuto
            ? TranslateGroup.T("自动优化")
            : System.IO.Path.GetFileNameWithoutExtension(batchVariantTexturePath);
        spawnHintLabel.Text = $"🖱️ {TranslateGroup.T("正在绘制")}: {GetTerrainDisplayName(batchTerrainType)} · {variant}\n" +
            TranslateGroup.T("点击或滑动地图铺设，ESC结束");
    }
    private void ApplyBatchDirectionConfig(Grids grid)
    {
        if(grid==null)return;
        grid.autoOptimizeDirection=batchVariantAuto;
        grid.manualCowTexturePath=batchVariantAuto?"":batchVariantTexturePath;
        grid.showLavaLandEdges=batchShowLavaLandEdges;
        var map=gridManager?.map;if(map==null)return;
        grid.RefreshDirectionFromNeighbors(map); // 新放本格始终按“自动优化”画笔设置处理
        if(!refreshNeighborDirectionAfterBrush)return; // 开关只控制既有邻格，不禁止本格放置
        var gi=grid.GridIndex;
        for(int dy=-2;dy<=2;dy++)for(int dx=-2;dx<=2;dx++){
            int nx=gi.X+dx,ny=gi.Y+dy;
            if(nx>=0&&nx<map.GetLength(0)&&ny>=0&&ny<map.GetLength(1))
            {
                map[nx,ny]?.RefreshDirectionFromNeighbors(map);
                map[nx,ny]?.UpdateTerrainIcon();
            }
        }
    }
    private Button CreateBatchTerrainSelectButton(GridType terrainType)
    {
        var btn = new Button();
        btn.CustomMinimumSize = new Vector2(300, 42);
        btn.SizeFlagsHorizontal = SizeFlags.ExpandFill;

        // 获取地形颜色和防御信息
        Color terrainColor = terrainColors.GetValueOrDefault(terrainType, Colors.White);
        string defenseText = GetTerrainDefenseText(terrainType);

        btn.Text = $"  {GetTerrainDisplayName(terrainType)}  {defenseText}";
        btn.AddThemeFontSizeOverride("font_size", 13);
        btn.AddThemeColorOverride("font_color", Colors.White);
        btn.Alignment = HorizontalAlignment.Left;

        // 使用地形颜色作为按钮背景
        var normalStyle = new StyleBoxFlat();
        normalStyle.BgColor = new Color(terrainColor.R * 0.3f, terrainColor.G * 0.3f, terrainColor.B * 0.3f, 0.85f);
        normalStyle.SetCornerRadiusAll(6);
        btn.AddThemeStyleboxOverride("normal", normalStyle);

        var hoverStyle = new StyleBoxFlat();
        hoverStyle.BgColor = new Color(terrainColor.R * 0.5f, terrainColor.G * 0.5f, terrainColor.B * 0.5f, 0.95f);
        hoverStyle.SetCornerRadiusAll(6);
        btn.AddThemeStyleboxOverride("hover", hoverStyle);

        var pressedStyle = new StyleBoxFlat();
        pressedStyle.BgColor = new Color(terrainColor.R * 0.7f, terrainColor.G * 0.7f, terrainColor.B * 0.7f, 1.0f);
        pressedStyle.SetCornerRadiusAll(6);
        pressedStyle.SetBorderWidthAll(2);
        pressedStyle.BorderColor = Colors.Yellow;
        btn.AddThemeStyleboxOverride("pressed", pressedStyle);

        GridType capturedType = terrainType;
        AttachTerrainPreview(btn, terrainType);
        btn.Pressed += () => StartBatchTerrainMode(capturedType);

        return btn;
    }

    private void OpenBatchTerrainPanel()
    {
        if (batchTerrainPanel == null)
            CreateBatchTerrainPanel();

        CloseAllMenus();
        batchTerrainPanel.Visible = true;
        isMenuOpen = true;

        // 更新标题显示当前状态
        if (isBatchTerrainMode)
        {
            batchTerrainTitleLabel.Text = $"🗺️ {TranslateGroup.T("地形编辑")} - {TranslateGroup.T("当前")}: {GetTerrainDisplayName(batchTerrainType)}";
        }
        else
        {
            TranslateGroup.SetText(batchTerrainTitleLabel, "🗺️ 地形编辑");
        }
    }

    private void CloseBatchTerrainPanel()
    {
        if (batchTerrainPanel != null)
            batchTerrainPanel.Visible = false;
        if (!isBatchTerrainMode)
            isMenuOpen = false;
    }

    private void StartBatchTerrainMode(GridType type)
    {
        batchTerrainType = type;
        RebuildBatchVariantOptions();
        BeginBatchPaintingFromPanel();
    }

    private void StopBatchTerrainMode()
    {
        isBatchTerrainMode = false;
        batchTerrainType = GridType.GROUND;
        lastBatchGrid = null;
        CloseBatchTerrainPanel();
        UpdateBatchTerrainButtonVisual();
    }

    public void ExtractTerrainFromGrid(Grids grid)
    {
        if (grid == null) return;
        ExtractedTerrain = new SavedGridTerrainData
        {
            slotName = "extracted",
            displayName = $"{TranslateGroup.T("提取")}:{grid.gridType}",
            gridType = grid.gridType,
            showLavaLandEdges = grid.showLavaLandEdges,
            canDestroyUnit = grid.canDestroyUnit,
            fixedDamagePerTurn = grid.fixedDamagePerTurn,
            fixedAttackPerTurn = grid.fixedAttackPerTurn,
            fixedMaxHealthChangePerTurn = grid.fixedMaxHealthChangePerTurn,
            ammoChangePrimary = grid.ammoChangePrimary,
            ammoChangeExplode = grid.ammoChangeExplode,
            ammoChangeFlare = grid.ammoChangeFlare,
            ammoChangeStealth = grid.ammoChangeStealth,
            ammoChangeReveal = grid.ammoChangeReveal,
            ammoChangeCamo = grid.ammoChangeCamo,
            ammoChangeProduction = grid.ammoChangeProduction,
            ammoChangeConstruction = grid.ammoChangeConstruction,
            ammoMaxChangePrimary = grid.ammoMaxChangePrimary,
            ammoMaxChangeExplode = grid.ammoMaxChangeExplode,
            ammoMaxChangeFlare = grid.ammoMaxChangeFlare,
            ammoMaxChangeStealth = grid.ammoMaxChangeStealth,
            ammoMaxChangeReveal = grid.ammoMaxChangeReveal,
            ammoMaxChangeCamo = grid.ammoMaxChangeCamo,
            ammoMaxChangeProduction = grid.ammoMaxChangeProduction,
            ammoMaxChangeConstruction = grid.ammoMaxChangeConstruction,
            fixedFuelChangePerTurn = grid.fixedFuelChangePerTurn,
            fixedMaxFuelChangePerTurn = grid.fixedMaxFuelChangePerTurn,
            visionBonus = grid.visionBonus,
            savedTimestamp = DateTimeOffset.Now.ToUnixTimeSeconds()
        };
        batchTerrainType = grid.gridType;
        batchShowLavaLandEdges = grid.showLavaLandEdges;
        RebuildBatchVariantOptions();
        if (batchTerrainBtn != null)
            batchTerrainBtn.Text = $"🗺️ {GetTerrainDisplayName(grid.gridType)}";
        spawnHintLabel.Text = $"✅ {TranslateGroup.T("已提取地形")}: {GetTerrainDisplayName(grid.gridType)}，{TranslateGroup.T("点击批量地形按钮直接铺设")}";
    }

    private void UpdateBatchTerrainButtonVisual()
    {
        if (batchTerrainBtn == null) return;

        if (isBatchTerrainMode)
        {
            batchTerrainBtn.Text = $"🗺️ {GetTerrainDisplayName(batchTerrainType)}";
            var activeStyle = new StyleBoxFlat();
            activeStyle.BgColor = new Color(0.5f, 0.8f, 0.5f, 0.95f);
            activeStyle.SetCornerRadiusAll(8);
            activeStyle.SetBorderWidthAll(2);
            activeStyle.BorderColor = Colors.Yellow;
            batchTerrainBtn.AddThemeStyleboxOverride("normal", activeStyle);
        }
        else
        {
            TranslateGroup.SetText(batchTerrainBtn, "🗺️ 地形编辑");
            var style = new StyleBoxFlat();
            style.BgColor = new Color(0.3f, 0.5f, 0.5f, 0.9f);
            style.SetCornerRadiusAll(8);
            batchTerrainBtn.AddThemeStyleboxOverride("normal", style);
        }
    }
}

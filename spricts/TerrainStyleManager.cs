using Godot;
using System;
using System.Collections.Generic;

// CoW 地形风格管理器（静态）:
// - 气候(Biome) x 风格(Style) 的全局选择, 对应 art/Grids/地形/palettes/ 下 64x64 调色板
// - 调色板经 terrain_palette.gdshader 查表解码: 源贴图像素(R,G)=调色板坐标(值/4)
// - 气候专属 GridType(沙漠/雪/废土系)固定用本气候调色板, 普通地形跟随全局气候
public static class TerrainStyleManager
{
    public enum Biome { Clear, Snow, Rain, Waste, Desert }
    public enum Style { AW1, SFW, AW2, AWDS, DoR }

    public const string CowRoot = "res://art/Grids/地形/cow";
    public const string PaletteRoot = "res://art/Grids/地形/palettes";
    public const string PaletteShaderPath = "res://asscets/shaders/terrain_palette.gdshader";

    public static event Action StyleChanged;

    private static Biome _biome = Biome.Clear;
    private static Style _style = Style.AW2;
    private static Shader _shader;
    private static readonly Dictionary<string, Texture2D> _paletteCache = new();
    private static readonly Dictionary<string, ShaderMaterial> _materialCache = new();

    public static Biome CurrentBiome
    {
        get => _biome;
        set { if (_biome != value) { _biome = value; Refresh(); } }
    }

    public static Style CurrentStyle
    {
        get => _style;
        set { if (_style != value) { _style = value; Refresh(); } }
    }

    /// <summary>当前全局调色板文件名(含缺失组合回退: rain 只有 aw2; waste 缺 aw1/aw2 回退 awds)</summary>
    public static string GetPaletteFileName(Biome biome, Style style)
    {
        string b = biome.ToString().ToLowerInvariant();
        string s = style.ToString().ToLowerInvariant();
        if (biome == Biome.Rain) return "palette_rain+aw2.png";
        // waste/desert 缺 aw1/aw2, 回退 awds
        if ((biome == Biome.Waste || biome == Biome.Desert) && (style == Style.AW1 || style == Style.AW2)) s = "awds";
        if (biome == Biome.Clear && style == Style.AW2) return "palette_clear.png"; // 原色即 AW2
        return $"palette_{b}+{s}.png";
    }

    public static Texture2D GetPalette(Biome biome, Style style)
    {
        string file = GetPaletteFileName(biome, style);
        if (_paletteCache.TryGetValue(file, out var tex) && tex != null) return tex;
        string path = $"{PaletteRoot}/{file}";
        tex = ResourceLoader.Exists(path) ? GD.Load<Texture2D>(path) : null;
        if (tex == null) GD.PushWarning($"[TerrainStyle] {TranslateGroup.T("调色板缺失")}: {path}");
        _paletteCache[file] = tex;
        return tex;
    }

    /// <summary>按调色板取共享材质(同调色板的地形共用一份, 风格切换时整体换色)</summary>
    public static ShaderMaterial GetMaterial(Biome biome, Style style)
    {
        string file = GetPaletteFileName(biome, style);
        if (_materialCache.TryGetValue(file, out var mat) && mat != null) return mat;
        _shader ??= GD.Load<Shader>(PaletteShaderPath);
        var palette = GetPalette(biome, style);
        if (_shader == null || palette == null) return null;
        mat = new ShaderMaterial { Shader = _shader };
        mat.SetShaderParameter("palette_texture", palette);
        _materialCache[file] = mat;
        return mat;
    }

    private static ShaderMaterial GetLavaMaterial(bool stripLandEdges)
    {
        string key = $"lava:palette_waste+awds.png:{stripLandEdges}";
        if (_materialCache.TryGetValue(key, out var cached) && cached != null) return cached;
        _shader ??= GD.Load<Shader>(PaletteShaderPath);
        var palette = GetPalette(Biome.Waste, Style.AWDS);
        if (_shader == null || palette == null) return null;
        var material = new ShaderMaterial { Shader = _shader };
        material.SetShaderParameter("palette_texture", palette);
        material.SetShaderParameter("strip_lava_land", stripLandEdges);
        _materialCache[key] = material;
        return material;
    }

    /// <summary>普通地形用的当前全局材质</summary>
    public static ShaderMaterial CurrentMaterial => GetMaterial(_biome, _style);

    /// <summary>按 GridType 取材质: 气候专属地形(沙漠/雪/废土系)强制固定气候调色板, 其余用传入的气候/风格</summary>
    public static ShaderMaterial GetMaterialFor(GridType type, Biome biome, Style style, bool stripLavaLandEdges = true)
    {
        // Lava 就是 AWDS 的废土海洋：与海洋走同一渲染流程，仅固定 DS 废土配色。
        if (type is GridType.LAVA or GridType.LAVASIDE or GridType.LAVAFOG or GridType.LAVABRIDGE)
            return GetLavaMaterial(false);
        if (_cowMap.TryGetValue(type, out var m) && m.fixedBiome.HasValue)
            biome = m.fixedBiome.Value;
        return GetMaterial(biome, style);
    }

    /// <summary>从 GameManager 的 [Export] 配置同步静态状态(gm=null 时保持现状)</summary>
    public static void ApplyFromGameManager(GameManager gm)
    {
        if (gm == null) return;
        bool changed = _biome != gm.terrainBiome || _style != gm.terrainStyle;
        _biome = gm.terrainBiome;
        _style = gm.terrainStyle;
        if (changed) Refresh();
    }

    public static void Refresh()
    {
        // 材质按调色板文件名缓存, 无需逐个更新; 通知监听者(地形网格/编辑器)重取材质与变体
        StyleChanged?.Invoke();
    }

    // ============ GridType -> CoW 地形目录映射 ============
    // 值: (CoW目录, 固定气候或null=跟随全局)
    private static readonly Dictionary<GridType, (string dir, Biome? fixedBiome)> _cowMap = new()
    {
        [GridType.GROUND] = ("plains", null),
        [GridType.FOREST] = ("forest", null),
        [GridType.HILL] = ("mountain", null),
        [GridType.SEA] = ("sea", null),
        [GridType.LAVA] = ("sea", Biome.Waste),
        [GridType.ROAD] = ("street", null),
        [GridType.RIVER] = ("river", null),
        [GridType.BEACH] = ("beach", null),
        [GridType.LAVASIDE] = ("beach", Biome.Waste),
        [GridType.WASTELAND] = ("wasteland", null),
        [GridType.RUINS] = ("ruins", null),
        [GridType.RUINS2] = ("ruins", null),
        [GridType.RUINS3] = ("ruins", null),
        [GridType.REEF] = ("reaf", null),
        [GridType.TP] = ("teleporttile", null),
        [GridType.PIPE] = ("pipeline", null),
        [GridType.PIPESEAM] = ("pipeline", null),
        [GridType.PASSABLEPIPE] = ("pipeline", null),
        [GridType.BRIDGE] = ("bridge", null),
        [GridType.PLASMA] = ("plasma", null),
        [GridType.METEORITE] = ("meteor", null),
        [GridType.CREEPER] = ("creeper", null),
        [GridType.WALL] = ("wall", null),
        [GridType.WEAK_WALL] = ("wall", null),
        [GridType.BROKENPIPE] = ("pipeline", null),
        [GridType.LANDFOG] = ("fog", null),
        [GridType.SEAFOG] = ("fog", null),
        // 沙漠系(CoW 有专属 desert 调色板)
        [GridType.DESERT_GROUND] = ("desert", Biome.Desert),
        [GridType.DESERT_FOREST] = ("desert_forest", Biome.Desert),
        [GridType.DESERT_HILL] = ("mountain", Biome.Desert),
        [GridType.DESERT_ROAD] = ("desert_path", Biome.Desert),
        [GridType.DESERT_RUINS] = ("ruins", Biome.Desert),
        [GridType.DESERT_WASTELAND] = ("desert", Biome.Desert),
        [GridType.DESERT_PIPE] = ("desert_pipeline", Biome.Desert),
        [GridType.DESERT_PIPESEAM] = ("desert_pipeline", Biome.Desert),
        [GridType.DESERT_BROKENPIPE] = ("desert_pipeline", Biome.Desert),
        // 雪系(固定雪调色板)
        [GridType.SNOW_GROUND] = ("snow", Biome.Snow),
        [GridType.SNOW_FOREST] = ("snow_forest", Biome.Snow),
        [GridType.SNOW_HILL] = ("mountain", Biome.Snow),
        [GridType.SNOW_ROAD] = ("snow_street", Biome.Snow),
        [GridType.SNOW_RUINS] = ("ruins", Biome.Snow),
        [GridType.SNOW_WASTELAND] = ("snow", Biome.Snow),
        [GridType.SNOW_PIPE] = ("snow_Pipeline", Biome.Snow),
        [GridType.SNOW_PIPESEAM] = ("snow_Pipeline", Biome.Snow),
        [GridType.SNOW_BROKENPIPE] = ("snow_Pipeline", Biome.Snow),
        // 废土系(固定废土调色板)
        [GridType.WASTE_GROUND] = ("waste", Biome.Waste),
        [GridType.WASTE_FOREST] = ("waste_forest", Biome.Waste),
        [GridType.WASTE_HILL] = ("mountain", Biome.Waste),
        [GridType.WASTE_ROAD] = ("waste_path", Biome.Waste),
        [GridType.WASTE_RUINS] = ("ruins", Biome.Waste),
        [GridType.WASTE_WASTELAND] = ("wasteland", Biome.Waste),
        [GridType.WASTE_PIPE] = ("waste_Pipeline", Biome.Waste),
        [GridType.WASTE_PIPESEAM] = ("waste_Pipeline", Biome.Waste),
        [GridType.WASTE_BROKENPIPE] = ("waste_Pipeline", Biome.Waste),
        // ✅ CoW补齐六地形(rough_sea/try_river无独立目录, 复用sea/river瓦)
        [GridType.LAKE] = ("lake", null),
        [GridType.FIRE] = ("fire", null),
        [GridType.MINE] = ("mine", null),
        [GridType.STREET] = ("street", null),
        [GridType.PATH] = ("path", null),
        [GridType.ROUGH_SEA] = ("rough_sea", null),
        [GridType.DESERT_TRY_RIVER] = ("river", null),
        // CoW 剩余独立地形与变体（目录沿用仓库内已有素材）
        [GridType.DESERT_ROCK] = ("mountain", Biome.Desert),
        [GridType.PLAINS_DESTROYED] = ("plains", null),
        [GridType.PLAINS_PLASMA] = ("plains", null),
        [GridType.FOREST1] = ("forest", null),
        [GridType.FOREST2] = ("forest", null),
        [GridType.FOREST3] = ("forest", null),
        [GridType.DESERT_FOREST1] = ("desert_forest", Biome.Desert),
        [GridType.SNOW_FOREST1] = ("snow_forest", Biome.Snow),
        [GridType.SNOW_FOREST2] = ("snow_forest", Biome.Snow),
        [GridType.BRIDGE1] = ("bridge", null),
        [GridType.BRIDGE2] = ("bridge", Biome.Desert),
        [GridType.STREET1] = ("street", null),
        [GridType.DESERT_PATH1] = ("desert_path", Biome.Desert),
    };

    /// <summary>查询 GridType 的 CoW 映射; 返回 false 表示该地形未接入 CoW 渲染(走原有贴图)</summary>
    public static bool TryGetCowMapping(GridType type, out string cowDir, out Biome effectiveBiome)
    {
        if (_cowMap.TryGetValue(type, out var m))
        {
            cowDir = m.dir;
            effectiveBiome = m.fixedBiome ?? _biome;
            return true;
        }
        cowDir = null;
        effectiveBiome = _biome;
        return false;
    }

    // ============ 基底地形(不空底): 特征地形下面垫基础地形, 对齐 CoW loadBaseTerrain ============
    /// <summary>返回该地形应垫在底下的基础地形; null=贴图自含地面无需基底</summary>
    public static GridType? GetCowBaseTerrain(GridType t) => t switch
    {
        // 海洋系: 海滩/礁石/漩涡/陨石/海雾 → 垫开阔海(CoW: SEA)
        GridType.BEACH or GridType.REEF or GridType.WHIRLPOOL or GridType.ROUGH_SEA
        or GridType.METEORITE or GridType.SEAFOG => GridType.SEA,
        // 岩浆滩等特征地形垫开阔岩浆；岩浆本体与海洋一样直接显示，不重复垫底。
        GridType.LAVASIDE or GridType.LAVAFOG or GridType.LAVABRIDGE => GridType.LAVA,
        // 气候特征 → 垫对应气候地面(CoW: SNOW/DESERT/WASTE)
        GridType.DESERT_FOREST or GridType.DESERT_FOREST1 or GridType.DESERT_HILL or GridType.DESERT_ROCK or GridType.DESERT_RUINS
        or GridType.DESERT_PIPE or GridType.DESERT_PIPESEAM or GridType.DESERT_BROKENPIPE => GridType.DESERT_GROUND,
        GridType.SNOW_FOREST or GridType.SNOW_FOREST1 or GridType.SNOW_FOREST2 or GridType.SNOW_HILL or GridType.SNOW_RUINS
        or GridType.SNOW_PIPE or GridType.SNOW_PIPESEAM or GridType.SNOW_BROKENPIPE => GridType.SNOW_GROUND,
        GridType.WASTE_FOREST or GridType.WASTE_HILL or GridType.WASTE_RUINS
        or GridType.WASTE_PIPE or GridType.WASTE_PIPESEAM or GridType.WASTE_BROKENPIPE => GridType.WASTE_GROUND,
        // 陆地特征: 树林/山地/管道/墙/藤蔓/等离子/废墟/传送台/陆雾 → 垫草地(CoW: PLAINS)
        GridType.FOREST or GridType.FOREST1 or GridType.FOREST2 or GridType.FOREST3 or GridType.HILL or GridType.PIPE or GridType.PASSABLEPIPE
        or GridType.BROKENPIPE or GridType.PIPESEAM or GridType.WALL or GridType.WEAK_WALL
        or GridType.CREEPER or GridType.PLASMA or GridType.RUINS or GridType.RUINS2
        or GridType.RUINS3 or GridType.TP or GridType.LANDFOG => GridType.GROUND,
        _ => null,
    };

    // ============ 变体贴图解析(候选链, 兼容 CoW 各类命名) ============
    // CoW 命名不统一: street+style0+N+E.png / creeper+NE.png / sea+N+mask.png / plains+0.png ...
    // 统一用候选链尝试, 命中即缓存
    private static readonly Dictionary<string, string> _pathCache = new();

    // 方向型 CoW 目录(dirMask 位: N=1 E=2 S=4 W=8)
    private static readonly HashSet<string> _directionalDirs = new()
    {
        "street", "bridge", "pipeline", "plasma", "wall", "creeper", "sea", "river",
        "reaf", "teleporttile", "meteor", "fog", "rough_sea",
        "snow_Pipeline", "waste_Pipeline", "desert_pipeline",
        "snow_street", "waste_path", "desert_path",
    };

    /// <summary>解析 GridType+方向掩码 到 CoW 贴图路径; null=无可用变体(回退旧贴图)</summary>
    public static string ResolveCowTexturePath(GridType type, int dirMask)
    {
        if (!TryGetCowMapping(type, out string cowDir, out _)) return null;
        string key = $"{type}:{cowDir}:{dirMask}";
        if (_pathCache.TryGetValue(key, out var cached)) return string.IsNullOrEmpty(cached) ? null : cached;
        string resolved = ResolveUncached(cowDir, type, dirMask);
        _pathCache[key] = resolved ?? "";
        return resolved;
    }

    private static string ResolveUncached(string cowDir, GridType type, int dirMask)
    {
        string root = $"{CowRoot}/{cowDir}";
        string baseName = type switch
        {
            GridType.PLAINS_DESTROYED => "plains+destroyed",
            GridType.PLAINS_PLASMA => "plains+plasma",
            GridType.DESERT_ROCK => "desert_rock",
            GridType.FOREST => "forest_style2",
            GridType.FOREST1 => "forest_style1",
            GridType.FOREST2 => "forest_style0",
            GridType.FOREST3 => "forest_style3",
            GridType.DESERT_FOREST => "desert_forest+style1",
            GridType.DESERT_FOREST1 => "desert_forest+style0",
            GridType.SNOW_FOREST => "snow_forest+style1",
            GridType.SNOW_FOREST1 => "snow_forest+style0",
            GridType.SNOW_FOREST2 => "snow_forest+style2",
            GridType.BRIDGE => "bridge+style1",
            GridType.BRIDGE1 => "bridge+style0",
            GridType.BRIDGE2 => "bridge_river",
            GridType.STREET => "street+style1",
            GridType.STREET1 => "street+style0",
            GridType.DESERT_ROAD => "desert_path+style1",
            GridType.DESERT_PATH1 => "desert_path+style0",
            GridType.PIPESEAM => "weld",
            GridType.DESERT_PIPESEAM => "desert_weld",
            GridType.SNOW_PIPESEAM => "snow_weld",
            GridType.WASTE_PIPESEAM => "waste_weld",
            GridType.WEAK_WALL => "weak_wall",
            _ => cowDir switch
            {
                "ruins" => type switch
                {
                    GridType.DESERT_RUINS => "desert_ruin",
                    GridType.SNOW_RUINS => "snow_ruin",
                    GridType.WASTE_RUINS => "waste_ruin",
                    _ => "ruin",
                },
                "wasteland" => "desert_wasteland",
                "forest" or "snow_forest" or "desert_forest" or "waste_forest" => $"{cowDir}_style0",
                "street" or "bridge" or "snow_street" or "waste_path" or "desert_path" => $"{cowDir}+style0",
                _ => cowDir,
            },
        };

        // 桥: aw3 语义——有竖无横=N+S, 有横无竖=E+W, 否则四通
        if (type is GridType.BRIDGE or GridType.BRIDGE1 or GridType.BRIDGE2)
        {
            bool hasV = (dirMask & 0b0101) != 0, hasH = (dirMask & 0b1010) != 0;
            dirMask = (hasV && !hasH) ? 0b0101 : (hasH && !hasV) ? 0b1010 : 0b1111;
        }
        // 焊口/脆弱墙原作只有横、竖两种形态，孤立时默认横向。
        if (TerrainCatalog.IsWeld(type) || type == GridType.WEAK_WALL)
        {
            bool vertical = (dirMask & 0b0101) != 0 && (dirMask & 0b1010) == 0;
            return FirstExists($"{root}/{baseName}+{(vertical ? "N+S" : "E+W")}.png");
        }
        // 断桥: CoW destroyedweld 只有两方向
        if (type is GridType.BROKENPIPE or GridType.DESERT_BROKENPIPE or GridType.SNOW_BROKENPIPE or GridType.WASTE_BROKENPIPE)
        {
            string weld = cowDir == "pipeline" ? "destroyedweld" : $"{cowDir.Split('_')[0]}_destroyedweld";
            bool h = (dirMask & 0b1010) != 0 && (dirMask & 0b0101) == 0;
            return FirstExists($"{root}/{weld}+{(h ? "E+W" : "N+S")}.png", $"{root}/{weld}+E+W.png");
        }
        // 海/湖/岩浆：低四位是“水面连接”，高四位是 NE/NW/SE/SW 的水面连接。
        // 素材文件名使用邻陆侧，因此这里取反；对角岸线只在两条正交边都是水面时出现。
        if (cowDir is "sea" or "lake")
        {
            int water = dirMask & 0xF;
            int land = (~water) & 0xF;
            int diagonalWater = (dirMask >> 4) & 0xF;
            int diagonalLand = 0;
            if ((water & 0b0011) == 0b0011 && (diagonalWater & 1) == 0) diagonalLand |= 1; // NE
            if ((water & 0b1001) == 0b1001 && (diagonalWater & 2) == 0) diagonalLand |= 2; // NW
            if ((water & 0b0110) == 0b0110 && (diagonalWater & 4) == 0) diagonalLand |= 4; // SE
            if ((water & 0b1100) == 0b1100 && (diagonalWater & 8) == 0) diagonalLand |= 8; // SW
            string directSuffix = DirectionSuffix(land);
            string diagonalSuffix = DiagonalSuffix(diagonalLand);
            if (cowDir == "sea")
                return FirstExists(
                    $"{root}/sea{directSuffix}{diagonalSuffix}+mask.png",
                    $"{root}/sea{directSuffix}+mask.png",
                    $"{root}/sea{diagonalSuffix}+mask.png",
                    $"{root}/sea+mask.png");
            // 原作湖泊把岸线作为覆盖层；本项目的单主层渲染优先完整直岸，再取单纯角岸。
            return FirstExists(
                $"{root}/lake{directSuffix}+mask.png",
                $"{root}/lake{diagonalSuffix}+mask.png",
                $"{root}/lake+mask.png");
        }
        if (cowDir == "beach")
        {
            int b=dirMask&0xF, landM=(dirMask>>4)&0xF, diagM=(dirMask>>8)&0xF;
            string bs=b==0?"":$"+{PlusJoin(b)}";
            if(landM!=0)return FirstExists($"{root}/beach{bs}+land+{PlusJoin(landM)}+mask.png",$"{root}/beach+land+{PlusJoin(landM)}+mask.png",$"{root}/beach+mask.png");
            if(diagM!=0){string d=diagM switch{1=>"NE",2=>"NW",4=>"SE",_=>"SW"};return FirstExists($"{root}/beach{bs}+land+{d}+mask.png",$"{root}/beach+land+{d}+mask.png",$"{root}/beach+mask.png");}
            return FirstExists($"{root}/beach{bs}+mask.png",$"{root}/beach+mask.png");
        }
        if (cowDir == "reaf")
        {
            int directLand = (~dirMask) & 0xF;
            int diagonalLand = (~(dirMask >> 4)) & 0xF;
            string directSuffix = DirectionSuffix(directLand);
            string diagonalSuffix = DiagonalSuffix(diagonalLand);
            string exact = FirstExists(
                $"{root}/reaf{diagonalSuffix}{directSuffix}+mask.png",
                $"{root}/reaf{directSuffix}{diagonalSuffix}+mask.png",
                $"{root}/reaf{directSuffix}+mask.png",
                $"{root}/reaf{diagonalSuffix}+mask.png");
            if (exact != null) return exact;
            // 对角组合的素材并不完整，按 CoW 原作的近似规则归并到最近的岸形。
            int d = diagonalLand;
            string fallback = "N";
            if ((d & 1) != 0 && (d & 4) != 0 && (d & 8) != 0 || d == 4) fallback = "E+S";
            else if ((d & 4) != 0 && (d & 8) != 0 && (d & 2) != 0 || d == 8) fallback = "S+W";
            else if ((d & 8) != 0 && (d & 2) != 0 && (d & 1) != 0 || d == 2) fallback = "N+W";
            else if ((d & 2) != 0 && (d & 1) != 0 && (d & 4) != 0 || d == 1) fallback = "N+E";
            else if ((d & 4) != 0 && (d & 8) != 0) fallback = "S";
            else if ((d & 1) != 0 && (d & 2) != 0) fallback = "N";
            else if ((d & 1) != 0 && (d & 4) != 0) fallback = "E";
            else if ((d & 2) != 0 && (d & 8) != 0) fallback = "W";
            else if ((d & 1) != 0 && (d & 8) != 0) fallback = "E+W";
            else if ((d & 2) != 0 && (d & 4) != 0) fallback = "N+S";
            return FirstExists($"{root}/reaf+{fallback}+mask.png", $"{root}/reaf+N+E+S+W+mask.png");
        }
        // 河流：低四位为河流/桥/海湖连接，高四位为有效对角连接。
        // 原作还有水流方向数据；本项目无该字段，按实际存在的直/弯瓦候选链选择，避免一律掉回池塘。
        if (cowDir == "river")
        {
            int direct = dirMask & 0xF;
            int diagonal = (dirMask >> 4) & 0xF;
            if (direct == 0xF)
                return FirstExists($"{root}/river+0+land+N+E+S+W+mask.png", $"{root}/river+1+land+N+E+S+W+mask.png");
            if (direct == 0)
                return FirstExists($"{root}/river+S+land+NE+SE+SW+NW+mask.png", $"{root}/river+0+land+N+E+S+W+mask.png");
            string landSuffix = $"+land{DirectionSuffix(direct)}{DiagonalSuffix(diagonal)}";
            string directLandSuffix = $"+land{DirectionSuffix(direct)}";
            var flows = new List<int> { direct };
            int[] bits = { 1, 2, 4, 8 };
            for (int i = 0; i < bits.Length; i++)
                for (int j = i + 1; j < bits.Length; j++)
                    if ((direct & bits[i]) != 0 && (direct & bits[j]) != 0) flows.Add(bits[i] | bits[j]);
            foreach (int bit in bits) if ((direct & bit) != 0) flows.Add(bit);
            flows.Add(4);
            foreach (int flow in flows)
            {
                string flowSuffix = $"+{PlusJoin(flow)}";
                string found = FirstExists(
                    $"{root}/river{flowSuffix}{landSuffix}+mask.png",
                    $"{root}/river{flowSuffix}{directLandSuffix}+mask.png",
                    $"{root}/river{flowSuffix}+mask.png");
                if (found != null) return found;
            }
            return FirstExists($"{root}/river+S{landSuffix}+mask.png", $"{root}/river+0+land+N+E+S+W+mask.png", $"{root}/river+S+mask.png");
        }
        // 藤蔓主层只使用东西边缘；N/S 与四个内角在原作是独立覆盖层，不能拼成不存在的文件名。
        if (cowDir == "creeper")
        {
            int horizontal = dirMask & 0b1010;
            string suffix = horizontal == 0 ? "" : $"+{PlusJoin(horizontal)}";
            return FirstExists($"{root}/creeper{suffix}.png", $"{root}/creeper.png");
        }
        // 通用方向型
        if ((_directionalDirs.Contains(cowDir) || type == GridType.PLAINS_PLASMA) && dirMask != 0)
        {
            return FirstExists(
                $"{root}/{baseName}+{PlusJoin(dirMask)}.png",
                $"{root}/{baseName}+{ConcatJoin(dirMask)}.png",
                $"{root}/{baseName}+{PlusJoin(dirMask)}+mask.png",
                $"{root}/{baseName}+{ConcatJoin(dirMask)}+mask.png",
                $"{root}/{baseName}.png",
                $"{root}/{baseName}+0.png",
                $"{root}/{baseName}+mask.png");
        }
        // 静态地形: 基础候选(编号变体取0号)
        return FirstExists(
            $"{root}/{baseName}.png",
            $"{root}/{baseName}+0.png",
            $"{root}/{baseName}+mask.png",
            $"{root}/{baseName}+0+mask.png");
    }

    /// <summary>CoW 海岸陆地覆盖层：sea+clear/snow/waste/desert+方向+mask。</summary>
    public static string ResolveCowCoastOverlayPath(Biome biome, int directLandMask)
    {
        if (directLandMask == 0 || biome == Biome.Rain) return null;
        string biomeName = biome.ToString().ToLowerInvariant();
        return FirstExists($"{CowRoot}/sea/sea+{biomeName}{DirectionSuffix(directLandMask)}+mask.png");
    }

    private static string DirectionSuffix(int mask) => mask == 0 ? "" : $"+{PlusJoin(mask)}";

    // 对角位统一为 NE=1、NW=2、SE=4、SW=8；CoW 文件名按 NE、SE、SW、NW 排列。
    private static string DiagonalSuffix(int mask)
    {
        if (mask == 0) return "";
        var parts = new List<string>(4);
        if ((mask & 1) != 0) parts.Add("NE");
        if ((mask & 4) != 0) parts.Add("SE");
        if ((mask & 8) != 0) parts.Add("SW");
        if ((mask & 2) != 0) parts.Add("NW");
        return $"+{string.Join('+', parts)}";
    }

    private static string PlusJoin(int mask)
    {
        var parts = new List<string>(4);
        if ((mask & 1) != 0) parts.Add("N");
        if ((mask & 2) != 0) parts.Add("E");
        if ((mask & 4) != 0) parts.Add("S");
        if ((mask & 8) != 0) parts.Add("W");
        return string.Join('+', parts);
    }

    private static string ConcatJoin(int mask)
    {
        string s = "";
        if ((mask & 1) != 0) s += "N";
        if ((mask & 2) != 0) s += "E";
        if ((mask & 4) != 0) s += "S";
        if ((mask & 8) != 0) s += "W";
        return s;
    }

    private static string FirstExists(params string[] paths)
    {
        foreach (var p in paths)
            if (ResourceLoader.Exists(p)) return p;
        return null;
    }
}

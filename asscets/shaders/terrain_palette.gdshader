// CoW 地形调色板解码：源贴图像素 (R,G) 是 64x64 调色板坐标（值/4 取整）
// 与 CoW biome_palettes 机制一致：整张图所有不透明像素经查表上色
// ✅ alpha 语义对齐 CoW spritecreator.cpp: alpha>0 即视为不透明(查表输出 alpha=1)
//    部分源图(teleporttile 等) alpha 存的是别的数据(2/4/8...), 不是透明度!
shader_type canvas_item;

uniform sampler2D palette_texture : filter_nearest, repeat_disable;
uniform bool strip_lava_land = false;

void fragment() {
	vec4 src = texture(TEXTURE, UV);
	if (src.a <= 0.0) {
		COLOR = src;
	} else {
		vec2 coord = floor(src.rg * 255.0 / 4.0);
		// 岩浆复用 DS 废土海岸，但不要其中的草边（调色板第 2 行）和崖壁（第 17 行前段）。
		// 透明区域由 Grids 的纯岩浆基底层接住，不会露黑底。
		bool grass_edge = strip_lava_land && coord.y == 2.0;
		bool cliff_edge = strip_lava_land && coord.y == 17.0 && coord.x <= 8.0;
		if (grass_edge || cliff_edge) {
			COLOR = vec4(0.0);
		} else {
			vec3 col = texture(palette_texture, (coord + 0.5) / 64.0).rgb;
			COLOR = vec4(col, 1.0);
		}
	}
}

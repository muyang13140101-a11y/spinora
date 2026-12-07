use std::f32::consts::PI;

#[derive(Clone, Debug)]
pub struct CdInlayMetadata {
    pub title: String,
    pub artist: String,
    pub album: String,
    pub lyrics_line1: String,
    pub lyrics_line2: String,
    pub vibrant_rgb: [u8; 3],
    pub dark_muted_rgb: [u8; 3],
}

impl Default for CdInlayMetadata {
    fn default() -> Self {
        Self {
            title: "HARDER, BETTER, FASTER, STRONGER".to_string(),
            artist: "DAFT PUNK".to_string(),
            album: "DISCOVERY".to_string(),
            lyrics_line1: "Work it harder, make it better".to_string(),
            lyrics_line2: "Do it faster, makes us stronger".to_string(),
            vibrant_rgb: [124, 92, 252],
            dark_muted_rgb: [32, 42, 74],
        }
    }
}

/// 1:1 port of `createRadialRainbowTexture()` (`src/cdModel.js` lines 281-328)
/// 78% bright silver base + 22% low-saturation 8-sector cosine rainbow spectrum + concentric micro-track modulation
pub fn create_radial_rainbow_texture(size: usize) -> Vec<u8> {
    let mut rgba = vec![0u8; size * size * 4];
    let cx = size as f32 * 0.5;
    let cy = size as f32 * 0.5;

    for y in 0..size {
        for x in 0..size {
            let dx = x as f32 - cx;
            let dy = y as f32 - cy;
            let dist = (dx * dx + dy * dy).sqrt();
            let angle = dy.atan2(dx);

            let phase = angle * 2.0 + (dist / size as f32) * 2.2;
            let r_spec = 0.5 + 0.5 * (phase + 0.0).cos();
            let g_spec = 0.5 + 0.5 * (phase + 2.094).cos();
            let b_spec = 0.5 + 0.5 * (phase + 4.188).cos();

            let track_pattern = 0.94 + 0.06 * (dist * 2.8).sin();

            let r = ((212.0 * 0.78 + r_spec * 255.0 * 0.22) * track_pattern).clamp(0.0, 255.0) as u8;
            let g = ((218.0 * 0.78 + g_spec * 255.0 * 0.22) * track_pattern).clamp(0.0, 255.0) as u8;
            let b = ((226.0 * 0.78 + b_spec * 255.0 * 0.22) * track_pattern).clamp(0.0, 255.0) as u8;

            let idx = (y * size + x) * 4;
            rgba[idx] = r;
            rgba[idx + 1] = g;
            rgba[idx + 2] = b;
            rgba[idx + 3] = 255;
        }
    }
    rgba
}

/// 1:1 port of `generateBarcodePattern(seedStr)` (`src/cdModel.js` lines 1951-1966)
pub fn generate_barcode_pattern(seed_str: &str) -> Vec<(bool, usize)> {
    let mut hash: i32 = 2166136261u32 as i32;
    for ch in seed_str.encode_utf16() {
        hash ^= ch as i32;
        hash = hash.wrapping_mul(16777619);
    }
    let mut bars = Vec::with_capacity(45);
    for i in 0..42 {
        let bits = (hash as u32 >> (i % 24)) & 7;
        let is_bar = i % 2 == 0;
        let width = ((bits % 3) + 1) as usize;
        bars.push((is_bar, width));
    }
    bars.push((true, 1));
    bars.push((false, 1));
    bars.push((true, 1));
    bars
}

/// 1:1 port of `createCDBackInlayTexture(track, lyricsQuote)` (`src/cdModel.js` lines 1742-1949)
pub fn create_cd_back_inlay_texture(
    size: usize,
    meta: &CdInlayMetadata,
    cover_rgba: Option<(&[u8], u32, u32)>,
) -> Vec<u8> {
    let mut canvas = vec![0u8; size * size * 4];
    let [vr, vg, vb] = meta.vibrant_rgb;
    let [mr, mg, mb] = meta.dark_muted_rgb;
    let scale = size as f32 / 1024.0;
    let s = |v: usize| -> usize { ((v as f32) * scale).round() as usize };

    // 1. Base album art + diagonal palette color wash + radial vignette
    for y in 0..size {
        let ny = y as f32 / size as f32;
        for x in 0..size {
            let nx = x as f32 / size as f32;
            let idx = (y * size + x) * 4;

            let mut br = 12.0f32;
            let mut bg = 14.0f32;
            let mut bb = 20.0f32;

            if let Some((cov, cw, ch)) = cover_rgba {
                if cw > 0 && ch > 0 && cov.len() >= (cw * ch * 4) as usize {
                    let sx = ((nx * cw as f32) as u32).min(cw - 1);
                    let sy = ((ny * ch as f32) as u32).min(ch - 1);
                    let c_idx = ((sy * cw + sx) * 4) as usize;
                    br = br * 0.58 + cov[c_idx] as f32 * 0.42;
                    bg = bg * 0.58 + cov[c_idx + 1] as f32 * 0.42;
                    bb = bb * 0.58 + cov[c_idx + 2] as f32 * 0.42;
                }
            }

            let diag = (nx + ny) * 0.5;
            let (wr, wg, wb, wa) = if diag < 0.5 {
                let t = diag * 2.0;
                (
                    vr as f32 * (1.0 - t) + mr as f32 * t,
                    vg as f32 * (1.0 - t) + mg as f32 * t,
                    vb as f32 * (1.0 - t) + mb as f32 * t,
                    0.52 * (1.0 - t) + 0.80 * t,
                )
            } else {
                let t = (diag - 0.5) * 2.0;
                (
                    mr as f32 * (1.0 - t) + 8.0 * t,
                    mg as f32 * (1.0 - t) + 10.0 * t,
                    mb as f32 * (1.0 - t) + 15.0 * t,
                    0.80 * (1.0 - t) + 0.92 * t,
                )
            };

            let mut r = br * (1.0 - wa) + wr * wa;
            let mut g = bg * (1.0 - wa) + wg * wa;
            let mut b = bb * (1.0 - wa) + wb * wa;

            let dist = ((nx - 0.5).powi(2) + (ny - 0.45).powi(2)).sqrt();
            let vig = ((dist - 0.18) / 0.52).clamp(0.0, 1.0) * 0.70;
            r = r * (1.0 - vig) + 6.0 * vig;
            g = g * (1.0 - vig) + 8.0 * vig;
            b = b * (1.0 - vig) + 12.0 * vig;

            canvas[idx] = r.clamp(0.0, 255.0) as u8;
            canvas[idx + 1] = g.clamp(0.0, 255.0) as u8;
            canvas[idx + 2] = b.clamp(0.0, 255.0) as u8;
            canvas[idx + 3] = 255;
        }
    }

    // 2. Left & right spine ribbons (spineW = 56px at 1024) + top accent bar
    let spine_w = s(56).max(8);
    fill_rect_alpha(&mut canvas, size, 0, 0, spine_w, size, [0, 0, 0, 118]);
    fill_rect_alpha(&mut canvas, size, size - spine_w, 0, spine_w, size, [0, 0, 0, 118]);
    fill_rect_alpha(&mut canvas, size, spine_w, 0, s(2).max(1), size, [255, 255, 255, 50]);
    fill_rect_alpha(&mut canvas, size, size - spine_w, 0, s(2).max(1), size, [255, 255, 255, 50]);
    fill_rect_alpha(&mut canvas, size, spine_w, 0, size - spine_w * 2, s(6).max(2), [vr, vg, vb, 255]);

    // 3. Top COMPACT DISC badge & Gold HI-RES AUDIO badge
    stroke_rect_alpha(&mut canvas, size, s(96), s(62), s(204), s(66), s(2).max(1), [255, 255, 255, 130]);
    draw_bitmap_text(&mut canvas, size, s(112), s(74), "COMPACT DISC", s(2).max(1), [245, 248, 255, 235]);
    draw_bitmap_text(&mut canvas, size, s(112), s(100), "DIGITAL AUDIO", s(2).max(1), [200, 210, 230, 190]);

    fill_rect_alpha(&mut canvas, size, s(764), s(62), s(164), s(66), [212, 175, 55, 44]);
    stroke_rect_alpha(&mut canvas, size, s(764), s(62), s(164), s(66), s(2).max(1), [238, 205, 102, 200]);
    draw_bitmap_text(&mut canvas, size, s(780), s(74), "HI-RES AUDIO", s(2).max(1), [248, 224, 142, 245]);
    draw_bitmap_text(&mut canvas, size, s(780), s(100), "96KHZ / 24BIT", s(2).max(1), [238, 205, 102, 210]);

    // 4. Header: AUDIOPHILE ARCHIVAL SERIES + Track/Album Title + Artist
    draw_bitmap_text(&mut canvas, size, s(96), s(162), "SPINORA AUDIOPHILE ARCHIVAL SERIES", s(2).max(1), [vr, vg, vb, 235]);
    let clean_title = ascii_fallback(&meta.title, "SPINORA EDITION").to_uppercase();
    let clean_artist = ascii_fallback(&meta.artist, "MASTER ARTIST").to_uppercase();
    draw_bitmap_text(&mut canvas, size, s(96), s(204), &clean_title, s(4).max(2), [255, 255, 255, 250]);
    draw_bitmap_text(&mut canvas, size, s(96), s(268), &clean_artist, s(3).max(1), [215, 224, 242, 215]);

    // 5. Divider lines (y = 338 & y = 755)
    fill_rect_alpha(&mut canvas, size, s(96), s(338), size - s(192), s(2).max(1), [255, 255, 255, 58]);
    fill_rect_alpha(&mut canvas, size, s(96), s(755), size - s(192), s(2).max(1), [255, 255, 255, 48]);

    // 6. Center Acoustic Concentric Rings + Crosshair + Lyrics Quote Box
    let cx = size as f32 * 0.5;
    let cy = s(540) as f32;
    for &r in &[165.0f32, 130.0, 95.0] {
        stroke_circle_alpha(&mut canvas, size, cx, cy, r * scale, (1.5 * scale).max(1.0), [255, 255, 255, 32]);
    }
    fill_rect_alpha(&mut canvas, size, s(512 - 24), s(540), s(48), s(2).max(1), [vr, vg, vb, 160]);
    fill_rect_alpha(&mut canvas, size, s(512), s(540 - 24), s(2).max(1), s(48), [vr, vg, vb, 160]);

    let q1 = ascii_fallback(&meta.lyrics_line1, "IMMERSIVE 3D ACOUSTIC EXPERIENCE").to_uppercase();
    let q2 = ascii_fallback(&meta.lyrics_line2, "HIGH FIDELITY OPTICAL STREAM").to_uppercase();
    draw_bitmap_text_centered(&mut canvas, size, s(512), s(492), &format!("\"{}\"", q1), s(2).max(1), [245, 248, 255, 230]);
    draw_bitmap_text_centered(&mut canvas, size, s(512), s(532), &q2, s(2).max(1), [210, 220, 240, 200]);
    draw_bitmap_text_centered(
        &mut canvas,
        size,
        s(512),
        s(672),
        "DISC FORMAT: CD-DA  *  SAMPLING: 44.1KHZ / 16-BIT PCM",
        s(2).max(1),
        [185, 195, 215, 155],
    );
    draw_bitmap_text_centered(
        &mut canvas,
        size,
        s(512),
        s(704),
        "MATRIX CODE: S3D-2026-JP-00192  *  MASTERED FOR HIGH DYNAMIC RANGE",
        s(2).max(1),
        [175, 185, 205, 140],
    );

    // 7. Bottom Left Copyright & Technical Badges + Bottom Right EAN-13 Barcode
    draw_bitmap_text(&mut canvas, size, s(96), s(790), "(P) & (C) 2026 SPINORA AUDIO LABS.", s(2).max(1), [220, 228, 242, 185]);
    draw_bitmap_text(&mut canvas, size, s(96), s(822), "ALL RIGHTS RESERVED. MADE IN STEREO.", s(2).max(1), [195, 205, 220, 155]);
    draw_bitmap_text(&mut canvas, size, s(96), s(874), "[ DOLBY ATMOS ]  [ DSD DIRECT ]  [ 3D NATIVE ]", s(2).max(1), [vr, vg, vb, 225]);

    let (bx, by, bw, bh) = (s(688), s(782), s(240), s(128));
    fill_rect_alpha(&mut canvas, size, bx, by, bw, bh, [246, 247, 251, 248]);
    let bars = generate_barcode_pattern(&format!("{}-{}", meta.title, meta.artist));
    let mut cur_x = bx + s(18);
    let max_bar_x = bx + bw - s(18);
    let unit_w = s(2).max(1);
    for (is_bar, w) in bars {
        let bar_w = w * unit_w;
        if cur_x + bar_w > max_bar_x {
            break;
        }
        if is_bar {
            fill_rect_alpha(&mut canvas, size, cur_x, by + s(16), bar_w, bh - s(42), [17, 19, 24, 255]);
        }
        cur_x += bar_w;
    }
    draw_bitmap_text_centered(&mut canvas, size, bx + bw / 2, by + bh - s(22), "4 988002 202694", s(2).max(1), [20, 22, 28, 240]);

    canvas
}

/// 1:1 port of `createLaserEngravingTexture(text)` (`src/cdModel.js` lines 178-218)
/// Renders radial engraved characters along r = 430/1024 with ice-blue glow (`#80bfff`)
pub fn create_laser_engraving_texture(size: usize, custom_text: &str) -> Vec<u8> {
    let mut rgba = vec![0u8; size * size * 4];
    let display = if custom_text.trim().is_empty() {
        "MASTER AUDIOPHILE * 96KHZ/24BIT * SPECIAL EDITION".to_string()
    } else {
        ascii_fallback(custom_text, "MASTER AUDIOPHILE * 96KHZ/24BIT").to_uppercase()
    };

    let chars: Vec<char> = display.chars().collect();
    let cx = size as f32 * 0.5;
    let cy = size as f32 * 0.5;
    let radius = size as f32 * (430.0 / 1024.0);
    let total_angle = PI * 1.55;
    let start_angle = -PI * 0.775;
    let step = total_angle / (chars.len().max(1) as f32);
    let glyph_scale = ((size as f32) / 256.0).max(1.0);

    for (i, ch) in chars.into_iter().enumerate() {
        let angle = start_angle + (i as f32) * step;
        draw_rotated_glyph(
            &mut rgba,
            size,
            cx,
            cy,
            radius,
            angle,
            ch,
            glyph_scale,
            [240, 246, 255, 240],
            [128, 191, 255, 140],
        );
    }

    rgba
}

/// 1:1 port of `createContactShadowTexture()` (`src/cdModel.js` lines 371-393)
pub fn create_contact_shadow_texture(size: usize) -> Vec<u8> {
    let mut rgba = vec![0u8; size * size * 4];
    let stops: [(f32, f32); 7] = [
        (0.00, 0.75),
        (0.25, 0.62),
        (0.45, 0.42),
        (0.65, 0.22),
        (0.80, 0.08),
        (0.92, 0.02),
        (1.00, 0.00),
    ];
    let half = size as f32 * 0.5;

    for y in 0..size {
        for x in 0..size {
            let dx = (x as f32 - half) / half;
            let dy = (y as f32 - half) / half;
            let r = (dx * dx + dy * dy).sqrt().clamp(0.0, 1.0);

            let mut alpha = 0.0f32;
            for w in stops.windows(2) {
                let (r0, a0) = w[0];
                let (r1, a1) = w[1];
                if r >= r0 && r <= r1 {
                    let t = (r - r0) / (r1 - r0).max(1e-5);
                    alpha = a0 + (a1 - a0) * t;
                    break;
                }
            }

            let idx = (y * size + x) * 4;
            rgba[idx] = 4;
            rgba[idx + 1] = 6;
            rgba[idx + 2] = 12;
            rgba[idx + 3] = (alpha * 255.0).clamp(0.0, 255.0) as u8;
        }
    }
    rgba
}

fn ascii_fallback(input: &str, fallback: &str) -> String {
    let filtered: String = input
        .chars()
        .map(|c| if c.is_ascii_graphic() || c == ' ' { c } else { '*' })
        .collect();
    let trimmed = filtered.trim_matches(|c: char| c == '*' || c == ' ');
    if trimmed.len() >= 2 {
        filtered.chars().take(28).collect()
    } else {
        fallback.to_string()
    }
}

fn fill_rect_alpha(buf: &mut [u8], stride: usize, x0: usize, y0: usize, w: usize, h: usize, c: [u8; 4]) {
    let a = c[3] as f32 / 255.0;
    for y in y0..(y0 + h).min(stride) {
        for x in x0..(x0 + w).min(stride) {
            let idx = (y * stride + x) * 4;
            buf[idx] = (buf[idx] as f32 * (1.0 - a) + c[0] as f32 * a) as u8;
            buf[idx + 1] = (buf[idx + 1] as f32 * (1.0 - a) + c[1] as f32 * a) as u8;
            buf[idx + 2] = (buf[idx + 2] as f32 * (1.0 - a) + c[2] as f32 * a) as u8;
            buf[idx + 3] = 255;
        }
    }
}

fn stroke_rect_alpha(
    buf: &mut [u8],
    stride: usize,
    x0: usize,
    y0: usize,
    w: usize,
    h: usize,
    thick: usize,
    c: [u8; 4],
) {
    fill_rect_alpha(buf, stride, x0, y0, w, thick, c);
    fill_rect_alpha(buf, stride, x0, y0 + h.saturating_sub(thick), w, thick, c);
    fill_rect_alpha(buf, stride, x0, y0, thick, h, c);
    fill_rect_alpha(buf, stride, x0 + w.saturating_sub(thick), y0, thick, h, c);
}

fn stroke_circle_alpha(
    buf: &mut [u8],
    stride: usize,
    cx: f32,
    cy: f32,
    radius: f32,
    half_width: f32,
    c: [u8; 4],
) {
    let min_x = (cx - radius - half_width - 1.0).max(0.0) as usize;
    let max_x = (cx + radius + half_width + 1.0).min(stride as f32 - 1.0) as usize;
    let min_y = (cy - radius - half_width - 1.0).max(0.0) as usize;
    let max_y = (cy + radius + half_width + 1.0).min(stride as f32 - 1.0) as usize;
    let base_a = c[3] as f32 / 255.0;

    for y in min_y..=max_y {
        for x in min_x..=max_x {
            let d = (((x as f32 - cx).powi(2) + (y as f32 - cy).powi(2)).sqrt() - radius).abs();
            if d <= half_width {
                let aa = (1.0 - d / half_width) * base_a;
                let idx = (y * stride + x) * 4;
                buf[idx] = (buf[idx] as f32 * (1.0 - aa) + c[0] as f32 * aa) as u8;
                buf[idx + 1] = (buf[idx + 1] as f32 * (1.0 - aa) + c[1] as f32 * aa) as u8;
                buf[idx + 2] = (buf[idx + 2] as f32 * (1.0 - aa) + c[2] as f32 * aa) as u8;
            }
        }
    }
}

fn draw_bitmap_text_centered(
    buf: &mut [u8],
    stride: usize,
    center_x: usize,
    y: usize,
    text: &str,
    scale: usize,
    color: [u8; 4],
) {
    let char_advance = 6 * scale;
    let total_w = text.chars().count() * char_advance;
    let start_x = center_x.saturating_sub(total_w / 2);
    draw_bitmap_text(buf, stride, start_x, y, text, scale, color);
}

fn draw_bitmap_text(
    buf: &mut [u8],
    stride: usize,
    x: usize,
    y: usize,
    text: &str,
    scale: usize,
    color: [u8; 4],
) {
    let mut cur_x = x;
    let advance = 6 * scale;
    for ch in text.chars() {
        if cur_x + 5 * scale >= stride {
            break;
        }
        let rows = glyph_5x7(ch);
        for (ry, row_bits) in rows.iter().enumerate() {
            for rx in 0..5usize {
                if (row_bits >> (4 - rx)) & 1 == 1 {
                    fill_rect_alpha(buf, stride, cur_x + rx * scale, y + ry * scale, scale, scale, color);
                }
            }
        }
        cur_x += advance;
    }
}

fn draw_rotated_glyph(
    buf: &mut [u8],
    stride: usize,
    cx: f32,
    cy: f32,
    radius: f32,
    angle: f32,
    ch: char,
    scale: f32,
    fg: [u8; 4],
    glow: [u8; 4],
) {
    let rows = glyph_5x7(ch);
    let cos_a = angle.cos();
    let sin_a = angle.sin();

    for (ry, row_bits) in rows.iter().enumerate() {
        for rx in 0..5usize {
            if (row_bits >> (4 - rx)) & 1 == 0 {
                continue;
            }
            let lx = (rx as f32 - 2.0) * scale * 1.45;
            let ly = -radius + (ry as f32 - 3.0) * scale * 1.45;
            let wx = cx + lx * cos_a - ly * sin_a;
            let wy = cy + lx * sin_a + ly * cos_a;

            let px = wx.round() as isize;
            let py = wy.round() as isize;
            // Subtle ice-blue laser glow halo + crisp core pixel
            for oy in -1..=1isize {
                for ox in -1..=1isize {
                    let tx = px + ox;
                    let ty = py + oy;
                    if tx >= 0 && ty >= 0 && (tx as usize) < stride && (ty as usize) < stride {
                        let idx = ((ty as usize) * stride + (tx as usize)) * 4;
                        let col = if ox == 0 && oy == 0 { fg } else { glow };
                        if col[3] >= buf[idx + 3] {
                            buf[idx] = col[0];
                            buf[idx + 1] = col[1];
                            buf[idx + 2] = col[2];
                            buf[idx + 3] = col[3];
                        }
                    }
                }
            }
        }
    }
}

/// Compact 5x7 uppercase & symbol bitmap font for zero-dependency native texture typography
fn glyph_5x7(c: char) -> [u8; 7] {
    match c.to_ascii_uppercase() {
        'A' => [0b01110, 0b10001, 0b10001, 0b11111, 0b10001, 0b10001, 0b10001],
        'B' => [0b11110, 0b10001, 0b10001, 0b11110, 0b10001, 0b10001, 0b11110],
        'C' => [0b01110, 0b10001, 0b10000, 0b10000, 0b10000, 0b10001, 0b01110],
        'D' => [0b11100, 0b10010, 0b10001, 0b10001, 0b10001, 0b10010, 0b11100],
        'E' => [0b11111, 0b10000, 0b10000, 0b11110, 0b10000, 0b10000, 0b11111],
        'F' => [0b11111, 0b10000, 0b10000, 0b11110, 0b10000, 0b10000, 0b10000],
        'G' => [0b01110, 0b10001, 0b10000, 0b10111, 0b10001, 0b10001, 0b01110],
        'H' => [0b10001, 0b10001, 0b10001, 0b11111, 0b10001, 0b10001, 0b10001],
        'I' => [0b01110, 0b00100, 0b00100, 0b00100, 0b00100, 0b00100, 0b01110],
        'J' => [0b00111, 0b00010, 0b00010, 0b00010, 0b10010, 0b10010, 0b01100],
        'K' => [0b10001, 0b10010, 0b10100, 0b11000, 0b10100, 0b10010, 0b10001],
        'L' => [0b10000, 0b10000, 0b10000, 0b10000, 0b10000, 0b10000, 0b11111],
        'M' => [0b10001, 0b11011, 0b10101, 0b10101, 0b10001, 0b10001, 0b10001],
        'N' => [0b10001, 0b11001, 0b10101, 0b10011, 0b10001, 0b10001, 0b10001],
        'O' => [0b01110, 0b10001, 0b10001, 0b10001, 0b10001, 0b10001, 0b01110],
        'P' => [0b11110, 0b10001, 0b10001, 0b11110, 0b10000, 0b10000, 0b10000],
        'Q' => [0b01110, 0b10001, 0b10001, 0b10001, 0b10101, 0b10010, 0b01101],
        'R' => [0b11110, 0b10001, 0b10001, 0b11110, 0b10100, 0b10010, 0b10001],
        'S' => [0b01111, 0b10000, 0b10000, 0b01110, 0b00001, 0b00001, 0b11110],
        'T' => [0b11111, 0b00100, 0b00100, 0b00100, 0b00100, 0b00100, 0b00100],
        'U' => [0b10001, 0b10001, 0b10001, 0b10001, 0b10001, 0b10001, 0b01110],
        'V' => [0b10001, 0b10001, 0b10001, 0b10001, 0b10001, 0b01010, 0b00100],
        'W' => [0b10001, 0b10001, 0b10001, 0b10101, 0b10101, 0b11011, 0b10001],
        'X' => [0b10001, 0b10001, 0b01010, 0b00100, 0b01010, 0b10001, 0b10001],
        'Y' => [0b10001, 0b10001, 0b01010, 0b00100, 0b00100, 0b00100, 0b00100],
        'Z' => [0b11111, 0b00001, 0b00010, 0b00100, 0b01000, 0b10000, 0b11111],
        '0' => [0b01110, 0b10001, 0b10011, 0b10101, 0b11001, 0b10001, 0b01110],
        '1' => [0b00100, 0b01100, 0b00100, 0b00100, 0b00100, 0b00100, 0b01110],
        '2' => [0b01110, 0b10001, 0b00001, 0b00110, 0b01000, 0b10000, 0b11111],
        '3' => [0b11110, 0b00001, 0b00001, 0b01110, 0b00001, 0b00001, 0b11110],
        '4' => [0b00010, 0b00110, 0b01010, 0b10010, 0b11111, 0b00010, 0b00010],
        '5' => [0b11111, 0b10000, 0b11110, 0b00001, 0b00001, 0b10001, 0b01110],
        '6' => [0b01110, 0b10000, 0b10000, 0b11110, 0b10001, 0b10001, 0b01110],
        '7' => [0b11111, 0b00001, 0b00010, 0b00100, 0b01000, 0b01000, 0b01000],
        '8' => [0b01110, 0b10001, 0b10001, 0b01110, 0b10001, 0b10001, 0b01110],
        '9' => [0b01110, 0b10001, 0b10001, 0b01111, 0b00001, 0b00001, 0b01110],
        '-' => [0b00000, 0b00000, 0b00000, 0b11111, 0b00000, 0b00000, 0b00000],
        '.' => [0b00000, 0b00000, 0b00000, 0b00000, 0b00000, 0b01100, 0b01100],
        ':' => [0b00000, 0b01100, 0b01100, 0b00000, 0b01100, 0b01100, 0b00000],
        '/' => [0b00001, 0b00010, 0b00010, 0b00100, 0b01000, 0b01000, 0b10000],
        '*' | '·' => [0b00000, 0b00100, 0b01110, 0b00100, 0b00000, 0b00000, 0b00000],
        '[' | '(' => [0b01110, 0b01000, 0b01000, 0b01000, 0b01000, 0b01000, 0b01110],
        ']' | ')' => [0b01110, 0b00010, 0b00010, 0b00010, 0b00010, 0b00010, 0b01110],
        '"' => [0b01010, 0b01010, 0b00000, 0b00000, 0b00000, 0b00000, 0b00000],
        '&' => [0b01100, 0b10010, 0b01100, 0b01010, 0b10001, 0b10010, 0b01101],
        _ => [0b00000, 0b00000, 0b00000, 0b00000, 0b00000, 0b00000, 0b00000],
    }
}

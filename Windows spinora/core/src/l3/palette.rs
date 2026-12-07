use serde::{Deserialize, Serialize};

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct ExtractedPalette {
    pub primary: [f32; 3],
    pub secondary: [f32; 3],
    pub accent: [f32; 3],
    /// Distinctly shifted saturation/lightness plinth color for Vinyl/Phonograph base
    pub vinyl_plinth: [f32; 3],
    /// Luminous cover-extracted colored-transparent crystal tint for Cassette shell
    #[serde(default = "default_cassette_crystal")]
    pub cassette_crystal: [f32; 3],
    /// Coordinated metallic anodizing tint for Cassette open-reel flanges
    #[serde(default = "default_cassette_accent")]
    pub cassette_accent: [f32; 3],
    pub primary_hex: String,
    pub secondary_hex: String,
    pub accent_hex: String,
    pub vinyl_plinth_hex: String,
}

fn default_cassette_crystal() -> [f32; 3] {
    [0.24, 0.56, 0.92]
}

fn default_cassette_accent() -> [f32; 3] {
    [0.78, 0.86, 0.96]
}

impl Default for ExtractedPalette {
    fn default() -> Self {
        Self {
            primary: [0.27, 0.36, 0.58],
            secondary: [0.13, 0.18, 0.31],
            accent: [0.47, 0.35, 0.66],
            vinyl_plinth: [0.22, 0.25, 0.34],
            cassette_crystal: default_cassette_crystal(),
            cassette_accent: default_cassette_accent(),
            primary_hex: "#455c94".to_string(),
            secondary_hex: "#212e4f".to_string(),
            accent_hex: "#7859a8".to_string(),
            vinyl_plinth_hex: "#384057".to_string(),
        }
    }
}

fn to_hex(rgb: [f32; 3]) -> String {
    let r = (rgb[0].clamp(0.0, 1.0) * 255.0).round() as u8;
    let g = (rgb[1].clamp(0.0, 1.0) * 255.0).round() as u8;
    let b = (rgb[2].clamp(0.0, 1.0) * 255.0).round() as u8;
    format!("#{r:02x}{g:02x}{b:02x}")
}

fn rgb_to_hsl(rgb: [f32; 3]) -> [f32; 3] {
    let (r, g, b) = (rgb[0], rgb[1], rgb[2]);
    let max = r.max(g).max(b);
    let min = r.min(g).min(b);
    let l = (max + min) * 0.5;
    if (max - min).abs() < 1e-5 {
        return [0.0, 0.0, l];
    }
    let d = max - min;
    let s = if l > 0.5 { d / (2.0 - max - min) } else { d / (max + min) };
    let mut h = if (max - r).abs() < 1e-5 {
        (g - b) / d + if g < b { 6.0 } else { 0.0 }
    } else if (max - g).abs() < 1e-5 {
        (b - r) / d + 2.0
    } else {
        (r - g) / d + 4.0
    };
    h /= 6.0;
    [h, s, l]
}

fn hsl_to_rgb(hsl: [f32; 3]) -> [f32; 3] {
    let (h, s, l) = (hsl[0], hsl[1], hsl[2]);
    if s <= 1e-5 {
        return [l, l, l];
    }
    let hue2rgb = |p: f32, q: f32, mut t: f32| -> f32 {
        if t < 0.0 { t += 1.0; }
        if t > 1.0 { t -= 1.0; }
        if t < 1.0 / 6.0 { return p + (q - p) * 6.0 * t; }
        if t < 0.5 { return q; }
        if t < 2.0 / 3.0 { return p + (q - p) * (2.0 / 3.0 - t) * 6.0; }
        p
    };
    let q = if l < 0.5 { l * (1.0 + s) } else { l + s - l * s };
    let p = 2.0 * l - q;
    [
        hue2rgb(p, q, h + 1.0 / 3.0),
        hue2rgb(p, q, h),
        hue2rgb(p, q, h - 1.0 / 3.0),
    ]
}

/// Extract dominant, secondary, accent, and distinct vinyl-plinth colors from RGBA8 artwork.
pub fn extract_palette_from_rgba(rgba: &[u8], width: u32, height: u32) -> ExtractedPalette {
    if width == 0 || height == 0 || rgba.len() < (width * height * 4) as usize {
        return ExtractedPalette::default();
    }

    let step_x = (width / 24).max(1);
    let step_y = (height / 24).max(1);
    let mut samples: Vec<[f32; 3]> = Vec::with_capacity(600);

    let mut y = 0;
    while y < height {
        let mut x = 0;
        while x < width {
            let idx = ((y * width + x) * 4) as usize;
            let a = rgba[idx + 3];
            if a > 64 {
                let rgb = [
                    rgba[idx] as f32 / 255.0,
                    rgba[idx + 1] as f32 / 255.0,
                    rgba[idx + 2] as f32 / 255.0,
                ];
                let lum = 0.2126 * rgb[0] + 0.7152 * rgb[1] + 0.0722 * rgb[2];
                if lum > 0.05 && lum < 0.94 {
                    samples.push(rgb);
                }
            }
            x += step_x;
        }
        y += step_y;
    }

    if samples.len() < 4 {
        return ExtractedPalette::default();
    }

    // 4-cluster K-Means (6 iterations)
    let mut centroids = [
        samples[0],
        samples[samples.len() / 3],
        samples[(samples.len() * 2) / 3],
        samples[samples.len() - 1],
    ];
    let mut counts = [0usize; 4];

    for _ in 0..6 {
        let mut sums = [[0.0f32; 3]; 4];
        counts = [0usize; 4];
        for s in &samples {
            let mut best_k = 0;
            let mut best_d = f32::MAX;
            for (k, c) in centroids.iter().enumerate() {
                let d = (s[0] - c[0]).powi(2) + (s[1] - c[1]).powi(2) + (s[2] - c[2]).powi(2);
                if d < best_d {
                    best_d = d;
                    best_k = k;
                }
            }
            sums[best_k][0] += s[0];
            sums[best_k][1] += s[1];
            sums[best_k][2] += s[2];
            counts[best_k] += 1;
        }
        for k in 0..4 {
            if counts[k] > 0 {
                centroids[k] = [
                    sums[k][0] / counts[k] as f32,
                    sums[k][1] / counts[k] as f32,
                    sums[k][2] / counts[k] as f32,
                ];
            }
        }
    }

    let mut ranked: Vec<(usize, f32, [f32; 3])> = (0..4)
        .map(|k| {
            let hsl = rgb_to_hsl(centroids[k]);
            let score = counts[k] as f32 * (0.6 + hsl[1] * 0.9);
            (k, score, centroids[k])
        })
        .collect();
    ranked.sort_by(|a, b| b.1.partial_cmp(&a.1).unwrap_or(std::cmp::Ordering::Equal));

    let primary = ranked[0].2;
    let secondary = ranked[1].2;
    let accent = ranked[2].2;

    // Vinyl plinth intentionally shifts saturation/lightness so it never blends flatly into background
    let p_hsl = rgb_to_hsl(primary);
    let plinth_hsl = [
        (p_hsl[0] + 0.04) % 1.0,
        (p_hsl[1] * 0.55).clamp(0.12, 0.42),
        if p_hsl[2] > 0.45 { 0.24 } else { 0.36 },
    ];
    let vinyl_plinth = hsl_to_rgb(plinth_hsl);

    // Perceptual HSL Vibrancy Histogram Extractor for Colored-Transparent Cassette Crystal:
    // Finds the richest chromatic hue across all cover samples (12 hue buckets) so even dark/moody
    // covers (e.g. deep oceanic blue, crimson shadow, forest emerald) yield a vivid, luminous crystal tint!
    let mut hue_weights = [0.0f32; 12];
    let mut hue_sin = [0.0f32; 12];
    let mut hue_cos = [0.0f32; 12];
    let mut total_chroma_weight = 0.0f32;
    for s in &samples {
        let hsl = rgb_to_hsl(*s);
        if hsl[1] > 0.07 && hsl[2] > 0.06 && hsl[2] < 0.94 {
            let mid_l = 1.0 - ((hsl[2] - 0.48).abs() * 1.45).clamp(0.0, 0.85);
            let w = hsl[1].powf(1.25) * mid_l;
            let bucket = ((hsl[0] * 12.0).floor() as usize).min(11);
            let ang = hsl[0] * std::f32::consts::TAU;
            hue_weights[bucket] += w;
            hue_sin[bucket] += ang.sin() * w;
            hue_cos[bucket] += ang.cos() * w;
            total_chroma_weight += w;
        }
    }

    let (cassette_crystal, cassette_accent) = if total_chroma_weight > 0.35 {
        let mut best_b = 0usize;
        for b in 1..12 {
            if hue_weights[b] > hue_weights[best_b] {
                best_b = b;
            }
        }
        let mut mean_ang = hue_sin[best_b].atan2(hue_cos[best_b]);
        if mean_ang < 0.0 {
            mean_ang += std::f32::consts::TAU;
        }
        let dom_h = (mean_ang / std::f32::consts::TAU).clamp(0.0, 1.0);
        // Jewel-grade optical crystal: rich saturation + luminous mid-high lightness distinct from dark stage backdrop
        let crystal = hsl_to_rgb([dom_h, 0.82, 0.56]);
        let reel_acc = hsl_to_rgb([(dom_h + 0.03) % 1.0, 0.52, 0.76]);
        (crystal, reel_acc)
    } else {
        // Pure monochrome B&W cover -> sleek icy titanium-quartz transparent tech tint
        ([0.58, 0.76, 0.94], [0.84, 0.88, 0.94])
    };

    ExtractedPalette {
        primary,
        secondary,
        accent,
        vinyl_plinth,
        cassette_crystal,
        cassette_accent,
        primary_hex: to_hex(primary),
        secondary_hex: to_hex(secondary),
        accent_hex: to_hex(accent),
        vinyl_plinth_hex: to_hex(vinyl_plinth),
    }
}

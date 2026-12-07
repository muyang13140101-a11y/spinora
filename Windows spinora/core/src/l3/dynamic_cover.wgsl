struct DynUniforms {
    // x=time_secs, y=pointer_x, z=pointer_y, w=aspect
    params: vec4<f32>,
    primary_color: vec4<f32>,
    accent_color: vec4<f32>,
};

@group(0) @binding(0)
var<uniform> u: DynUniforms;

@group(0) @binding(1)
var t_cover: texture_2d<f32>;

@group(0) @binding(2)
var s_cover: sampler;

struct VsOut {
    @builtin(position) clip_pos: vec4<f32>,
    @location(0) uv: vec2<f32>,
};

@vertex
fn vs_main(@builtin(vertex_index) vid: u32) -> VsOut {
    var pos = array<vec2<f32>, 3>(
        vec2<f32>(-1.0, -1.0),
        vec2<f32>( 3.0, -1.0),
        vec2<f32>(-1.0,  3.0)
    );
    let p = pos[vid];
    var out: VsOut;
    out.clip_pos = vec4<f32>(p, 0.0, 1.0);
    out.uv = vec2<f32>(p.x * 0.5 + 0.5, 0.5 - p.y * 0.5);
    return out;
}

fn sample_cover_with_edge_blur(uv: vec2<f32>, radius: f32) -> vec3<f32> {
    let clamped = clamp(uv, vec2<f32>(0.002), vec2<f32>(0.998));
    let center = textureSample(t_cover, s_cover, clamped).rgb;
    if (radius <= 0.0005) {
        // Subtle 4-tap unsharp clarity boost on the sharp hero side
        let d = 0.0014;
        let blur_n = (
            textureSample(t_cover, s_cover, clamp(clamped + vec2<f32>(d, 0.0), vec2<f32>(0.002), vec2<f32>(0.998))).rgb +
            textureSample(t_cover, s_cover, clamp(clamped - vec2<f32>(d, 0.0), vec2<f32>(0.002), vec2<f32>(0.998))).rgb +
            textureSample(t_cover, s_cover, clamp(clamped + vec2<f32>(0.0, d), vec2<f32>(0.002), vec2<f32>(0.998))).rgb +
            textureSample(t_cover, s_cover, clamp(clamped - vec2<f32>(0.0, d), vec2<f32>(0.002), vec2<f32>(0.998))).rgb
        ) * 0.25;
        return clamp(center + (center - blur_n) * 0.24, vec3<f32>(0.0), vec3<f32>(1.0));
    }

    // 13-tap 2D Gaussian-weighted blur for smooth right-side lyrics backdrop
    var acc = center * 0.16;
    let r1 = radius * 0.45;
    let r2 = radius;
    let d1 = r1 * 0.7071;
    let d2 = r2 * 0.7071;

    acc += textureSample(t_cover, s_cover, clamp(clamped + vec2<f32>(r1, 0.0), vec2<f32>(0.002), vec2<f32>(0.998))).rgb * 0.09;
    acc += textureSample(t_cover, s_cover, clamp(clamped - vec2<f32>(r1, 0.0), vec2<f32>(0.002), vec2<f32>(0.998))).rgb * 0.09;
    acc += textureSample(t_cover, s_cover, clamp(clamped + vec2<f32>(0.0, r1), vec2<f32>(0.002), vec2<f32>(0.998))).rgb * 0.09;
    acc += textureSample(t_cover, s_cover, clamp(clamped - vec2<f32>(0.0, r1), vec2<f32>(0.002), vec2<f32>(0.998))).rgb * 0.09;

    acc += textureSample(t_cover, s_cover, clamp(clamped + vec2<f32>(d1, d1), vec2<f32>(0.002), vec2<f32>(0.998))).rgb * 0.07;
    acc += textureSample(t_cover, s_cover, clamp(clamped + vec2<f32>(-d1, d1), vec2<f32>(0.002), vec2<f32>(0.998))).rgb * 0.07;
    acc += textureSample(t_cover, s_cover, clamp(clamped + vec2<f32>(d1, -d1), vec2<f32>(0.002), vec2<f32>(0.998))).rgb * 0.07;
    acc += textureSample(t_cover, s_cover, clamp(clamped + vec2<f32>(-d1, -d1), vec2<f32>(0.002), vec2<f32>(0.998))).rgb * 0.07;

    acc += textureSample(t_cover, s_cover, clamp(clamped + vec2<f32>(r2, 0.0), vec2<f32>(0.002), vec2<f32>(0.998))).rgb * 0.05;
    acc += textureSample(t_cover, s_cover, clamp(clamped - vec2<f32>(r2, 0.0), vec2<f32>(0.002), vec2<f32>(0.998))).rgb * 0.05;
    acc += textureSample(t_cover, s_cover, clamp(clamped + vec2<f32>(0.0, r2), vec2<f32>(0.002), vec2<f32>(0.998))).rgb * 0.05;
    acc += textureSample(t_cover, s_cover, clamp(clamped - vec2<f32>(0.0, r2), vec2<f32>(0.002), vec2<f32>(0.998))).rgb * 0.05;
    let _unused_d2 = d2;
    return clamp(acc, vec3<f32>(0.0), vec3<f32>(1.0));
}

fn bokeh_orb(uv: vec2<f32>, aspect: f32, center: vec2<f32>, radius: f32, feather: f32) -> f32 {
    let delta = vec2<f32>((uv.x - center.x) * aspect, uv.y - center.y);
    let dist = length(delta);
    let core = 1.0 - smoothstep(radius * (1.0 - feather), radius, dist);
    let rim = smoothstep(radius * 0.72, radius * 0.94, dist) * (1.0 - smoothstep(radius * 0.94, radius * 1.04, dist));
    return core * 0.65 + rim * 0.35;
}

@fragment
fn fs_main(in: VsOut) -> @location(0) vec4<f32> {
    let t = u.params.x;
    let px = u.params.y;
    let py = u.params.z;
    let aspect = max(u.params.w, 0.5);

    // 1. Aspect-preserving square cover fit on left hero stage + 2.5D radial parallax
    let cover_width_norm = clamp(1.0 / aspect, 0.42, 0.72);
    let hero_base = vec2<f32>(in.uv.x / cover_width_norm, in.uv.y);
    let centered = hero_base - vec2<f32>(0.5, 0.5);
    let radial = clamp(1.0 - length(centered) * 1.05, 0.0, 1.0);
    let breath = (0.5 - 0.5 * cos(t * 0.45)) * 0.012;
    let parallax = vec2<f32>(px, py) * (0.016 * radial) - centered * (breath * radial);

    // 2. Progressive optical edge blur across 0.44..0.96 for right-hand lyrics readability
    let right_blur_progress = smoothstep(0.42, 0.95, in.uv.x);
    let edge_radius = pow(right_blur_progress, 1.65) * 0.036;

    let hero_uv = clamp(hero_base + parallax, vec2<f32>(0.002), vec2<f32>(0.998));
    let sharp = sample_cover_with_edge_blur(hero_uv, edge_radius * 0.45);

    // Wide ambient cover sample for right-hand backdrop
    let bg_uv = clamp(vec2<f32>(in.uv.x * 0.65 + 0.18, in.uv.y * 0.92 + 0.04) + parallax * 0.35, vec2<f32>(0.002), vec2<f32>(0.998));
    let blurred_bg = sample_cover_with_edge_blur(bg_uv, 0.032 + edge_radius * 0.5);
    let palette_tint = u.primary_color.rgb * 0.55 + u.accent_color.rgb * 0.35;
    let ambient_bg = mix(blurred_bg * 0.42, palette_tint * 0.42, 0.38);

    // Smooth S-curve transition from left sharp cover to right atmospheric backdrop
    let feather = smoothstep(0.32, 0.78, in.uv.x);
    var col = mix(sharp, ambient_bg, feather);

    // Right-side lyrics contrast darkening gradient
    let right_darken = smoothstep(0.46, 0.96, in.uv.x) * 0.34;
    col *= (1.0 - right_darken);

    // 3. Procedural soft bokeh light orbs drifting gently in the lower-mid transition zone
    let warm_orb = mix(u.accent_color.rgb, vec3<f32>(1.0, 0.78, 0.55), 0.45);
    let cool_orb = mix(u.primary_color.rgb, vec3<f32>(0.62, 0.78, 1.0), 0.40);

    let b1 = bokeh_orb(in.uv, aspect, vec2<f32>(0.29 + sin(t * 0.22) * 0.025, 0.72 + cos(t * 0.18) * 0.02), 0.065, 0.45);
    let b2 = bokeh_orb(in.uv, aspect, vec2<f32>(0.36 + cos(t * 0.19) * 0.030, 0.64 + sin(t * 0.24) * 0.025), 0.052, 0.40);
    let b3 = bokeh_orb(in.uv, aspect, vec2<f32>(0.42 + sin(t * 0.17 + 1.2) * 0.025, 0.78 + cos(t * 0.21) * 0.02), 0.075, 0.50);
    let b4 = bokeh_orb(in.uv, aspect, vec2<f32>(0.33 + cos(t * 0.25 + 2.1) * 0.020, 0.84 + sin(t * 0.16) * 0.02), 0.045, 0.35);
    let b5 = bokeh_orb(in.uv, aspect, vec2<f32>(0.47 + sin(t * 0.14 + 3.0) * 0.020, 0.58 + cos(t * 0.20) * 0.02), 0.058, 0.48);

    col += warm_orb * (b1 * 0.16 + b3 * 0.12 + b4 * 0.10);
    col += cool_orb * (b2 * 0.15 + b5 * 0.11);

    return vec4<f32>(clamp(col, vec3<f32>(0.0), vec3<f32>(1.0)), 1.0);
}

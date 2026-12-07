struct AmbientUniforms {
    primary: vec4<f32>,
    secondary: vec4<f32>,
    accent: vec4<f32>,
    params: vec4<f32>, // x=time_secs, y=aspect
};

@group(0) @binding(0)
var<uniform> u: AmbientUniforms;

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

@fragment
fn fs_main(in: VsOut) -> @location(0) vec4<f32> {
    let t = u.params.x * 0.35;
    let p1 = vec2<f32>(0.24 + sin(t) * 0.04, 0.42 + cos(t * 0.8) * 0.04);
    let p2 = vec2<f32>(0.76 + cos(t * 0.7) * 0.05, 0.58 + sin(t * 0.6) * 0.05);

    let d1 = exp(-distance(in.uv, p1) * 2.15);
    let d2 = exp(-distance(in.uv, p2) * 1.95);

    let base = u.secondary.rgb * 0.42 + vec3<f32>(0.04, 0.05, 0.08);
    let glow1 = u.primary.rgb * (0.62 * d1);
    let glow2 = u.accent.rgb * (0.48 * d2);

    let col = clamp(base + glow1 + glow2, vec3<f32>(0.0), vec3<f32>(1.0));
    return vec4<f32>(col, 1.0);
}

struct CdDrawUniforms {
    mvp: mat4x4<f32>,
    model: mat4x4<f32>,
    camera_pos: vec4<f32>,
    // x = uTime, y = uBassPulse, z = cover_crossfade_alpha, w = exposure (1.25)
    anim_params: vec4<f32>,
    // album vibrant color (uAlbumTint & rim light color)
    album_tint_color: vec4<f32>,
    // album darkMuted color (spindle hub plastic tint)
    hub_plastic_color: vec4<f32>,
    // x = mat_kind, y = opacity, z = roughness, w = metalness
    material_params: vec4<f32>,
    // x = clearcoat, y = clearcoat_roughness, z = ior, w = transmission
    optical_params: vec4<f32>,
};

@group(0) @binding(0) var<uniform> u: CdDrawUniforms;
@group(0) @binding(1) var tex_sampler: sampler;
@group(0) @binding(2) var album_cover_tex: texture_2d<f32>;
@group(0) @binding(3) var back_inlay_tex: texture_2d<f32>;
@group(0) @binding(4) var radial_rainbow_tex: texture_2d<f32>;
@group(0) @binding(5) var laser_engraving_tex: texture_2d<f32>;
@group(0) @binding(6) var contact_shadow_tex: texture_2d<f32>;

struct VertexInput {
    @location(0) position: vec3<f32>,
    @location(1) normal: vec3<f32>,
    @location(2) uv: vec2<f32>,
};

struct VertexOutput {
    @builtin(position) clip_pos: vec4<f32>,
    @location(0) world_pos: vec3<f32>,
    @location(1) world_normal: vec3<f32>,
    @location(2) uv: vec2<f32>,
    @location(3) local_pos: vec3<f32>,
};

@vertex
fn vs_main(in: VertexInput) -> VertexOutput {
    var out: VertexOutput;
    let world_p = u.model * vec4<f32>(in.position, 1.0);
    out.clip_pos = u.mvp * vec4<f32>(in.position, 1.0);
    out.world_pos = world_p.xyz;
    out.world_normal = normalize((u.model * vec4<f32>(in.normal, 0.0)).xyz);
    out.uv = in.uv;
    out.local_pos = in.position;
    return out;
}

const PI: f32 = 3.14159265359;

fn d_ggx(n_dot_h: f32, roughness: f32) -> f32 {
    let a = roughness * roughness;
    let a2 = a * a;
    let denom = (n_dot_h * n_dot_h) * (a2 - 1.0) + 1.0;
    return a2 / max(PI * denom * denom, 1e-6);
}

fn f_schlick(cos_theta: f32, f0: vec3<f32>) -> vec3<f32> {
    return f0 + (vec3<f32>(1.0) - f0) * pow(clamp(1.0 - cos_theta, 0.0, 1.0), 5.0);
}

fn aces_filmic(x_in: vec3<f32>) -> vec3<f32> {
    let x = x_in * u.anim_params.w;
    let a = 2.51;
    let b = 0.03;
    let c = 2.43;
    let d = 0.59;
    let e = 0.14;
    return clamp((x * (a * x + b)) / (x * (c * x + d) + e), vec3<f32>(0.0), vec3<f32>(1.0));
}

fn sample_studio_env(r: vec3<f32>, roughness: f32) -> vec3<f32> {
    let top_softbox = smoothstep(0.32, 0.92, r.y) * (1.28 - roughness * 0.58);
    let side_strip = smoothstep(0.52, 0.94, abs(r.x)) * smoothstep(-0.2, 0.65, r.z) * 0.68;
    let horizon = exp(-abs(r.y) * 3.5) * 0.30;
    let base_env = vec3<f32>(0.12, 0.14, 0.19) + vec3<f32>(0.96, 0.98, 1.0) * (top_softbox + side_strip + horizon);
    return base_env + u.album_tint_color.rgb * smoothstep(0.2, 0.9, -r.x) * 0.26;
}

@fragment
fn fs_main(in: VertexOutput) -> @location(0) vec4<f32> {
    let mat_kind = i32(u.material_params.x + 0.5);
    let base_opacity = u.material_params.y;
    let roughness = clamp(u.material_params.z, 0.04, 1.0);
    let metalness = clamp(u.material_params.w, 0.0, 1.0);
    let clearcoat = u.optical_params.x;
    let clearcoat_roughness = clamp(u.optical_params.y, 0.03, 1.0);
    let ior = u.optical_params.z;

    let v = normalize(u.camera_pos.xyz - in.world_pos);
    var n = normalize(in.world_normal);
    if (dot(n, v) < 0.0) {
        n = -n;
    }
    let n_dot_v = max(dot(n, v), 0.001);
    let r_vec = reflect(-v, n);

    // Pre-sample all textures at uniform control flow to satisfy WGSL derivative uniformity rules
    let u_time = u.anim_params.x;
    let u_bass_pulse = u.anim_params.y;
    let centered_uv = in.uv - vec2<f32>(0.5, 0.5);
    let pulsed_uv = vec2<f32>(0.5, 0.5) + centered_uv * (1.0 - u_bass_pulse * 0.04);

    let cov_sample = textureSample(album_cover_tex, tex_sampler, in.uv);
    let inlay_sample = textureSample(back_inlay_tex, tex_sampler, in.uv);
    let rainbow_sample = textureSample(radial_rainbow_tex, tex_sampler, pulsed_uv);
    let engraving_sample = textureSample(laser_engraving_tex, tex_sampler, in.uv);
    let shadow_sample = textureSample(contact_shadow_tex, tex_sampler, in.uv);

    // =========================================================================
    // Material 10: Backside Holographic Rainbow Diffraction Grating (CDDiffractionShader)
    // =========================================================================
    if (mat_kind == 10) {
        let fresnel = pow(1.0 - abs(dot(n, v)), 2.2);
        let radial_dist = length(in.local_pos.xy);
        let micro_grooves = 0.92 + 0.08 * sin(radial_dist * 260.0);
        let bass_ripple = sin(radial_dist * 35.0 - u_time * 8.0) * u_bass_pulse * 0.08;

        let angle_shift = dot(v.xy, normalize(in.local_pos.xy + vec2<f32>(0.0001, 0.0001)));
        let sheen = smoothstep(0.15, 0.95, abs(angle_shift) + fresnel * 0.45 + u_bass_pulse * 0.25);

        let silver_base = vec3<f32>(0.84, 0.87, 0.91);
        var rainbow_accent = mix(silver_base, rainbow_sample.rgb, 0.24 + 0.14 * sheen + u_bass_pulse * 0.18);
        rainbow_accent = mix(rainbow_accent, u.album_tint_color.rgb, 0.12 + u_bass_pulse * 0.16);

        var final_color = mix(silver_base, rainbow_accent, 0.85) * (micro_grooves + bass_ripple);
        final_color += vec3<f32>(0.22, 0.24, 0.28) * fresnel;
        final_color += u.album_tint_color.rgb * (fresnel * u_bass_pulse * 0.35);

        return vec4<f32>(aces_filmic(final_color), 0.98);
    }

    // =========================================================================
    // Material 11: Soft 7-Stop Radial Gaussian Contact Shadow
    // =========================================================================
    if (mat_kind == 11) {
        return vec4<f32>(shadow_sample.rgb, shadow_sample.a * base_opacity);
    }

    // =========================================================================
    // Material 8: Hub Laser Engraving Ring
    // =========================================================================
    if (mat_kind == 8) {
        return vec4<f32>(engraving_sample.rgb * 1.15, engraving_sample.a * 0.90);
    }

    // =========================================================================
    // Materials 0..9: Physical PBR + Dual-Lobe Clearcoat + Real IOR Acrylic
    // =========================================================================
    var albedo = vec3<f32>(0.85, 0.88, 0.92);
    var alpha = base_opacity;

    if (mat_kind == 0) {
        // 0: Completely opaque frosted gray-white tray & side walls
        albedo = mix(vec3<f32>(0.76, 0.78, 0.82), vec3<f32>(0.86, 0.88, 0.91), 1.0 - n_dot_v);
        alpha = 1.0;
    } else if (mat_kind == 1) {
        // 1: Back Printed Inlay Card
        albedo = inlay_sample.rgb;
        alpha = 1.0;
    } else if (mat_kind == 2) {
        // 2: Spindle Hub Tooth Ring (album darkMuted tint)
        albedo = u.hub_plastic_color.rgb;
    } else if (mat_kind == 3 || mat_kind == 6) {
        // 3: Chrome Bearing Pin (#d8e0ea) / 6: Titanium-Silver Disc Substrate & Outer Wall (#9099a6)
        albedo = select(vec3<f32>(0.565, 0.600, 0.651), vec3<f32>(0.847, 0.878, 0.918), mat_kind == 3);
    } else if (mat_kind == 4 || mat_kind == 7) {
        // 4: Clear PMMA Acrylic Lid / 7: Clear Polycarbonate Hub & Outer Rim
        albedo = vec3<f32>(0.97, 0.985, 1.0);
    } else if (mat_kind == 5 || mat_kind == 9) {
        // 5: Glossy Coated Booklet / 9: Disc Radial-UV Album Cover Label
        albedo = cov_sample.rgb * u.anim_params.z + vec3<f32>(0.14, 0.16, 0.22) * (1.0 - u.anim_params.z);
        if (mat_kind == 9) {
            let r_len = length(in.local_pos.xy);
            albedo *= 0.97 + 0.03 * sin(r_len * 180.0);
        }
    }

    let ior_f0 = pow((ior - 1.0) / max(ior + 1.0, 1.0), 2.0);
    let f0 = mix(vec3<f32>(ior_f0), albedo, metalness);
    let fresnel_term = f_schlick(n_dot_v, f0);

    // 3-Point Studio Lighting (Key Light + Album-Synced Rim Light + Warm Bottom Fill)
    let lights_pos = array<vec3<f32>, 3>(
        vec3<f32>(5.0, 8.0, 6.0),
        vec3<f32>(-6.0, 4.0, -4.0),
        vec3<f32>(0.0, -5.0, 3.0)
    );
    let lights_col = array<vec3<f32>, 3>(
        vec3<f32>(1.0, 0.98, 0.96) * 2.15,
        u.album_tint_color.rgb * 1.45,
        vec3<f32>(1.0, 0.92, 0.85) * 0.62
    );

    var direct_lighting = vec3<f32>(0.0);
    var clearcoat_spec = vec3<f32>(0.0);

    for (var i = 0; i < 3; i = i + 1) {
        let l = normalize(lights_pos[i] - in.world_pos);
        let h = normalize(v + l);
        let n_dot_l = max(dot(n, l), 0.0);
        let n_dot_h = max(dot(n, h), 0.0);
        let v_dot_h = max(dot(v, h), 0.0);

        if (n_dot_l > 0.0) {
            let d = d_ggx(n_dot_h, roughness);
            let f = f_schlick(v_dot_h, f0);
            let spec = (d * f) * 0.24;
            let k_d = (vec3<f32>(1.0) - f) * (1.0 - metalness);
            let diff = k_d * albedo / PI;
            direct_lighting += (diff + spec) * lights_col[i] * n_dot_l;

            if (clearcoat > 0.01) {
                let d_cc = d_ggx(n_dot_h, clearcoat_roughness);
                let f_cc = f_schlick(v_dot_h, vec3<f32>(0.04)).r;
                clearcoat_spec += vec3<f32>(d_cc * f_cc * clearcoat * 0.22) * lights_col[i] * n_dot_l;
            }
        }
    }

    let env_refl = sample_studio_env(r_vec, roughness) * fresnel_term * (0.45 + 0.55 * (1.0 - roughness));
    let cc_env_refl = sample_studio_env(r_vec, clearcoat_roughness) * f_schlick(n_dot_v, vec3<f32>(0.04)) * clearcoat * 0.35;
    let ambient = albedo * (1.0 - metalness) * 0.22;

    var color = ambient + direct_lighting + env_refl + clearcoat_spec + cc_env_refl;

    // Clear PMMA Acrylic Front Lid (mat_kind == 4): 20% transparent inner/acrylic lid with crisp Fresnel glass edges
    if (mat_kind == 4) {
        let edge_fresnel = pow(1.0 - n_dot_v, 3.0);
        let spec_luma = dot(clearcoat_spec + cc_env_refl + env_refl, vec3<f32>(0.299, 0.587, 0.114));
        alpha = clamp(0.18 + edge_fresnel * 0.24 + spec_luma * 0.18, 0.18, 0.48);
        color = vec3<f32>(0.95, 0.97, 1.0) * (0.20 + edge_fresnel * 0.48) + clearcoat_spec * 1.25 + cc_env_refl * 1.15;
    }

    return vec4<f32>(aces_filmic(color), alpha);
}

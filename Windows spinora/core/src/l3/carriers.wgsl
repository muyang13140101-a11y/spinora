struct CarrierUniforms {
    mvp: mat4x4<f32>,
    model: mat4x4<f32>,
    camera_pos: vec4<f32>,
    light_dir: vec4<f32>,
    tint_color: vec4<f32>,
    // material_params: x=roughness, y=metallic, z=iridescent_amount, w=ior_glass_alpha
    material_params: vec4<f32>,
    // flags: x=use_artwork_tex (0 or 1), y=time_secs, z=groove_rings,
    //        w=detail_mode:
    //          0=none, 1=wood, 2=brass_petal, 3=felt, 4=strobe_platter,
    //          5=lp_vinyl, 6=emissive_led, 7=brushed_alloy, 8=open_reel_metal,
    //          9=magnetic_tape, 10=cyber_crystal_shell, 11=matte_microrib,
    //          12=hd_masked_center_crop_cover
    flags: vec4<f32>,
};

@group(0) @binding(0)
var<uniform> u: CarrierUniforms;

@group(0) @binding(1)
var t_artwork: texture_2d<f32>;

@group(0) @binding(2)
var s_artwork: sampler;

struct VsIn {
    @location(0) pos: vec3<f32>,
    @location(1) normal: vec3<f32>,
    @location(2) uv: vec2<f32>,
};

struct VsOut {
    @builtin(position) clip_pos: vec4<f32>,
    @location(0) world_pos: vec3<f32>,
    @location(1) world_normal: vec3<f32>,
    @location(2) uv: vec2<f32>,
    @location(3) local_pos: vec3<f32>,
};

@vertex
fn vs_main(in: VsIn) -> VsOut {
    var out: VsOut;
    let wp = u.model * vec4<f32>(in.pos, 1.0);
    out.world_pos = wp.xyz;
    out.clip_pos = u.mvp * vec4<f32>(in.pos, 1.0);
    out.world_normal = normalize((u.model * vec4<f32>(in.normal, 0.0)).xyz);
    out.uv = in.uv;
    out.local_pos = in.pos;
    return out;
}

fn spectral_rainbow(phase: f32) -> vec3<f32> {
    let r = 0.5 + 0.5 * cos(6.28318 * (phase + 0.00));
    let g = 0.5 + 0.5 * cos(6.28318 * (phase + 0.33));
    let b = 0.5 + 0.5 * cos(6.28318 * (phase + 0.67));
    return vec3<f32>(r, g, b);
}

@fragment
fn fs_main(in: VsOut) -> @location(0) vec4<f32> {
    var n = normalize(in.world_normal);
    let v = normalize(u.camera_pos.xyz - in.world_pos);
    // Ensure two-sided transparent acrylic/polycarbonate meshes illuminate properly on inner faces
    if (u.material_params.w < 0.99 && dot(n, v) < 0.0) {
        n = -n;
    }

    let l1 = normalize(u.light_dir.xyz);
    let l2 = normalize(vec3<f32>(-0.62, 0.45, 0.48));
    let l3 = normalize(vec3<f32>(0.15, 0.90, -0.65));

    let h1 = normalize(l1 + v);
    let h2 = normalize(l2 + v);
    let h3 = normalize(l3 + v);

    let ndotl1 = max(dot(n, l1), 0.0);
    let ndotl2 = max(dot(n, l2), 0.0);
    let ndotl3 = max(dot(n, l3), 0.0);
    let ndotv = max(dot(n, v), 0.001);
    let ndoth1 = max(dot(n, h1), 0.0);
    let ndoth2 = max(dot(n, h2), 0.0);
    let ndoth3 = max(dot(n, h3), 0.0);

    var roughness = clamp(u.material_params.x, 0.04, 1.0);
    var metallic = clamp(u.material_params.y, 0.0, 1.0);
    let irid = u.material_params.z;
    let glass_alpha = u.material_params.w;
    let detail_mode = u.flags.w;

    var albedo = u.tint_color.rgb;
    if (detail_mode >= 11.5 && detail_mode < 12.5) {
        // Mode 12: Zero-Resample Ultra-HD SDF-Masked Center-Cropped Rectangular Album Cover!
        // `in.uv` spans [0..1, 0..1] across the 90.0 x 46.0 mm wide back window (aspect H/W = 46/90 = 0.511111).
        let aspect_hw = 46.0 / 90.0;

        // 1. Exact Vertical-Center UV Crop directly on the native HD 1:1 `t_artwork` texture (ZERO downscaling!)
        // Kept strictly in 100% uniform control flow for full DX12/Vulkan WGSL compliance.
        let crop_uv = vec2<f32>(in.uv.x, 0.5 + (in.uv.y - 0.5) * aspect_hw);
        let dims = vec2<f32>(textureDimensions(t_artwork));
        let texel = 1.0 / max(dims, vec2<f32>(512.0));
        let c_mid = textureSample(t_artwork, s_artwork, crop_uv).rgb;
        let c_n = textureSample(t_artwork, s_artwork, crop_uv + vec2<f32>(0.0, -texel.y * 0.75)).rgb;
        let c_s = textureSample(t_artwork, s_artwork, crop_uv + vec2<f32>(0.0, texel.y * 0.75)).rgb;
        let c_e = textureSample(t_artwork, s_artwork, crop_uv + vec2<f32>(texel.x * 0.75, 0.0)).rgb;
        let c_w = textureSample(t_artwork, s_artwork, crop_uv + vec2<f32>(-texel.x * 0.75, 0.0)).rgb;
        let blur_avg = (c_n + c_s + c_e + c_w) * 0.25;
        // Crisp optical micro-contrast unsharp preservation so cropped details stay razor-sharp!
        let sharp_art = clamp(c_mid + (c_mid - blur_avg) * 0.36, vec3<f32>(0.0), vec3<f32>(1.0));

        // 2. Anti-aliased Signed Distance Field (SDF) Rounded-Rectangle Mask (`r_corner = 1.8 mm`)
        let half_box = vec2<f32>(0.5, 0.5 * aspect_hw);
        let p_box = (in.uv - vec2<f32>(0.5, 0.5)) * vec2<f32>(1.0, aspect_hw);
        let corner_r = 1.8 / 90.0;
        let q = abs(p_box) - (half_box - vec2<f32>(corner_r));
        let sdf = length(max(q, vec2<f32>(0.0))) + min(max(q.x, q.y), 0.0) - corner_r;
        let aa = max(fwidth(sdf), 0.0008);
        let edge_mask = 1.0 - smoothstep(-aa, aa, sdf);

        // Subtle glass clear-coat reflection + hairline inner bevel highlight along SDF mask border
        let inner_rim = (1.0 - smoothstep(0.0, aa * 2.4, abs(sdf + aa * 1.2))) * 0.14;
        let clearcoat_spec = pow(ndoth1, 140.0) * 0.18 + pow(ndoth2, 90.0) * 0.08;
        let final_rgb = sharp_art * (0.95 + 0.09 * ndotl1) + vec3<f32>(inner_rim + clearcoat_spec);
        return vec4<f32>(final_rgb, edge_mask);
    } else if (u.flags.x > 0.5) {
        // Also apply subtle 5-tap clarity preservation on Front 1:1 Square Cover!
        let dims = vec2<f32>(textureDimensions(t_artwork));
        let texel = 1.0 / max(dims, vec2<f32>(512.0));
        let c_mid = textureSample(t_artwork, s_artwork, in.uv).rgb;
        let c_x = (textureSample(t_artwork, s_artwork, in.uv + vec2<f32>(texel.x * 0.7, 0.0)).rgb
                 + textureSample(t_artwork, s_artwork, in.uv - vec2<f32>(texel.x * 0.7, 0.0)).rgb
                 + textureSample(t_artwork, s_artwork, in.uv + vec2<f32>(0.0, texel.y * 0.7)).rgb
                 + textureSample(t_artwork, s_artwork, in.uv - vec2<f32>(0.0, texel.y * 0.7)).rgb) * 0.25;
        albedo = clamp(c_mid + (c_mid - c_x) * 0.28, vec3<f32>(0.0), vec3<f32>(1.0)) * u.tint_color.rgb;
    }

    // Emissive LED / Neon Light Bar / Strobe fast path (Mode 6)
    if (detail_mode >= 5.5 && detail_mode < 6.5) {
        let core_glow = pow(ndotv, 1.25);
        let lens_spec = pow(ndoth1, 95.0) * 0.55;
        let lit = albedo * (1.28 + 0.78 * core_glow) + vec3<f32>(1.0) * lens_spec;
        return vec4<f32>(lit, u.tint_color.a);
    }

    var extra_glow = vec3<f32>(0.0);
    var groove_spec = 1.0;

    // Procedural material micro-structures
    if (detail_mode > 0.5 && detail_mode < 1.5) {
        // Mode 1: Satin Mahogany / Walnut Wood Grain
        let p = in.local_pos * 14.0;
        let ring_dist = length(vec2<f32>(p.x * 0.85 + sin(p.z * 0.7) * 0.35, p.y * 1.35));
        let grain = sin(ring_dist * 6.5 + sin(p.z * 3.2) * 1.4) * 0.5 + 0.5;
        let fine = sin((p.x + p.z) * 28.0) * 0.5 + 0.5;
        let wood_mod = mix(0.76, 1.16, grain * 0.82 + fine * 0.18);
        albedo = albedo * wood_mod;
        roughness = clamp(roughness + (1.0 - grain) * 0.10, 0.12, 0.85);
    } else if (detail_mode >= 1.5 && detail_mode < 2.5) {
        // Mode 2: Spun / Fluted Antique Brass Sheen
        let brush = sin(in.uv.y * 190.0) * 0.035 + sin(in.uv.x * 62.8318) * 0.045;
        albedo = clamp(albedo * (1.0 + brush), vec3<f32>(0.0), vec3<f32>(1.3));
    } else if (detail_mode >= 2.5 && detail_mode < 3.5) {
        // Mode 3: Velvet Baize Turntable / Pressure-Pad Felt
        let nap = pow(1.0 - ndotv, 2.2) * 0.22;
        albedo = albedo + vec3<f32>(0.05, 0.08, 0.06) * nap;
    } else if (detail_mode >= 3.5 && detail_mode < 4.5) {
        // Mode 4: Technics SL-1200 Die-Cast Platter Bevel + 4-Row Machined Strobe Dots
        let v_band = in.uv.y;
        if (v_band >= 0.20 && v_band <= 0.80) {
            let t_row = (v_band - 0.20) / 0.60;
            let row0_y = 1.0 - smoothstep(0.055, 0.085, abs(t_row - 0.15));
            let row1_y = 1.0 - smoothstep(0.085, 0.115, abs(t_row - 0.39));
            let row2_y = 1.0 - smoothstep(0.055, 0.085, abs(t_row - 0.65));
            let row3_y = 1.0 - smoothstep(0.052, 0.082, abs(t_row - 0.86));

            let c0 = smoothstep(0.08, 0.32, cos(in.uv.x * 6.283185 * 136.0));
            let c1 = smoothstep(0.02, 0.26, cos(in.uv.x * 6.283185 * 150.0));
            let c2 = smoothstep(0.08, 0.32, cos(in.uv.x * 6.283185 * 165.0));
            let c3 = smoothstep(0.10, 0.34, cos(in.uv.x * 6.283185 * 182.0));

            let dot_mask = clamp(row0_y * c0 + row1_y * c1 + row2_y * c2 + row3_y * c3, 0.0, 1.0);
            albedo = mix(vec3<f32>(0.055, 0.060, 0.070), vec3<f32>(0.93, 0.95, 0.98), dot_mask);
            metallic = mix(0.45, 0.96, dot_mask);
            roughness = mix(0.38, 0.11, dot_mask);

            let strobe_zone = clamp((-in.world_pos.x * 0.7 + in.world_pos.z * 0.7) * 0.85, 0.0, 1.0);
            extra_glow = vec3<f32>(0.95, 0.16, 0.05) * dot_mask * pow(strobe_zone, 3.0) * 0.38;
        } else {
            let lathe = sin(v_band * 260.0) * 0.03;
            albedo = clamp(albedo * (1.02 + lathe), vec3<f32>(0.0), vec3<f32>(1.2));
            metallic = 0.96;
            roughness = 0.10;
        }
    } else if (detail_mode >= 6.5 && detail_mode < 7.5) {
        // Mode 7: Satin Brushed Anodized Die-Cast Alloy Frame / Bridge
        let brush_fine = sin(in.local_pos.y * 380.0 + in.local_pos.z * 260.0) * 0.022
                       + sin(in.local_pos.x * 120.0) * 0.010;
        albedo = clamp(albedo * (1.0 + brush_fine), vec3<f32>(0.0), vec3<f32>(1.2));
    } else if (detail_mode >= 7.5 && detail_mode < 8.5) {
        // Mode 8: TEAC / TDK Miniature Open-Reel Radially-Brushed Metallic Flange
        let p2 = in.local_pos.xy;
        let rad = length(p2);
        let ang = atan2(p2.y, p2.x);
        let concentric_turn = sin(rad * 640.0) * 0.035;
        let aniso_fan = pow(abs(sin(ang * 2.0 + 0.45)), 3.0);
        albedo = clamp(albedo * (0.98 + concentric_turn), vec3<f32>(0.0), vec3<f32>(1.25));
        groove_spec = 0.68 + 1.20 * aniso_fan;
    } else if (detail_mode >= 8.5 && detail_mode < 9.5) {
        // Mode 9: Ferric-Cobalt / Type-IV Metal Magnetic Tape Pack & Exact 1:1 Zero-Slip Linear Ribbon Travel
        let scroll = u.flags.y; // exact linear displacement in 20.0 mm UV units!
        let d_uv = in.uv.x - scroll;
        let longitudinal = sin(d_uv * 6.283185 * 2.0) * 0.042
                         + sin(d_uv * 6.283185 * 5.0) * 0.024;
        let pack_wind = sin(in.uv.y * 340.0) * 0.032;
        albedo = clamp(albedo * (1.0 + longitudinal + pack_wind), vec3<f32>(0.01), vec3<f32>(0.48));
        groove_spec = 0.88 + 0.48 * (0.5 + 0.5 * sin(d_uv * 6.283185));
    } else if (detail_mode >= 10.5 && detail_mode < 11.5) {
        // Mode 11: Industrial Micro-Ribbed Matte Studio Cassette Polymer (Image 2 texture!)
        let rib = sin(in.local_pos.y * 780.0) * 0.5 + 0.5;
        let grain = sin(in.local_pos.x * 520.0) * sin(in.local_pos.y * 520.0) * 0.025;
        albedo = albedo * mix(0.86, 1.12, rib) + vec3<f32>(grain);
        roughness = clamp(roughness + (1.0 - rib) * 0.08, 0.14, 0.82);
    }

    // Vinyl / 78-RPM Shellac concentric groove micro-specular modulation
    if (detail_mode >= 4.5 && detail_mode < 5.5) {
        let centered = in.uv - vec2<f32>(0.5, 0.5);
        let rad = length(centered) * 2.0;
        let angle = atan2(centered.y, centered.x);

        let g1 = 1.0 - smoothstep(0.004, 0.011, abs(rad - 0.855));
        let g2 = 1.0 - smoothstep(0.004, 0.011, abs(rad - 0.720));
        let g3 = 1.0 - smoothstep(0.004, 0.011, abs(rad - 0.585));
        let g4 = 1.0 - smoothstep(0.004, 0.011, abs(rad - 0.465));
        let gap_mask = clamp(g1 + g2 + g3 + g4, 0.0, 1.0);

        let in_program = smoothstep(0.380, 0.398, rad) * (1.0 - smoothstep(0.965, 0.980, rad));
        let fine_grooves = sin(rad * 460.0) * 0.5 + 0.5;
        let prog_variation = 0.84 + 0.16 * sin(rad * 44.0 + 1.2);
        let active_groove = in_program * (1.0 - gap_mask * 0.88);

        let world_ang = atan2(in.world_pos.z, in.world_pos.x + 0.18);
        let bowtie1 = pow(abs(sin(world_ang - 0.52)), 7.0);
        let bowtie2 = pow(abs(sin(world_ang + 0.95)), 9.0) * 0.55;
        let shimmer = 0.92 + 0.08 * sin(angle * 3.0);

        albedo = mix(vec3<f32>(0.018, 0.019, 0.023), vec3<f32>(0.036, 0.038, 0.045) * prog_variation, active_groove);
        roughness = mix(0.08, 0.23, active_groove * (0.55 + 0.45 * fine_grooves));
        groove_spec = mix(1.15, (0.52 + 0.58 * fine_grooves) + (bowtie1 * 1.65 + bowtie2 * 1.15) * shimmer, active_groove);
    } else if (u.flags.z > 0.5) {
        let centered = in.uv - vec2<f32>(0.5, 0.5);
        let rad = length(centered) * 2.0;
        let angle = atan2(centered.y, centered.x);
        let rings = sin(rad * 185.0) * 0.5 + 0.5;
        let aniso = pow(abs(sin(angle * 2.0 + u.flags.y * 0.35)), 2.8);
        groove_spec = 0.68 + 0.32 * rings + 0.55 * aniso;
    }

    let f0 = mix(vec3<f32>(0.04), albedo, metallic);
    let fresnel = f0 + (vec3<f32>(1.0) - f0) * pow(1.0 - ndotv, 5.0);
    let shininess = mix(220.0, 10.0, roughness);
    let spec_norm = 0.42 + 0.78 * (1.0 - roughness);
    let spec1 = pow(ndoth1, shininess) * spec_norm * groove_spec;
    let spec2 = pow(ndoth2, shininess * 0.75) * spec_norm * 0.48 * groove_spec;
    let spec3 = pow(ndoth3, shininess * 0.65) * spec_norm * 0.36;

    // Studio sky/horizon/ground reflection
    let r_dir = reflect(-v, n);
    let sky_t = clamp(r_dir.y * 0.5 + 0.5, 0.0, 1.0);
    let horizon = exp(-abs(r_dir.y) * 5.5);
    let studio_env = mix(vec3<f32>(0.14, 0.11, 0.09), vec3<f32>(1.02, 0.96, 0.88), sky_t)
                   + vec3<f32>(0.42, 0.35, 0.26) * horizon;
    let env_weight = mix(0.06, 0.68, metallic) * (1.0 - roughness * 0.62);

    let diffuse_light = 0.26 + 0.68 * ndotl1 + 0.28 * ndotl2 + 0.16 * ndotl3;
    let diffuse = albedo * diffuse_light * (1.0 - metallic * 0.82);
    let specular = fresnel * (spec1 + spec2 * vec3<f32>(0.92, 0.95, 1.0) + spec3 * vec3<f32>(1.0, 0.92, 0.80));
    var color = diffuse + studio_env * f0 * env_weight + specular + extra_glow;

    // Holographic CD diffraction grating
    if (irid > 0.01) {
        let centered = in.uv - vec2<f32>(0.5, 0.5);
        let angle = atan2(centered.y, centered.x);
        let rad = length(centered);
        let rainbow = spectral_rainbow(angle * 0.6366 + rad * 2.4 + ndotv * 0.9);
        color = mix(color, color * 0.6 + rainbow * (0.45 + 0.55 * spec1), irid);
    }

    // Mode 10: Luminous Colored Cyber-Crystal Polycarbonate (Image 1 Candy-Amber / Dynamic Cover Crystal!)
    if (detail_mode >= 9.5 && detail_mode < 10.5 && glass_alpha < 0.99) {
        let rim = pow(1.0 - ndotv, 2.5);
        // Beer-Lambert jewel saturation + fluorescent edge-piping glow!
        let crystal_body = albedo * (0.72 + 0.58 * diffuse_light);
        let edge_pipe = (albedo * 1.35 + vec3<f32>(0.32)) * rim * 0.65;
        let crisp_spec = vec3<f32>(1.0) * (spec1 * 0.78 + spec2 * 0.32);
        let out_a = clamp(glass_alpha + rim * 0.40 + spec1 * 0.32, 0.22, 0.90);
        return vec4<f32>(crystal_body + edge_pipe + crisp_spec, out_a);
    }

    // Clear / smoked acrylic Fresnel edge reflection
    if (glass_alpha < 0.99) {
        let edge_fresnel = 0.03 + 0.97 * pow(1.0 - ndotv, 3.8);
        let env_tint = studio_env * edge_fresnel * 0.24;
        let final_a = clamp(glass_alpha + edge_fresnel * 0.44 + spec1 * 0.34, 0.06, 0.82);
        return vec4<f32>(color * 0.62 + env_tint + vec3<f32>(1.0) * (spec1 * 0.58 + spec2 * 0.26), final_a);
    }

    return vec4<f32>(color, u.tint_color.a);
}

use super::geometry::{MeshData, MeshVertex};
use glam::{Mat3, Mat4, Vec2, Vec3};
use std::f32::consts::{FRAC_PI_2, PI, TAU};

/// Exact 1:1 physical metric scale: 1.00 scene unit = 250 mm (1 mm = 0.004 scene units).
/// Every coordinate below is authored directly in real-world millimeters matching
/// the Technics SL-1200 MK2 / Reference Direct-Drive Turntable (453 x 360 mm) and RIAA 12" LP standard.
const MM: f32 = 0.004;

/// Platter spindle center: (-44 mm, 0 mm, +4 mm) on the 453 x 360 mm deck.
pub const VINYL_PLATTER_CENTER: Vec3 = Vec3::new(-44.0 * MM, 0.0 * MM, 4.0 * MM);

/// Gimbal orthogonal bearing intersection: (+148 mm, +34 mm, -94 mm).
/// Pivot-to-spindle distance = sqrt(192^2 + (-98)^2) = 215.56 mm (Technics spec: 215.0 mm).
pub const VINYL_TONEARM_PIVOT: Vec3 = Vec3::new(148.0 * MM, 34.0 * MM, -94.0 * MM);

/// Rear spring-hinge axis for the molded PMMA acrylic dust cover: (0 mm, +4 mm, -177 mm).
pub const VINYL_DUST_COVER_HINGE: Vec3 = Vec3::new(0.0 * MM, 4.0 * MM, -177.0 * MM);

/// Complete 1:1 anatomical sub-assemblies of an iconic Hi-Fi Direct-Drive Vinyl Turntable.
pub struct VinylTurntableMeshes {
    /// Die-cast brushed aluminum upper cabinet deck (453 x 360 mm)
    pub plinth_deck: MeshData,
    /// Heavy TNRC matte acoustic rubber base, 4 ribbed isolation feet, recessed wells & black trim
    pub chassis_dark: MeshData,
    /// Machined satin silver aluminum controls (START/STOP, 33/45 buttons, strobe tower, 45-RPM adapter, foot collars, base rings, hinge receivers)
    pub metal_silver: MeshData,
    /// Mirror-polished chrome static parts (spindle, VTA pillar, cueing lever, anti-skate shaft)
    pub metal_chrome: MeshData,
    /// Gold-plated rear RCA phono terminals, GND binding post & brass accents
    pub brass_gold: MeshData,
    /// Emissive neon red indicators (stroboscope prism window, 33 RPM LED, RCA R ring)
    pub emissive_red: MeshData,
    /// Emissive emerald green Quartz Lock 0% pitch LED
    pub emissive_green: MeshData,
    /// Emissive warm quartz stylus target illuminator lens
    pub emissive_warm: MeshData,

    /// Spinning die-cast aluminum platter (Ø 332 mm) with 4-row stroboscope bevel & diamond-cut rims
    pub platter_strobe: MeshData,
    /// Spinning heavy ribbed black rubber platter mat (Ø 295 mm)
    pub rubber_mat: MeshData,
    /// Spinning RIAA 12-inch (Ø 302 mm) contoured LP vinyl record with multi-track micro-grooves
    pub lp_disc: MeshData,
    /// Spinning RIAA Ø 100 mm center record label mapped to live album cover artwork
    pub lp_label: MeshData,

    /// Pivoting polished-chrome S-shaped tubular tonearm (230 mm effective length), gimbal pivot screws, SME collar & finger lift
    pub tonearm_chrome: MeshData,
    /// Pivoting satin-black/gunmetal gimbal C-frame, graduated counterweight ring & skeletonized SME headshell
    pub tonearm_dark: MeshData,
    /// Pivoting audiophile moving-magnet cartridge body (iconic crimson/ruby housing) + aluminum cantilever & diamond stylus
    pub tonearm_cartridge: MeshData,

    /// Hinged 5-sided clear/smoked PMMA acrylic dust cover with raised tonearm gimbal dome
    pub dust_cover_acrylic: MeshData,
    /// Hinged dust cover rear metallic hinge inserts & front rubber bumper nibs
    pub dust_cover_hardware: MeshData,
}

fn empty_mesh() -> MeshData {
    MeshData {
        vertices: Vec::new(),
        indices: Vec::new(),
    }
}

fn append_mesh(dst: &mut MeshData, src: &MeshData, xf: Mat4) {
    let base = dst.vertices.len() as u16;
    let n_mat = Mat3::from_mat4(xf).inverse().transpose();
    let flip_winding = xf.determinant() < 0.0;

    for v in &src.vertices {
        let p = xf.transform_point3(Vec3::from_array(v.pos));
        let n = (n_mat * Vec3::from_array(v.normal)).normalize_or_zero();
        dst.vertices.push(MeshVertex {
            pos: p.to_array(),
            normal: n.to_array(),
            uv: v.uv,
        });
    }
    for tri in src.indices.chunks_exact(3) {
        let i0 = base + tri[0];
        let i1 = base + tri[1];
        let i2 = base + tri[2];
        if flip_winding {
            dst.indices.extend_from_slice(&[i0, i2, i1]);
        } else {
            dst.indices.extend_from_slice(&[i0, i1, i2]);
        }
    }
}

#[allow(clippy::too_many_arguments)]
fn push_quad_checked(
    verts: &mut Vec<MeshVertex>,
    indices: &mut Vec<u16>,
    p0: Vec3,
    p1: Vec3,
    p2: Vec3,
    p3: Vec3,
    n0: Vec3,
    n1: Vec3,
    n2: Vec3,
    n3: Vec3,
    uv0: [f32; 2],
    uv1: [f32; 2],
    uv2: [f32; 2],
    uv3: [f32; 2],
) {
    let base = verts.len() as u16;
    verts.push(MeshVertex { pos: p0.to_array(), normal: n0.to_array(), uv: uv0 });
    verts.push(MeshVertex { pos: p1.to_array(), normal: n1.to_array(), uv: uv1 });
    verts.push(MeshVertex { pos: p2.to_array(), normal: n2.to_array(), uv: uv2 });
    verts.push(MeshVertex { pos: p3.to_array(), normal: n3.to_array(), uv: uv3 });

    let avg_n = (n0 + n1 + n2 + n3).normalize_or_zero();
    let face_n = (p1 - p0).cross(p2 - p0);
    if face_n.dot(avg_n) >= 0.0 {
        indices.extend_from_slice(&[base, base + 1, base + 2, base, base + 2, base + 3]);
    } else {
        indices.extend_from_slice(&[base, base + 2, base + 1, base, base + 3, base + 2]);
    }
}

/// Beveled box with crisp edge chamfers so studio specular highlights catch every machined edge.
fn build_chamfer_box(sx: f32, sy: f32, sz: f32, bevel: f32) -> MeshData {
    let b = bevel.min(sx * 0.22).min(sy * 0.22).min(sz * 0.22);
    let hx = sx * 0.5;
    let hy = sy * 0.5;
    let hz = sz * 0.5;
    let ix = hx - b;
    let iy = hy - b;
    let iz = hz - b;

    let mut m = empty_mesh();
    let y_levels = [-hy, -iy, iy, hy];
    let scales = [(ix, iz), (hx, hz), (hx, hz), (ix, iz)];
    let corner_dirs = [
        Vec2::new(1.0, 1.0),
        Vec2::new(-1.0, 1.0),
        Vec2::new(-1.0, -1.0),
        Vec2::new(1.0, -1.0),
    ];

    let mut ring_pts: Vec<Vec<(Vec3, Vec3, f32)>> = Vec::new();
    for r in 0..4 {
        let y = y_levels[r];
        let (rx, rz) = scales[r];
        let ny = if r == 0 { -0.6 } else if r == 3 { 0.6 } else { 0.0 };
        let mut pts = Vec::new();
        for (ci, cd) in corner_dirs.iter().enumerate() {
            let cx = cd.x * (rx - b);
            let cz = cd.y * (rz - b);
            let a0 = (ci as f32) * FRAC_PI_2;
            for step in 0..=2 {
                let a = a0 + (step as f32 / 2.0) * FRAC_PI_2;
                let (sa, ca) = a.sin_cos();
                let px = cx + ca * b;
                let pz = cz + sa * b;
                let n = Vec3::new(ca, ny, sa).normalize();
                let u = (ci as f32 * 3.0 + step as f32) / 12.0;
                pts.push((Vec3::new(px, y, pz), n, u));
            }
        }
        let first = pts[0];
        pts.push((first.0, first.1, 1.0));
        ring_pts.push(pts);
    }

    for r in 0..3 {
        let v0 = r as f32 / 3.0;
        let v1 = (r + 1) as f32 / 3.0;
        for i in 0..(ring_pts[r].len() - 1) {
            let (p00, n00, u0) = ring_pts[r][i];
            let (p10, n10, u1) = ring_pts[r][i + 1];
            let (p01, n01, _) = ring_pts[r + 1][i];
            let (p11, n11, _) = ring_pts[r + 1][i + 1];
            push_quad_checked(
                &mut m.vertices,
                &mut m.indices,
                p00,
                p10,
                p11,
                p01,
                n00,
                n10,
                n11,
                n01,
                [u0, v0],
                [u1, v0],
                [u1, v1],
                [u0, v1],
            );
        }
    }

    for (ring_idx, ny) in [(3usize, 1.0f32), (0usize, -1.0f32)] {
        let center_idx = m.vertices.len() as u16;
        let y = y_levels[ring_idx];
        let n = Vec3::new(0.0, ny, 0.0);
        m.vertices.push(MeshVertex {
            pos: [0.0, y, 0.0],
            normal: n.to_array(),
            uv: [0.5, 0.5],
        });
        let ring = &ring_pts[ring_idx];
        let start = m.vertices.len() as u16;
        for (p, _, _) in ring {
            m.vertices.push(MeshVertex {
                pos: p.to_array(),
                normal: n.to_array(),
                uv: [0.5 + p.x / sx, 0.5 + p.z / sz],
            });
        }
        for i in 0..(ring.len() as u16 - 1) {
            let p1 = ring[i as usize].0;
            let p2 = ring[(i + 1) as usize].0;
            let fn_dir = (p1 - Vec3::new(0.0, y, 0.0)).cross(p2 - Vec3::new(0.0, y, 0.0));
            if fn_dir.dot(n) >= 0.0 {
                m.indices.extend_from_slice(&[center_idx, start + i, start + i + 1]);
            } else {
                m.indices.extend_from_slice(&[center_idx, start + i + 1, start + i]);
            }
        }
    }

    m
}

/// Lathe of revolution around +Y with optional knurling flutes and explicit UV `v` control.
fn build_lathe_y_uv(
    profile: &[(f32, f32, f32)],
    segments: u16,
    flute_count: u16,
    flute_depth: f32,
    polar_top_uv: bool,
    outer_r_for_polar: f32,
) -> MeshData {
    let mut m = empty_mesh();
    if profile.len() < 2 {
        return m;
    }
    let seg = segments.max(12);
    let mut rings: Vec<Vec<(Vec3, Vec3, [f32; 2])>> = Vec::with_capacity(profile.len());

    for (pi, &(r_base, y, v_explicit)) in profile.iter().enumerate() {
        let prev = profile[pi.saturating_sub(1)];
        let next = profile[(pi + 1).min(profile.len() - 1)];
        let dr = next.0 - prev.0;
        let dy = next.1 - prev.1;
        let (nr_2d, ny_2d) = if dy.abs() < 1e-6 && dr.abs() < 1e-6 {
            (0.0, 1.0)
        } else {
            let len = (dr * dr + dy * dy).sqrt();
            (dy / len, -dr / len)
        };
        let mut ring = Vec::with_capacity((seg + 1) as usize);
        for s in 0..=seg {
            let u = s as f32 / seg as f32;
            let a = u * TAU;
            let (sa, ca) = a.sin_cos();
            let flute = if flute_count > 0 && r_base > 0.002 {
                1.0 - flute_depth * (0.5 + 0.5 * (a * flute_count as f32).cos())
            } else {
                1.0
            };
            let r = (r_base * flute).max(0.0);
            let p = Vec3::new(ca * r, y, sa * r);
            let n = if r_base <= 1e-6 {
                Vec3::new(0.0, if pi == 0 { -1.0 } else { 1.0 }, 0.0)
            } else {
                Vec3::new(ca * nr_2d, ny_2d, sa * nr_2d).normalize_or_zero()
            };
            let uv = if polar_top_uv && outer_r_for_polar > 1e-5 {
                [
                    0.5 + (ca * r / outer_r_for_polar) * 0.5,
                    0.5 - (sa * r / outer_r_for_polar) * 0.5,
                ]
            } else {
                [u, v_explicit]
            };
            ring.push((p, n, uv));
        }
        rings.push(ring);
    }

    for ri in 0..(rings.len() - 1) {
        for s in 0..(seg as usize) {
            let (p00, n00, uv00) = rings[ri][s];
            let (p10, n10, uv10) = rings[ri][s + 1];
            let (p01, n01, uv01) = rings[ri + 1][s];
            let (p11, n11, uv11) = rings[ri + 1][s + 1];
            push_quad_checked(
                &mut m.vertices,
                &mut m.indices,
                p00,
                p10,
                p11,
                p01,
                n00,
                n10,
                n11,
                n01,
                uv00,
                uv10,
                uv11,
                uv01,
            );
        }
    }

    m
}

fn build_lathe_y(profile: &[(f32, f32)], segments: u16, flute_count: u16, flute_depth: f32) -> MeshData {
    let n = (profile.len().saturating_sub(1)).max(1) as f32;
    let prof_uv: Vec<(f32, f32, f32)> = profile
        .iter()
        .enumerate()
        .map(|(i, &(r, y))| (r, y, i as f32 / n))
        .collect();
    build_lathe_y_uv(&prof_uv, segments, flute_count, flute_depth, false, 0.0)
}

/// Horizontal disc/annulus in XZ plane with planar polar UVs (for record labels, knobs, collars).
fn build_horizontal_disc(inner_r: f32, outer_r: f32, thickness: f32, segments: u16) -> MeshData {
    let mut m = empty_mesh();
    let seg = segments.max(16);
    let hy = thickness * 0.5;

    for &ny in &[1.0f32, -1.0f32] {
        let y = hy * ny;
        let n = Vec3::new(0.0, ny, 0.0);
        for s in 0..seg {
            let a0 = (s as f32 / seg as f32) * TAU;
            let a1 = ((s + 1) as f32 / seg as f32) * TAU;
            let (s0, c0) = a0.sin_cos();
            let (s1, c1) = a1.sin_cos();

            let p00 = Vec3::new(c0 * inner_r, y, s0 * inner_r);
            let p10 = Vec3::new(c1 * inner_r, y, s1 * inner_r);
            let p11 = Vec3::new(c1 * outer_r, y, s1 * outer_r);
            let p01 = Vec3::new(c0 * outer_r, y, s0 * outer_r);

            let uv00 = [0.5 + c0 * (inner_r / outer_r) * 0.5, 0.5 + s0 * (inner_r / outer_r) * 0.5];
            let uv10 = [0.5 + c1 * (inner_r / outer_r) * 0.5, 0.5 + s1 * (inner_r / outer_r) * 0.5];
            let uv11 = [0.5 + c1 * 0.5, 0.5 + s1 * 0.5];
            let uv01 = [0.5 + c0 * 0.5, 0.5 + s0 * 0.5];

            push_quad_checked(
                &mut m.vertices,
                &mut m.indices,
                p00,
                p10,
                p11,
                p01,
                n,
                n,
                n,
                n,
                uv00,
                uv10,
                uv11,
                uv01,
            );
        }
    }

    for &(r, dir) in &[(outer_r, 1.0f32), (inner_r, -1.0f32)] {
        if r <= 1e-5 {
            continue;
        }
        for s in 0..seg {
            let a0 = (s as f32 / seg as f32) * TAU;
            let a1 = ((s + 1) as f32 / seg as f32) * TAU;
            let (s0, c0) = a0.sin_cos();
            let (s1, c1) = a1.sin_cos();
            let n0 = Vec3::new(c0 * dir, 0.0, s0 * dir);
            let n1 = Vec3::new(c1 * dir, 0.0, s1 * dir);
            let p00 = Vec3::new(c0 * r, -hy, s0 * r);
            let p10 = Vec3::new(c1 * r, -hy, s1 * r);
            let p11 = Vec3::new(c1 * r, hy, s1 * r);
            let p01 = Vec3::new(c0 * r, hy, s0 * r);
            push_quad_checked(
                &mut m.vertices,
                &mut m.indices,
                p00,
                p10,
                p11,
                p01,
                n0,
                n1,
                n1,
                n0,
                [s as f32 / seg as f32, 0.0],
                [(s + 1) as f32 / seg as f32, 0.0],
                [(s + 1) as f32 / seg as f32, 1.0],
                [s as f32 / seg as f32, 1.0],
            );
        }
    }

    m
}

fn eval_catmull(pts: &[Vec3], t: f32) -> Vec3 {
    let n = pts.len();
    if n == 0 {
        return Vec3::ZERO;
    }
    if n == 1 {
        return pts[0];
    }
    let scaled = t.clamp(0.0, 1.0) * (n - 1) as f32;
    let seg = (scaled.floor() as usize).min(n - 2);
    let u = scaled - seg as f32;

    let p0 = if seg == 0 { pts[0] * 2.0 - pts[1] } else { pts[seg - 1] };
    let p1 = pts[seg];
    let p2 = pts[seg + 1];
    let p3 = if seg + 2 >= n { pts[n - 1] * 2.0 - pts[n - 2] } else { pts[seg + 2] };

    let u2 = u * u;
    let u3 = u2 * u;
    0.5 * ((2.0 * p1)
        + (-p0 + p2) * u
        + (2.0 * p0 - 5.0 * p1 + 4.0 * p2 - p3) * u2
        + (-p0 + 3.0 * p1 - 3.0 * p2 + p3) * u3)
}

/// Swept circular tube along a 3D spine using parallel-transport frames (zero twist).
fn sample_curve_tube(ctrl: &[(Vec3, f32)], steps: usize, radial_seg: u16, cap_ends: bool) -> MeshData {
    let mut m = empty_mesh();
    if ctrl.len() < 2 {
        return m;
    }
    let pos_list: Vec<Vec3> = ctrl.iter().map(|c| c.0).collect();
    let mut spine = Vec::with_capacity(steps + 1);
    for i in 0..=steps {
        let t = i as f32 / steps as f32;
        let p = eval_catmull(&pos_list, t);
        let scaled = t * (ctrl.len() - 1) as f32;
        let idx = (scaled.floor() as usize).min(ctrl.len() - 2);
        let frac = scaled - idx as f32;
        let r = ctrl[idx].1 * (1.0 - frac) + ctrl[idx + 1].1 * frac;
        spine.push((p, r));
    }

    let seg = radial_seg.max(8);
    let mut tangents = Vec::with_capacity(spine.len());
    for i in 0..spine.len() {
        let p_prev = spine[i.saturating_sub(1)].0;
        let p_next = spine[(i + 1).min(spine.len() - 1)].0;
        let t = (p_next - p_prev).normalize_or_zero();
        tangents.push(if t.length_squared() < 0.5 { Vec3::Z } else { t });
    }

    let mut normal = if tangents[0].y.abs() < 0.85 {
        tangents[0].cross(Vec3::Y).normalize()
    } else {
        tangents[0].cross(Vec3::X).normalize()
    };

    let mut rings: Vec<Vec<(Vec3, Vec3, [f32; 2])>> = Vec::with_capacity(spine.len());
    for (i, &(center, radius)) in spine.iter().enumerate() {
        let t = tangents[i];
        normal = (normal - t * normal.dot(t)).normalize_or_zero();
        if normal.length_squared() < 0.5 {
            normal = if t.y.abs() < 0.85 {
                t.cross(Vec3::Y).normalize()
            } else {
                t.cross(Vec3::X).normalize()
            };
        }
        let binormal = t.cross(normal).normalize();
        let v = i as f32 / (spine.len() - 1) as f32;

        let mut ring = Vec::with_capacity((seg + 1) as usize);
        for s in 0..=seg {
            let u = s as f32 / seg as f32;
            let a = u * TAU;
            let (sa, ca) = a.sin_cos();
            let dir = normal * ca + binormal * sa;
            ring.push((center + dir * radius, dir, [u, v]));
        }
        rings.push(ring);
    }

    for i in 0..(rings.len() - 1) {
        for s in 0..(seg as usize) {
            let (p00, n00, uv00) = rings[i][s];
            let (p10, n10, uv10) = rings[i + 1][s];
            let (p01, n01, uv01) = rings[i][s + 1];
            let (p11, n11, uv11) = rings[i + 1][s + 1];
            push_quad_checked(
                &mut m.vertices,
                &mut m.indices,
                p00,
                p01,
                p11,
                p10,
                n00,
                n01,
                n11,
                n10,
                uv00,
                uv01,
                uv11,
                uv10,
            );
        }
    }

    if cap_ends {
        for (end_idx, sign) in [(0usize, -1.0f32), (spine.len() - 1, 1.0f32)] {
            let center = spine[end_idx].0;
            let cap_n = tangents[end_idx] * sign;
            let c_idx = m.vertices.len() as u16;
            m.vertices.push(MeshVertex {
                pos: center.to_array(),
                normal: cap_n.to_array(),
                uv: [0.5, 0.5],
            });
            let r_start = m.vertices.len() as u16;
            for (p, _, _) in &rings[end_idx] {
                m.vertices.push(MeshVertex {
                    pos: p.to_array(),
                    normal: cap_n.to_array(),
                    uv: [0.5, 0.5],
                });
            }
            for s in 0..seg {
                let p1 = rings[end_idx][s as usize].0;
                let p2 = rings[end_idx][(s + 1) as usize].0;
                let fn_dir = (p1 - center).cross(p2 - center);
                if fn_dir.dot(cap_n) >= 0.0 {
                    m.indices.extend_from_slice(&[c_idx, r_start + s, r_start + s + 1]);
                } else {
                    m.indices.extend_from_slice(&[c_idx, r_start + s + 1, r_start + s]);
                }
            }
        }
    }

    m
}

/// Builds a 5-sided open-bottom molded clear PMMA acrylic dust cover (444 x 350 x 58 mm)
/// with the iconic SL-1200 raised circular clearance dome above the tonearm gimbal assembly,
/// authored in local coordinates relative to `VINYL_DUST_COVER_HINGE = (0, +4 mm, -177 mm)`.
fn build_molded_dust_cover() -> (MeshData, MeshData) {
    let mut acrylic = empty_mesh();
    let mut hardware = empty_mesh();

    let w = 444.0 * MM;
    let d = 352.0 * MM;
    let h = 58.0 * MM;
    let wall = 3.2 * MM;

    // Hinge is at rear bottom (z_local = 0, y_local = 0); cover extends forward to z_local = +d (center z_c = d * 0.5)
    let z_c = d * 0.5;
    let hx = w * 0.5;

    // Top crystal sheet (with slight chamfered border)
    append_mesh(
        &mut acrylic,
        &build_chamfer_box(w, wall, d, 0.8 * MM),
        Mat4::from_translation(Vec3::new(0.0, h - wall * 0.5, z_c)),
    );
    // Front vertical skirt (+Z at z_local = d - wall/2)
    append_mesh(
        &mut acrylic,
        &build_chamfer_box(w, h - wall, wall, 0.7 * MM),
        Mat4::from_translation(Vec3::new(0.0, (h - wall) * 0.5, d - wall * 0.5)),
    );
    // Rear vertical skirt (-Z at z_local = wall/2)
    append_mesh(
        &mut acrylic,
        &build_chamfer_box(w, h - wall, wall, 0.7 * MM),
        Mat4::from_translation(Vec3::new(0.0, (h - wall) * 0.5, wall * 0.5)),
    );
    // Left & Right side vertical skirts
    for &sx in &[-1.0f32, 1.0f32] {
        append_mesh(
            &mut acrylic,
            &build_chamfer_box(wall, h - wall, d - wall * 2.0, 0.7 * MM),
            Mat4::from_translation(Vec3::new(sx * (hx - wall * 0.5), (h - wall) * 0.5, z_c)),
        );
    }

    // Iconic SL-1200 molded circular Tonearm Gimbal Dome bulge on top-right of the dust cover!
    // World tonearm pivot is (+148 mm, -94 mm), hinge is (0, -177 mm) -> dome local center = (+148 mm, +83 mm)
    let dome_shell = build_lathe_y(
        &[
            (56.0 * MM, h - 0.5 * MM),
            (52.0 * MM, h + 4.5 * MM),
            (42.0 * MM, h + 8.5 * MM),
            (0.0 * MM, h + 9.5 * MM),
        ],
        32,
        0,
        0.0,
    );
    append_mesh(
        &mut acrylic,
        &dome_shell,
        Mat4::from_translation(Vec3::new(148.0 * MM, 0.0, 83.0 * MM)),
    );

    // 2 Rear metallic spring-hinge clamp plates attached to rear skirt + 2 front rubber cushion nibs
    for &hx_pos in &[-145.0 * MM, 145.0 * MM] {
        append_mesh(
            &mut hardware,
            &build_chamfer_box(28.0 * MM, 22.0 * MM, 6.5 * MM, 1.2 * MM),
            Mat4::from_translation(Vec3::new(hx_pos, 11.0 * MM, 1.5 * MM)),
        );
    }
    for &bx_pos in &[-185.0 * MM, 185.0 * MM] {
        append_mesh(
            &mut hardware,
            &build_horizontal_disc(0.0, 4.5 * MM, 3.0 * MM, 14),
            Mat4::from_translation(Vec3::new(bx_pos, 1.2 * MM, d - 6.0 * MM)),
        );
    }

    (acrylic, hardware)
}

pub fn build_complete_vinyl_turntable() -> VinylTurntableMeshes {
    let mut plinth_deck = empty_mesh();
    let mut chassis_dark = empty_mesh();
    let mut metal_silver = empty_mesh();
    let mut metal_chrome = empty_mesh();
    let mut brass_gold = empty_mesh();
    let mut emissive_red = empty_mesh();
    let mut emissive_green = empty_mesh();
    let mut emissive_warm = empty_mesh();

    // =========================================================================
    // 1. ISOLATION FEET, HEAVY TNRC ACOUSTIC UNDER-BASE & DIE-CAST TOP DECK
    // =========================================================================
    // 4 Spring-Cushioned Ribbed Elastomer Isolation Feet + Brushed Aluminum Leveling Collars
    let foot_rubber = build_lathe_y(
        &[
            (0.0 * MM, -56.0 * MM),
            (25.0 * MM, -56.0 * MM),
            (29.0 * MM, -52.0 * MM),
            (29.5 * MM, -44.0 * MM),
            (26.0 * MM, -42.0 * MM),
            (18.0 * MM, -41.5 * MM),
            (18.0 * MM, -36.0 * MM),
        ],
        28,
        24,
        0.045,
    );
    let foot_collar = build_lathe_y(
        &[
            (26.0 * MM, -42.5 * MM),
            (28.0 * MM, -41.0 * MM),
            (28.0 * MM, -38.0 * MM),
            (24.0 * MM, -36.5 * MM),
        ],
        28,
        0,
        0.0,
    );
    for &fx in &[-186.0 * MM, 186.0 * MM] {
        for &fz in &[-140.0 * MM, 140.0 * MM] {
            let xf = Mat4::from_translation(Vec3::new(fx, 0.0, fz));
            append_mesh(&mut chassis_dark, &foot_rubber, xf);
            append_mesh(&mut metal_silver, &foot_collar, xf);
        }
    }

    // Heavy Molded TNRC Vibration-Damping Under-Base (444 x 350 x 23 mm, y = -37 .. -14 mm)
    append_mesh(
        &mut chassis_dark,
        &build_chamfer_box(444.0 * MM, 23.0 * MM, 350.0 * MM, 4.0 * MM),
        Mat4::from_translation(Vec3::new(0.0, -25.5 * MM, 0.0)),
    );

    // Die-Cast Brushed Aluminum Upper Cabinet Deck (453 x 360 x 16 mm, top surface at y = 0.0 mm)
    append_mesh(
        &mut plinth_deck,
        &build_chamfer_box(453.0 * MM, 16.0 * MM, 360.0 * MM, 3.2 * MM),
        Mat4::from_translation(Vec3::new(0.0, -8.0 * MM, 0.0)),
    );

    // Recessed Dark Motor Well under the Platter (Ø 336 mm at VINYL_PLATTER_CENTER)
    append_mesh(
        &mut chassis_dark,
        &build_horizontal_disc(0.0, 168.0 * MM, 2.0 * MM, 64),
        Mat4::from_translation(VINYL_PLATTER_CENTER + Vec3::new(0.0, 0.2 * MM, 0.0)),
    );

    // Rear Audiophile Terminal Plate (-Z back wall): Gold RCA L/R Jacks + Knurled Brass GND Post + Rear Hinge Sockets
    append_mesh(
        &mut chassis_dark,
        &build_chamfer_box(96.0 * MM, 18.0 * MM, 4.0 * MM, 0.8 * MM),
        Mat4::from_translation(Vec3::new(36.0 * MM, -24.0 * MM, -176.0 * MM)),
    );
    let rca_barrel = build_lathe_y(
        &[
            (4.5 * MM, 0.0 * MM),
            (4.5 * MM, 9.0 * MM),
            (3.6 * MM, 9.5 * MM),
            (1.6 * MM, 9.5 * MM),
            (1.6 * MM, 2.0 * MM),
            (0.0 * MM, 2.0 * MM),
        ],
        16,
        0,
        0.0,
    );
    // Left & Right Gold RCA Jacks pointing toward -Z
    for &rx in &[16.0 * MM, 34.0 * MM] {
        append_mesh(
            &mut brass_gold,
            &rca_barrel,
            Mat4::from_translation(Vec3::new(rx, -24.0 * MM, -177.0 * MM)) * Mat4::from_rotation_x(-FRAC_PI_2),
        );
    }
    // Red right-channel RCA insulator ring
    append_mesh(
        &mut emissive_red,
        &build_horizontal_disc(4.2 * MM, 5.8 * MM, 2.2 * MM, 16),
        Mat4::from_translation(Vec3::new(34.0 * MM, -24.0 * MM, -178.0 * MM)) * Mat4::from_rotation_x(FRAC_PI_2),
    );
    // Brass Knurled GND Thumbscrew Post
    append_mesh(
        &mut brass_gold,
        &build_lathe_y(&[(3.2 * MM, 0.0), (5.2 * MM, 4.0 * MM), (5.2 * MM, 9.5 * MM), (0.0, 10.0 * MM)], 16, 12, 0.08),
        Mat4::from_translation(Vec3::new(58.0 * MM, -24.0 * MM, -177.0 * MM)) * Mat4::from_rotation_x(-FRAC_PI_2),
    );
    // 2 Rear Dust-Cover Spring Hinge Base Sockets at (±145 mm, -4 mm, -179 mm)
    for &hx_pos in &[-145.0 * MM, 145.0 * MM] {
        append_mesh(
            &mut chassis_dark,
            &build_chamfer_box(32.0 * MM, 22.0 * MM, 10.0 * MM, 1.5 * MM),
            Mat4::from_translation(Vec3::new(hx_pos, -4.0 * MM, -179.0 * MM)),
        );
        append_mesh(
            &mut metal_silver,
            &build_chamfer_box(24.0 * MM, 10.0 * MM, 8.0 * MM, 1.0 * MM),
            Mat4::from_translation(Vec3::new(hx_pos, 4.0 * MM, -178.0 * MM)),
        );
    }

    // =========================================================================
    // 2. TOP-LEFT 45-RPM ADAPTER POCKET + MACHINED ALUMINUM 45-RPM PUCK
    // =========================================================================
    let p45 = Vec3::new(-188.0 * MM, 0.0, -138.0 * MM);
    append_mesh(
        &mut chassis_dark,
        &build_horizontal_disc(0.0, 21.5 * MM, 1.6 * MM, 32),
        Mat4::from_translation(p45 + Vec3::new(0.0, 0.2 * MM, 0.0)),
    );
    let adapter_45 = build_lathe_y(
        &[
            (3.7 * MM, 0.5 * MM),
            (19.0 * MM, 0.5 * MM),
            (19.0 * MM, 5.5 * MM),
            (14.0 * MM, 6.2 * MM),
            (11.5 * MM, 6.2 * MM),
            (11.0 * MM, 8.8 * MM),
            (6.5 * MM, 8.8 * MM),
            (3.7 * MM, 5.5 * MM),
        ],
        32,
        0,
        0.0,
    );
    append_mesh(&mut metal_silver, &adapter_45, Mat4::from_translation(p45));

    // =========================================================================
    // 3. DECK CONTROLS: STROBE TOWER, START/STOP, 33/45 RPM, TARGET LIGHT, PITCH FADER
    // =========================================================================
    // 3A. Stroboscope Illuminator Tower + Rotary POWER ON/OFF Knob at (-195 mm, 0, +118 mm)
    let strobe_pos = Vec3::new(-195.0 * MM, 0.0, 118.0 * MM);
    let strobe_rot = Mat4::from_translation(strobe_pos) * Mat4::from_rotation_y(0.58);
    // Base collar & angled strobe prism hood
    append_mesh(
        &mut metal_silver,
        &build_lathe_y(&[(14.0 * MM, 0.0), (13.5 * MM, 12.0 * MM), (11.5 * MM, 21.0 * MM), (0.0, 21.5 * MM)], 24, 0, 0.0),
        Mat4::from_translation(strobe_pos),
    );
    append_mesh(
        &mut chassis_dark,
        &build_chamfer_box(16.0 * MM, 18.0 * MM, 18.0 * MM, 2.0 * MM),
        strobe_rot * Mat4::from_translation(Vec3::new(5.0 * MM, 10.0 * MM, 0.0)),
    );
    // Glowing Neon Red Stroboscope Window facing the platter bevel!
    append_mesh(
        &mut emissive_red,
        &build_chamfer_box(3.0 * MM, 11.0 * MM, 12.0 * MM, 0.6 * MM),
        strobe_rot * Mat4::from_translation(Vec3::new(12.6 * MM, 10.5 * MM, 0.0)),
    );
    // Top Knurled Rotary Power Switch Cap
    append_mesh(
        &mut chassis_dark,
        &build_lathe_y(&[(9.5 * MM, 21.0 * MM), (9.5 * MM, 29.0 * MM), (8.5 * MM, 30.0 * MM), (0.0, 30.2 * MM)], 24, 18, 0.05),
        Mat4::from_translation(strobe_pos),
    );
    append_mesh(
        &mut metal_silver,
        &build_horizontal_disc(0.0, 6.5 * MM, 1.2 * MM, 20),
        Mat4::from_translation(strobe_pos + Vec3::new(0.0, 30.2 * MM, 0.0)),
    );

    // 3B. Iconic Rectangular START · STOP Button at (-190 mm, 0, +154 mm)
    let ss_pos = Vec3::new(-190.0 * MM, 0.0, 154.0 * MM);
    append_mesh(
        &mut chassis_dark,
        &build_chamfer_box(39.0 * MM, 2.4 * MM, 29.0 * MM, 1.0 * MM),
        Mat4::from_translation(ss_pos + Vec3::new(0.0, 1.0 * MM, 0.0)),
    );
    append_mesh(
        &mut metal_silver,
        &build_chamfer_box(33.0 * MM, 4.2 * MM, 23.0 * MM, 1.2 * MM),
        Mat4::from_translation(ss_pos + Vec3::new(0.0, 2.4 * MM, 0.0)),
    );

    // 3C. 33 & 45 RPM Speed Selector Buttons + Glowing Red 33-RPM Active LED
    for (i, &bx) in [-148.0 * MM, -121.0 * MM].iter().enumerate() {
        let bpos = Vec3::new(bx, 0.0, 159.0 * MM);
        append_mesh(
            &mut chassis_dark,
            &build_chamfer_box(24.0 * MM, 2.0 * MM, 14.0 * MM, 0.8 * MM),
            Mat4::from_translation(bpos + Vec3::new(0.0, 0.8 * MM, 0.0)),
        );
        append_mesh(
            &mut metal_silver,
            &build_chamfer_box(20.0 * MM, 3.6 * MM, 10.0 * MM, 0.8 * MM),
            Mat4::from_translation(bpos + Vec3::new(0.0, 2.0 * MM, 0.0)),
        );
        if i == 0 {
            // Active 33-1/3 RPM red LED indicator bar!
            append_mesh(
                &mut emissive_red,
                &build_chamfer_box(7.5 * MM, 1.4 * MM, 2.6 * MM, 0.4 * MM),
                Mat4::from_translation(bpos + Vec3::new(-4.5 * MM, 3.6 * MM, 0.0)),
            );
        }
    }

    // 3D. Pop-Up Stylus Target Illuminator Lamp at (+84 mm, 0, +138 mm)
    let tl_pos = Vec3::new(84.0 * MM, 0.0, 138.0 * MM);
    append_mesh(
        &mut chassis_dark,
        &build_horizontal_disc(0.0, 13.0 * MM, 2.0 * MM, 24),
        Mat4::from_translation(tl_pos + Vec3::new(0.0, 0.8 * MM, 0.0)),
    );
    append_mesh(
        &mut metal_silver,
        &build_lathe_y(&[(9.5 * MM, 1.0 * MM), (9.5 * MM, 18.5 * MM), (8.8 * MM, 19.5 * MM), (0.0, 19.8 * MM)], 24, 0, 0.0),
        Mat4::from_translation(tl_pos),
    );
    // Warm quartz stylus illuminator window aimed toward the vinyl groove
    append_mesh(
        &mut emissive_warm,
        &build_chamfer_box(4.0 * MM, 7.5 * MM, 8.0 * MM, 0.8 * MM),
        Mat4::from_translation(tl_pos)
            * Mat4::from_rotation_y(0.65)
            * Mat4::from_translation(Vec3::new(-8.2 * MM, 12.5 * MM, -2.0 * MM)),
    );

    // 3E. Right-Side Recessed ±8% Pitch Control Fader + Emerald Quartz Lock 0% LED at (+190 mm, 0, +68 mm)
    let pf_pos = Vec3::new(190.0 * MM, 0.0, 68.0 * MM);
    // Dark anodized escutcheon plate
    append_mesh(
        &mut chassis_dark,
        &build_chamfer_box(34.0 * MM, 1.8 * MM, 132.0 * MM, 1.0 * MM),
        Mat4::from_translation(pf_pos + Vec3::new(0.0, 0.6 * MM, 0.0)),
    );
    // Center slider slot rail
    append_mesh(
        &mut metal_silver,
        &build_chamfer_box(5.0 * MM, 2.0 * MM, 106.0 * MM, 0.4 * MM),
        Mat4::from_translation(pf_pos + Vec3::new(2.0 * MM, 0.9 * MM, 0.0)),
    );
    // Sculpted Pitch Fader Knob at 0% Quartz-Locked center detent + bright silver hairline index
    append_mesh(
        &mut chassis_dark,
        &build_chamfer_box(19.0 * MM, 10.5 * MM, 24.0 * MM, 2.0 * MM),
        Mat4::from_translation(pf_pos + Vec3::new(2.0 * MM, 5.8 * MM, 0.0)),
    );
    append_mesh(
        &mut metal_silver,
        &build_chamfer_box(17.5 * MM, 1.4 * MM, 2.4 * MM, 0.3 * MM),
        Mat4::from_translation(pf_pos + Vec3::new(2.0 * MM, 10.8 * MM, 0.0)),
    );
    // Glowing Emerald-Green Quartz Lock 0% LED + Reset micro-button
    append_mesh(
        &mut emissive_green,
        &build_horizontal_disc(0.0, 2.4 * MM, 2.2 * MM, 14),
        Mat4::from_translation(pf_pos + Vec3::new(-10.5 * MM, 1.6 * MM, 0.0)),
    );
    append_mesh(
        &mut metal_silver,
        &build_horizontal_disc(0.0, 3.8 * MM, 2.6 * MM, 16),
        Mat4::from_translation(pf_pos + Vec3::new(-8.5 * MM, 1.8 * MM, 54.0 * MM)),
    );

    // =========================================================================
    // 4. STATIC TONEARM GIMBAL BASE, VTA RING, ANTI-SKATE DIAL, CUE LEVER & ARM REST
    // =========================================================================
    let base_xz = Vec3::new(VINYL_TONEARM_PIVOT.x, 0.0, VINYL_TONEARM_PIVOT.z);
    // Recessed circular mounting flange (Ø 98 mm)
    append_mesh(
        &mut chassis_dark,
        &build_lathe_y(&[(50.0 * MM, 0.0), (49.0 * MM, 4.5 * MM), (42.0 * MM, 5.5 * MM), (0.0, 5.5 * MM)], 48, 0, 0.0),
        Mat4::from_translation(base_xz),
    );
    append_mesh(
        &mut metal_silver,
        &build_horizontal_disc(40.0 * MM, 48.5 * MM, 1.6 * MM, 48),
        Mat4::from_translation(base_xz + Vec3::new(0.0, 5.0 * MM, 0.0)),
    );
    // Knurled VTA Height-Adjustment Helicoid Ring (Ø 76 mm, 44 flutes) + VTA Lock Tab
    append_mesh(
        &mut chassis_dark,
        &build_lathe_y(&[(38.5 * MM, 5.5 * MM), (39.0 * MM, 14.5 * MM), (35.0 * MM, 16.0 * MM), (0.0, 16.0 * MM)], 48, 44, 0.025),
        Mat4::from_translation(base_xz),
    );
    append_mesh(
        &mut metal_silver,
        &build_horizontal_disc(26.0 * MM, 36.5 * MM, 1.8 * MM, 40),
        Mat4::from_translation(base_xz + Vec3::new(0.0, 16.2 * MM, 0.0)),
    );
    // Central Chrome Gimbal Support Pillar + Outer Fixed C-Stand Base
    append_mesh(
        &mut metal_chrome,
        &build_lathe_y(&[(15.0 * MM, 16.0 * MM), (14.5 * MM, 26.0 * MM), (18.0 * MM, 28.0 * MM), (0.0, 28.5 * MM)], 28, 0, 0.0),
        Mat4::from_translation(base_xz),
    );
    // Outer stationary Gimbal Arch Tower framing the pivoting inner gimbal (arch over +Y to +58 mm!)
    append_mesh(
        &mut metal_silver,
        &build_chamfer_box(8.5 * MM, 34.0 * MM, 14.0 * MM, 1.5 * MM),
        Mat4::from_translation(base_xz + Vec3::new(22.0 * MM, 33.0 * MM, 0.0)),
    );
    append_mesh(
        &mut metal_silver,
        &build_chamfer_box(31.0 * MM, 7.5 * MM, 14.0 * MM, 1.5 * MM),
        Mat4::from_translation(base_xz + Vec3::new(10.5 * MM, 51.0 * MM, 0.0)),
    );
    // Top needle-bearing cap screw on stationary gimbal bridge
    append_mesh(
        &mut metal_chrome,
        &build_horizontal_disc(0.0, 4.8 * MM, 3.5 * MM, 16),
        Mat4::from_translation(base_xz + Vec3::new(0.0, 55.2 * MM, 0.0)),
    );

    // Calibrated Anti-Skating Rotary Dial (0–6) at (+186 mm, y, -76 mm)
    let as_pos = Vec3::new(186.0 * MM, 0.0, -76.0 * MM);
    append_mesh(
        &mut metal_silver,
        &build_horizontal_disc(0.0, 11.0 * MM, 3.0 * MM, 24),
        Mat4::from_translation(as_pos + Vec3::new(0.0, 5.5 * MM, 0.0)),
    );
    append_mesh(
        &mut chassis_dark,
        &build_lathe_y(&[(8.5 * MM, 6.5 * MM), (8.5 * MM, 14.5 * MM), (7.5 * MM, 15.5 * MM), (0.0, 15.8 * MM)], 24, 20, 0.04),
        Mat4::from_translation(as_pos),
    );

    // Hydraulic Cueing Cylinder + Curved Rubber-Topped Lift Bar + Chrome Cueing Lever
    let cue_pos = base_xz + Vec3::new(4.0 * MM, 0.0, 44.0 * MM);
    append_mesh(
        &mut metal_chrome,
        &build_lathe_y(&[(4.2 * MM, 12.0 * MM), (4.2 * MM, 26.0 * MM), (0.0, 26.5 * MM)], 16, 0, 0.0),
        Mat4::from_translation(cue_pos),
    );
    let lift_bar = sample_curve_tube(
        &[
            (cue_pos + Vec3::new(8.0 * MM, 26.5 * MM, -2.0 * MM), 2.2 * MM),
            (cue_pos + Vec3::new(-8.0 * MM, 26.5 * MM, 2.0 * MM), 2.2 * MM),
            (cue_pos + Vec3::new(-24.0 * MM, 26.5 * MM, 0.0 * MM), 2.2 * MM),
        ],
        12,
        10,
        true,
    );
    append_mesh(&mut chassis_dark, &lift_bar, Mat4::IDENTITY);
    // Slim chrome cueing lever rod extending right
    let cue_lever = sample_curve_tube(
        &[
            (base_xz + Vec3::new(18.0 * MM, 18.0 * MM, 32.0 * MM), 1.4 * MM),
            (base_xz + Vec3::new(34.0 * MM, 21.0 * MM, 42.0 * MM), 1.4 * MM),
            (base_xz + Vec3::new(38.0 * MM, 23.0 * MM, 50.0 * MM), 2.2 * MM),
        ],
        8,
        8,
        true,
    );
    append_mesh(&mut metal_chrome, &cue_lever, Mat4::IDENTITY);

    // Tonearm Rest Post & U-Cradle Clamp at (+159 mm, y, -20 mm) (aligns directly under parked S-tube!)
    let rest_pos = Vec3::new(159.0 * MM, 0.0, -20.0 * MM);
    append_mesh(
        &mut metal_chrome,
        &build_lathe_y(&[(4.5 * MM, 2.0 * MM), (3.8 * MM, 28.0 * MM), (0.0, 28.5 * MM)], 16, 0, 0.0),
        Mat4::from_translation(rest_pos),
    );
    append_mesh(
        &mut chassis_dark,
        &build_chamfer_box(15.0 * MM, 5.0 * MM, 10.0 * MM, 1.0 * MM),
        Mat4::from_translation(rest_pos + Vec3::new(0.0, 29.5 * MM, 0.0)),
    );
    for &side_x in &[-5.8 * MM, 5.8 * MM] {
        append_mesh(
            &mut chassis_dark,
            &build_chamfer_box(2.8 * MM, 8.5 * MM, 9.0 * MM, 0.6 * MM),
            Mat4::from_translation(rest_pos + Vec3::new(side_x, 34.0 * MM, 0.0)),
        );
    }

    // Center Stainless-Steel / Chrome Platter Spindle (Ø 7.24 mm exact RIAA spec) + Brass Center Collar
    let spindle = build_lathe_y(
        &[
            (8.0 * MM, 16.0 * MM),
            (7.5 * MM, 23.2 * MM),
            (3.62 * MM, 23.5 * MM),
            (3.60 * MM, 34.5 * MM),
            (2.40 * MM, 37.2 * MM),
            (0.0 * MM, 38.2 * MM),
        ],
        24,
        0,
        0.0,
    );
    append_mesh(&mut metal_chrome, &spindle, Mat4::from_translation(VINYL_PLATTER_CENTER));

    // =========================================================================
    // 5. SPINNING DIE-CAST PLATTER (Ø 332 mm) + RUBBER MAT + 12" LP + ALBUM LABEL
    //    (Authored in local space around VINYL_PLATTER_CENTER)
    // =========================================================================
    // Explicit UV `v` puts v ∈ [0.20, 0.80] strictly on the 26° beveled stroboscope skirt!
    let platter_strobe = build_lathe_y_uv(
        &[
            (130.0 * MM, 2.2 * MM, 0.02),
            (166.0 * MM, 2.2 * MM, 0.08),
            (166.0 * MM, 4.4 * MM, 0.20),   // Bottom diamond-cut silver band ends, strobe bevel begins
            (157.8 * MM, 16.8 * MM, 0.80),  // Top of 4-row sloped strobe bevel
            (157.2 * MM, 18.8 * MM, 0.92),  // Upper diamond-cut silver lip
            (150.5 * MM, 18.8 * MM, 0.96),
            (148.5 * MM, 16.5 * MM, 0.98),
            (8.0 * MM, 16.5 * MM, 1.00),
        ],
        96,
        0,
        0.0,
        false,
        0.0,
    );

    // Heavy Molded Black Rubber Platter Slipmat (Ø 295 mm, thickness 3.5 mm)
    let rubber_mat = build_lathe_y(
        &[
            (4.0 * MM, 16.5 * MM),
            (147.5 * MM, 16.5 * MM),
            (147.5 * MM, 20.0 * MM),
            (110.0 * MM, 20.2 * MM),
            (95.0 * MM, 19.9 * MM),
            (4.0 * MM, 20.0 * MM),
        ],
        72,
        0,
        0.0,
    );

    // RIAA 12-Inch (Ø 302.0 mm, R = 151.0 mm) Contoured LP Vinyl Record with polar UVs for Mode 5 shader!
    let lp_r = 151.0 * MM;
    let lp_disc = build_lathe_y_uv(
        &[
            (3.7 * MM, 20.0 * MM, 0.0),
            (149.0 * MM, 20.0 * MM, 0.0),
            (151.0 * MM, 21.2 * MM, 0.0),   // Rounded outer rim bead
            (149.5 * MM, 22.4 * MM, 0.0),   // Raised protective outer lip (2.4 mm)
            (147.0 * MM, 22.1 * MM, 0.0),   // Tapers to 2.1 mm modulated groove program area
            (95.0 * MM, 22.1 * MM, 0.0),
            (58.0 * MM, 22.1 * MM, 0.0),    // Innermost groove radius
            (50.0 * MM, 22.2 * MM, 0.0),    // Dead-wax run-out area meets raised center label
            (3.7 * MM, 22.2 * MM, 0.0),
        ],
        96,
        0,
        0.0,
        true,
        lp_r,
    );

    // RIAA Ø 100.0 mm (R = 50.0 mm) Live Album Cover Center Label with subtle stamper ring contour
    let lbl_r = 50.0 * MM;
    let lp_label = build_lathe_y_uv(
        &[
            (3.7 * MM, 22.65 * MM, 0.0),
            (15.0 * MM, 22.65 * MM, 0.0),
            (16.2 * MM, 22.48 * MM, 0.0),   // Authentic stamper pressing indentation ring!
            (17.5 * MM, 22.65 * MM, 0.0),
            (49.5 * MM, 22.65 * MM, 0.0),
            (50.0 * MM, 22.25 * MM, 0.0),
        ],
        64,
        0,
        0.0,
        true,
        lbl_r,
    );

    // =========================================================================
    // 6. PIVOTING S-SHAPED GIMBAL TONEARM, COUNTERWEIGHT, SME HEADSHELL & CARTRIDGE
    //    (Authored in local space around VINYL_TONEARM_PIVOT = (+148 mm, +34 mm, -94 mm))
    // =========================================================================
    let mut tonearm_chrome = empty_mesh();
    let mut tonearm_dark = empty_mesh();
    let mut tonearm_cartridge = empty_mesh();

    // 6A. Inner Orthogonal Gimbal Bearing Frame (square housing + horizontal pivot pins)
    append_mesh(
        &mut tonearm_dark,
        &build_chamfer_box(22.0 * MM, 24.0 * MM, 18.0 * MM, 2.0 * MM),
        Mat4::IDENTITY,
    );
    // Left & Right Chrome Horizontal Pivot Screw Cones
    append_mesh(
        &mut tonearm_chrome,
        &build_horizontal_disc(0.0, 3.6 * MM, 28.0 * MM, 16),
        Mat4::from_rotation_z(FRAC_PI_2),
    );

    // 6B. Rear Counterweight Stub + Heavy Graduated Balance Weight + Auxiliary Sub-Weight
    let rear_stub = sample_curve_tube(
        &[
            (Vec3::new(0.0, 0.0, -9.0 * MM), 5.2 * MM),
            (Vec3::new(0.0, 0.0, -58.0 * MM), 5.0 * MM),
            (Vec3::new(0.0, 0.0, -64.0 * MM), 3.6 * MM),
        ],
        10,
        18,
        true,
    );
    append_mesh(&mut tonearm_chrome, &rear_stub, Mat4::IDENTITY);

    // Main Cylindrical Counterweight (Ø 32 mm, length 26 mm along Z at z = -24 .. -50 mm)
    let cw_body = build_lathe_y(
        &[
            (5.4 * MM, 0.0),
            (15.8 * MM, 1.0 * MM),
            (16.2 * MM, 18.0 * MM),
            (15.5 * MM, 19.0 * MM),
            (5.4 * MM, 19.0 * MM),
        ],
        32,
        0,
        0.0,
    );
    append_mesh(
        &mut tonearm_chrome,
        &cw_body,
        Mat4::from_translation(Vec3::new(0.0, 0.0, -49.0 * MM)) * Mat4::from_rotation_x(FRAC_PI_2),
    );
    // Black Knurled Stylus-Pressure Scale Ring (0 - 2.5g) at front of counterweight
    let cw_scale = build_lathe_y(
        &[
            (5.4 * MM, 0.0),
            (16.0 * MM, 0.5 * MM),
            (16.0 * MM, 7.5 * MM),
            (5.4 * MM, 8.0 * MM),
        ],
        32,
        28,
        0.03,
    );
    append_mesh(
        &mut tonearm_dark,
        &cw_scale,
        Mat4::from_translation(Vec3::new(0.0, 0.0, -30.0 * MM)) * Mat4::from_rotation_x(FRAC_PI_2),
    );

    // 6C. Iconic Universal S-Shaped Polished Tubular Tonearm (Ø 10 mm tube, 230 mm effective length!)
    let s_arm = sample_curve_tube(
        &[
            (Vec3::new(0.0 * MM, 0.0, 8.0 * MM), 5.1 * MM),
            (Vec3::new(8.5 * MM, 0.0, 48.0 * MM), 5.0 * MM),
            (Vec3::new(12.5 * MM, 0.0, 92.0 * MM), 4.9 * MM),
            (Vec3::new(4.5 * MM, 0.0, 138.0 * MM), 4.8 * MM),
            (Vec3::new(-11.5 * MM, 0.0, 176.0 * MM), 4.7 * MM),
            (Vec3::new(-23.5 * MM, 0.0, 196.0 * MM), 4.7 * MM),
        ],
        36,
        20,
        true,
    );
    append_mesh(&mut tonearm_chrome, &s_arm, Mat4::IDENTITY);

    // 6D. SME 4-Pin Locking Bayonet Collar + Die-Cast Headshell + Finger Lift + Cartridge & Diamond Stylus
    // Offset angle = -22° around +Y so the cartridge aligns tangentially to the LP groove!
    let hs_origin = Vec3::new(-23.5 * MM, 0.0, 196.0 * MM);
    let hs_xf = Mat4::from_translation(hs_origin) * Mat4::from_rotation_y(-22.0_f32.to_radians());

    // Knurled Chrome SME Locking Collar Nut
    append_mesh(
        &mut tonearm_chrome,
        &build_lathe_y(&[(5.2 * MM, -3.0 * MM), (6.8 * MM, -2.0 * MM), (6.8 * MM, 5.5 * MM), (5.5 * MM, 6.5 * MM)], 24, 20, 0.04),
        hs_xf * Mat4::from_rotation_x(FRAC_PI_2),
    );

    // Tapered Technics-style Die-Cast Skeletonized Headshell Plate + Connector Neck
    append_mesh(
        &mut tonearm_dark,
        &build_chamfer_box(12.0 * MM, 5.5 * MM, 10.0 * MM, 1.0 * MM),
        hs_xf * Mat4::from_translation(Vec3::new(0.0, 1.2 * MM, 10.0 * MM)),
    );
    append_mesh(
        &mut tonearm_dark,
        &build_chamfer_box(18.5 * MM, 2.8 * MM, 30.0 * MM, 0.8 * MM),
        hs_xf * Mat4::from_translation(Vec3::new(0.0, 2.6 * MM, 26.5 * MM)),
    );
    // Dual silver cartridge mounting screw heads on top of headshell
    for &sx in &[-6.2 * MM, 6.2 * MM] {
        append_mesh(
            &mut tonearm_chrome,
            &build_horizontal_disc(0.0, 1.6 * MM, 1.2 * MM, 12),
            hs_xf * Mat4::from_translation(Vec3::new(sx, 4.2 * MM, 31.0 * MM)),
        );
    }
    // Iconic Curved Chrome Finger-Lift Hook extending from right side of headshell
    let finger_lift = sample_curve_tube(
        &[
            (Vec3::new(8.5 * MM, 2.4 * MM, 29.0 * MM), 1.1 * MM),
            (Vec3::new(15.5 * MM, 3.5 * MM, 31.5 * MM), 1.1 * MM),
            (Vec3::new(20.5 * MM, 7.5 * MM, 34.0 * MM), 1.1 * MM),
            (Vec3::new(22.0 * MM, 11.5 * MM, 35.5 * MM), 1.2 * MM),
        ],
        12,
        10,
        true,
    );
    append_mesh(&mut tonearm_chrome, &finger_lift, hs_xf);

    // Audiophile Moving-Magnet Phono Cartridge (faceted Ortofon 2M-inspired crimson housing)
    append_mesh(
        &mut tonearm_dark,
        &build_chamfer_box(14.5 * MM, 3.2 * MM, 20.0 * MM, 0.6 * MM),
        hs_xf * Mat4::from_translation(Vec3::new(0.0, -0.4 * MM, 29.0 * MM)),
    );
    append_mesh(
        &mut tonearm_cartridge,
        &build_chamfer_box(13.0 * MM, 7.2 * MM, 18.5 * MM, 1.4 * MM),
        hs_xf * Mat4::from_translation(Vec3::new(0.0, -5.2 * MM, 30.0 * MM)),
    );

    // Tapered Aluminum Cantilever + Diamond Stylus Tip reaching y_rel = -11.9 mm at z_local = +34.0 mm!
    // Check: hs_origin + R_y(-22°) * (0, -11.9 mm, +34.0 mm) = (-23.5 - 12.74, -11.9, 196.0 + 31.52) = (-36.24 mm, -11.9 mm, +227.52 mm)!
    // World stylus height when pitch_x = 0: +34.0 mm - 11.9 mm = +22.1 mm (exact top groove height of the 12" LP!).
    let cantilever = sample_curve_tube(
        &[
            (Vec3::new(0.0, -8.2 * MM, 28.5 * MM), 0.75 * MM),
            (Vec3::new(0.0, -10.8 * MM, 33.8 * MM), 0.45 * MM),
        ],
        6,
        8,
        true,
    );
    append_mesh(&mut tonearm_chrome, &cantilever, hs_xf);
    let diamond_stylus = sample_curve_tube(
        &[
            (Vec3::new(0.0, -10.5 * MM, 33.6 * MM), 0.55 * MM),
            (Vec3::new(0.0, -11.9 * MM, 34.0 * MM), 0.16 * MM),
        ],
        4,
        8,
        true,
    );
    append_mesh(&mut tonearm_chrome, &diamond_stylus, hs_xf);

    // =========================================================================
    // 7. HINGED MOLDED SMOKED-CLEAR PMMA ACRYLIC DUST COVER (Local Origin = VINYL_DUST_COVER_HINGE)
    // =========================================================================
    let (dust_cover_acrylic, dust_cover_hardware) = build_molded_dust_cover();

    VinylTurntableMeshes {
        plinth_deck,
        chassis_dark,
        metal_silver,
        metal_chrome,
        brass_gold,
        emissive_red,
        emissive_green,
        emissive_warm,
        platter_strobe,
        rubber_mat,
        lp_disc,
        lp_label,
        tonearm_chrome,
        tonearm_dark,
        tonearm_cartridge,
        dust_cover_acrylic,
        dust_cover_hardware,
    }
}

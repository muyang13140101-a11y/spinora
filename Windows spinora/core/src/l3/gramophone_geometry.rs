use super::geometry::{MeshData, MeshVertex};
use glam::{Mat3, Mat4, Vec2, Vec3};
use std::f32::consts::{FRAC_PI_2, PI, TAU};

/// Complete 1:1 anatomical sub-assemblies of a classic 1910s external-horn disc gramophone
/// (upright coordinate space: +Y up, +X right, +Z front toward listener).
pub struct GramophoneMeshes {
    pub wood_cabinet: MeshData,
    pub wood_crank_grip: MeshData,
    pub dark_bracket: MeshData,
    pub brass_hardware: MeshData,
    pub chrome_hardware: MeshData,
    pub horn_outer: MeshData,
    pub horn_inner: MeshData,
    pub platter_metal: MeshData,
    pub felt_mat: MeshData,
    pub shellac_disc: MeshData,
    pub record_label: MeshData,
    pub tonearm_metal: MeshData,
    pub soundbox_mica: MeshData,
}

pub const GRAMO_PLATTER_CENTER: Vec3 = Vec3::new(0.0, -0.218, 0.03);
pub const GRAMO_TONEARM_PIVOT: Vec3 = Vec3::new(0.0, 0.0, -0.43);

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

/// Beveled architectural box with crisp edge chamfers so specular highlights catch every molding edge.
fn build_chamfer_box(sx: f32, sy: f32, sz: f32, bevel: f32) -> MeshData {
    let b = bevel.min(sx * 0.2).min(sy * 0.2).min(sz * 0.2);
    let hx = sx * 0.5;
    let hy = sy * 0.5;
    let hz = sz * 0.5;
    let ix = hx - b;
    let iy = hy - b;
    let iz = hz - b;

    // 4-ring vertical profile with rounded/chamfered corners
    let mut m = empty_mesh();
    let y_levels = [-hy, -iy, iy, hy];
    let scales = [
        (ix, iz),
        (hx, hz),
        (hx, hz),
        (ix, iz),
    ];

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
        // close seam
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

    // Top & bottom caps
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

/// Lathe of revolution around +Y axis from `(radius, y)` profile points (bottom to top).
fn build_lathe_y(profile: &[(f32, f32)], segments: u16, flute_count: u16, flute_depth: f32) -> MeshData {
    let mut m = empty_mesh();
    if profile.len() < 2 {
        return m;
    }
    let seg = segments.max(12);
    let mut rings: Vec<Vec<(Vec3, Vec3, [f32; 2])>> = Vec::with_capacity(profile.len());

    for (pi, &(r_base, y)) in profile.iter().enumerate() {
        let prev = profile[pi.saturating_sub(1)];
        let next = profile[(pi + 1).min(profile.len() - 1)];
        let dr = next.0 - prev.0;
        let dy = next.1 - prev.1;
        // Outward 2D normal in (r, y) plane is (dy, -dr)
        let (nr_2d, ny_2d) = if dy.abs() < 1e-5 && dr.abs() < 1e-5 {
            (0.0, 1.0)
        } else {
            let len = (dr * dr + dy * dy).sqrt();
            (dy / len, -dr / len)
        };
        let v = pi as f32 / (profile.len() - 1) as f32;
        let mut ring = Vec::with_capacity((seg + 1) as usize);
        for s in 0..=seg {
            let u = s as f32 / seg as f32;
            let a = u * TAU;
            let (sa, ca) = a.sin_cos();
            let flute = if flute_count > 0 && r_base > 0.005 {
                1.0 - flute_depth * (0.5 + 0.5 * (a * flute_count as f32).cos())
            } else {
                1.0
            };
            let r = (r_base * flute).max(0.0);
            let p = Vec3::new(ca * r, y, sa * r);
            let n = if r_base <= 1e-5 {
                Vec3::new(0.0, if pi == 0 { -1.0 } else { 1.0 }, 0.0)
            } else {
                Vec3::new(ca * nr_2d, ny_2d, sa * nr_2d).normalize_or_zero()
            };
            ring.push((p, n, [u, v]));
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

/// Horizontal disc / annular ring on the XZ plane with top, bottom, and outer rim,
/// with planar polar UVs so album artwork maps right-side up onto the top surface!
fn build_horizontal_disc(inner_r: f32, outer_r: f32, thickness: f32, segments: u16) -> MeshData {
    let mut m = empty_mesh();
    let seg = segments.max(32);
    let hy = thickness * 0.5;

    // Top & bottom faces
    for &ny in &[1.0f32, -1.0f32] {
        let y = hy * ny;
        let n = Vec3::new(0.0, ny, 0.0);
        for i in 0..seg {
            let a0 = (i as f32 / seg as f32) * TAU;
            let a1 = ((i + 1) as f32 / seg as f32) * TAU;
            let (s0, c0) = a0.sin_cos();
            let (s1, c1) = a1.sin_cos();

            let p00 = Vec3::new(c0 * inner_r, y, s0 * inner_r);
            let p10 = Vec3::new(c1 * inner_r, y, s1 * inner_r);
            let p11 = Vec3::new(c1 * outer_r, y, s1 * outer_r);
            let p01 = Vec3::new(c0 * outer_r, y, s0 * outer_r);

            let uv = |p: Vec3| [0.5 + p.x / (2.0 * outer_r), 0.5 + p.z / (2.0 * outer_r)];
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
                uv(p00),
                uv(p10),
                uv(p11),
                uv(p01),
            );
        }
    }

    // Outer cylindrical rim
    for i in 0..seg {
        let a0 = (i as f32 / seg as f32) * TAU;
        let a1 = ((i + 1) as f32 / seg as f32) * TAU;
        let (s0, c0) = a0.sin_cos();
        let (s1, c1) = a1.sin_cos();
        let n0 = Vec3::new(c0, 0.0, s0);
        let n1 = Vec3::new(c1, 0.0, s1);
        let u0 = i as f32 / seg as f32;
        let u1 = (i + 1) as f32 / seg as f32;
        push_quad_checked(
            &mut m.vertices,
            &mut m.indices,
            Vec3::new(c0 * outer_r, -hy, s0 * outer_r),
            Vec3::new(c1 * outer_r, -hy, s1 * outer_r),
            Vec3::new(c1 * outer_r, hy, s1 * outer_r),
            Vec3::new(c0 * outer_r, hy, s0 * outer_r),
            n0,
            n1,
            n1,
            n0,
            [u0, 1.0],
            [u1, 1.0],
            [u1, 0.0],
            [u0, 0.0],
        );
    }

    m
}

/// Parallel-transport (Rotation Minimizing Frame) swept 3D tube along `(center, radius)` spine points.
fn build_swept_tube(spine: &[(Vec3, f32)], radial_seg: u16, cap_ends: bool) -> MeshData {
    let mut m = empty_mesh();
    if spine.len() < 2 {
        return m;
    }
    let seg = radial_seg.max(10);
    let mut tangents = Vec::with_capacity(spine.len());
    for i in 0..spine.len() {
        let p_prev = spine[i.saturating_sub(1)].0;
        let p_next = spine[(i + 1).min(spine.len() - 1)].0;
        let t = (p_next - p_prev).normalize_or_zero();
        tangents.push(if t.length_squared() < 1e-6 { Vec3::Y } else { t });
    }

    let t0 = tangents[0];
    let ref_up = if t0.y.abs() < 0.92 { Vec3::Y } else { Vec3::X };
    let mut n_frame = t0.cross(ref_up).normalize();
    let mut b_frame = t0.cross(n_frame).normalize();

    let mut rings: Vec<Vec<(Vec3, Vec3, [f32; 2])>> = Vec::with_capacity(spine.len());
    for i in 0..spine.len() {
        let t = tangents[i];
        if i > 0 {
            // Parallel transport previous normal onto plane perpendicular to `t`
            n_frame = (n_frame - t * n_frame.dot(t)).normalize_or_zero();
            if n_frame.length_squared() < 1e-6 {
                n_frame = t.cross(Vec3::Z).normalize_or_zero();
            }
            b_frame = t.cross(n_frame).normalize();
        }
        let (center, rad) = spine[i];
        let v = i as f32 / (spine.len() - 1) as f32;
        let mut ring = Vec::with_capacity((seg + 1) as usize);
        for s in 0..=seg {
            let u = s as f32 / seg as f32;
            let a = u * TAU;
            let (sa, ca) = a.sin_cos();
            let dir = (n_frame * ca + b_frame * sa).normalize();
            ring.push((center + dir * rad, dir, [u, v]));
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

    if cap_ends {
        for (end_idx, sign) in [(0usize, -1.0f32), (spine.len() - 1, 1.0f32)] {
            let c = spine[end_idx].0;
            let n = tangents[end_idx] * sign;
            let c_idx = m.vertices.len() as u16;
            m.vertices.push(MeshVertex { pos: c.to_array(), normal: n.to_array(), uv: [0.5, 0.5] });
            let start = m.vertices.len() as u16;
            for (p, _, _) in &rings[end_idx] {
                m.vertices.push(MeshVertex { pos: p.to_array(), normal: n.to_array(), uv: [0.5, 0.5] });
            }
            for s in 0..seg {
                let p1 = rings[end_idx][s as usize].0;
                let p2 = rings[end_idx][(s + 1) as usize].0;
                if (p1 - c).cross(p2 - c).dot(n) >= 0.0 {
                    m.indices.extend_from_slice(&[c_idx, start + s, start + s + 1]);
                } else {
                    m.indices.extend_from_slice(&[c_idx, start + s + 1, start + s]);
                }
            }
        }
    }

    m
}

fn eval_catmull(pts: &[Vec3], t_global: f32) -> Vec3 {
    let n = pts.len();
    if n == 0 {
        return Vec3::ZERO;
    }
    if n == 1 {
        return pts[0];
    }
    let scaled = t_global.clamp(0.0, 1.0) * (n - 1) as f32;
    let seg = (scaled.floor() as usize).min(n - 2);
    let t = scaled - seg as f32;

    let p0 = pts[seg.saturating_sub(1)];
    let p1 = pts[seg];
    let p2 = pts[seg + 1];
    let p3 = pts[(seg + 2).min(n - 1)];

    let t2 = t * t;
    let t3 = t2 * t;
    0.5 * ((2.0 * p1)
        + (-p0 + p2) * t
        + (2.0 * p0 - 5.0 * p1 + 4.0 * p2 - p3) * t2
        + (-p0 + 3.0 * p1 - 3.0 * p2 + p3) * t3)
}

fn sample_curve_tube(ctrl: &[(Vec3, f32)], steps: usize, radial_seg: u16, cap_ends: bool) -> MeshData {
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
    build_swept_tube(&spine, radial_seg, cap_ends)
}

/// 1:1 Authentic 10-Petal Scalloped Morning-Glory Horn (outer + inner concave brass + rolled rim).
fn build_morning_glory_horn() -> (MeshData, MeshData) {
    let mut outer = empty_mesh();
    let mut inner = empty_mesh();

    let ctrl_pts = [
        Vec3::new(0.0, 0.455, -0.265),
        Vec3::new(0.0, 0.515, -0.115),
        Vec3::new(0.0, 0.595, 0.085),
        Vec3::new(0.0, 0.700, 0.320),
    ];

    let rings = 26usize;
    let petals = 10usize;
    let seg_per_petal = 8usize;
    let total_seg = petals * seg_per_petal;

    let mut centers = Vec::with_capacity(rings + 1);
    let mut tangents = Vec::with_capacity(rings + 1);
    for r in 0..=rings {
        let t = r as f32 / rings as f32;
        centers.push(eval_catmull(&ctrl_pts, t));
    }
    for r in 0..=rings {
        let p0 = centers[r.saturating_sub(1)];
        let p1 = centers[(r + 1).min(rings)];
        tangents.push((p1 - p0).normalize_or_zero());
    }

    let mut n_frame = Vec3::X;
    let mut outer_rings: Vec<Vec<(Vec3, [f32; 2])>> = Vec::with_capacity(rings + 1);
    let mut inner_rings: Vec<Vec<(Vec3, [f32; 2])>> = Vec::with_capacity(rings + 1);

    let r_throat = 0.068f32;
    let r_bell = 0.475f32;

    for r in 0..=rings {
        let t = r as f32 / rings as f32;
        let tang = tangents[r];
        n_frame = (n_frame - tang * n_frame.dot(tang)).normalize_or_zero();
        let b_frame = tang.cross(n_frame).normalize();

        // Acoustic exponential flare + scalloped morning-glory rim near mouth
        let base_rad = r_throat + (r_bell - r_throat) * t.powf(2.25);
        // Longitudinal flower-petal scallop (mouth extends slightly farther at petal centers!)
        let scallop_axial = 0.046 * t.powi(4);
        let petal_depth = 0.058 * t.powf(1.65);
        let rib_bump = 0.012 * t.powf(1.2);
        let wall_thick = 0.004 + 0.004 * t;

        let mut o_ring = Vec::with_capacity(total_seg + 1);
        let mut i_ring = Vec::with_capacity(total_seg + 1);

        for s in 0..=total_seg {
            let u = s as f32 / total_seg as f32;
            let a = u * TAU;
            let petal_phase = (u * petals as f32).fract(); // 0..1 within one petal
            let petal_arch = (petal_phase * PI).sin();     // convex arch across each petal
            let seam_proximity = (1.0 - (petal_phase - 0.5).abs() * 2.0).clamp(0.0, 1.0);
            let rib = (1.0 - seam_proximity).powi(6) * rib_bump; // crisp raised seam rib at petal edges

            let rad_out = base_rad * (1.0 + petal_depth * petal_arch) + rib;
            let rad_in = (base_rad * (1.0 + petal_depth * 0.85 * petal_arch) - wall_thick).max(0.02);
            let axial_shift = tang * (scallop_axial * petal_arch);

            let (sa, ca) = a.sin_cos();
            let radial_dir = n_frame * ca + b_frame * sa;

            let p_out = centers[r] + axial_shift + radial_dir * rad_out;
            let p_in = centers[r] + axial_shift + radial_dir * rad_in;
            o_ring.push((p_out, [u, t]));
            i_ring.push((p_in, [u, t]));
        }
        outer_rings.push(o_ring);
        inner_rings.push(i_ring);
    }

    // Compute smooth vertex normals from finite differences on the parametric surface
    let build_surface = |surf_rings: &[Vec<(Vec3, [f32; 2])>], inward: bool, dst: &mut MeshData| {
        let mut normals = vec![vec![Vec3::Y; total_seg + 1]; rings + 1];
        for r in 0..=rings {
            let r_prev = r.saturating_sub(1);
            let r_next = (r + 1).min(rings);
            for s in 0..=total_seg {
                let s_prev = if s == 0 { total_seg - 1 } else { s - 1 };
                let s_next = if s == total_seg { 1 } else { s + 1 };
                let du = surf_rings[r][s_next].0 - surf_rings[r][s_prev].0;
                let dv = surf_rings[r_next][s].0 - surf_rings[r_prev][s].0;
                // radial x axial points outward
                let c_ref = centers[r];
                let approx_out = (surf_rings[r][s].0 - c_ref).normalize_or_zero();
                let mut n = du.cross(dv).normalize_or_zero();
                if n.dot(approx_out) < 0.0 {
                    n = -n;
                }
                if inward {
                    n = -n;
                }
                normals[r][s] = n;
            }
        }

        for r in 0..rings {
            for s in 0..total_seg {
                let (p00, uv00) = surf_rings[r][s];
                let (p10, uv10) = surf_rings[r][s + 1];
                let (p01, uv01) = surf_rings[r + 1][s];
                let (p11, uv11) = surf_rings[r + 1][s + 1];
                push_quad_checked(
                    &mut dst.vertices,
                    &mut dst.indices,
                    p00,
                    p10,
                    p11,
                    p01,
                    normals[r][s],
                    normals[r][s + 1],
                    normals[r + 1][s + 1],
                    normals[r + 1][s],
                    uv00,
                    uv10,
                    uv11,
                    uv01,
                );
            }
        }
    };

    build_surface(&outer_rings, false, &mut outer);
    build_surface(&inner_rings, true, &mut inner);

    // Rolled brass beaded wire lip along the scalloped mouth rim!
    let mut lip_spine = Vec::with_capacity(total_seg + 1);
    for s in 0..=total_seg {
        let mid = (outer_rings[rings][s].0 + inner_rings[rings][s].0) * 0.5;
        lip_spine.push((mid, 0.011));
    }
    let lip_mesh = build_swept_tube(&lip_spine, 10, false);
    append_mesh(&mut outer, &lip_mesh, Mat4::IDENTITY);

    (outer, inner)
}

pub fn build_complete_gramophone() -> GramophoneMeshes {
    let mut wood_cabinet = empty_mesh();
    let mut brass_hardware = empty_mesh();
    let mut chrome_hardware = empty_mesh();
    let mut dark_bracket = empty_mesh();

    // =========================================================================
    // 1. ARCHITECTURAL WOODEN CABINET (Mahogany/Walnut Plinth, Panels, Columns)
    // =========================================================================
    // 4 Turned Bun Feet + Brass Ferrule Rings at (±0.50, y, ±0.50)
    let foot_lathe = build_lathe_y(
        &[
            (0.00, -0.78),
            (0.055, -0.775),
            (0.082, -0.745),
            (0.078, -0.715),
            (0.056, -0.695),
            (0.064, -0.680),
        ],
        20,
        0,
        0.0,
    );
    let ferrule_lathe = build_lathe_y(
        &[
            (0.058, -0.780),
            (0.068, -0.768),
            (0.068, -0.756),
        ],
        20,
        0,
        0.0,
    );
    for &fx in &[-0.49f32, 0.49f32] {
        for &fz in &[-0.49f32, 0.49f32] {
            let xf = Mat4::from_translation(Vec3::new(fx, 0.0, fz));
            append_mesh(&mut wood_cabinet, &foot_lathe, xf);
            append_mesh(&mut brass_hardware, &ferrule_lathe, xf);
        }
    }

    // Stepped Base Plinth Moldings
    append_mesh(
        &mut wood_cabinet,
        &build_chamfer_box(1.26, 0.048, 1.26, 0.014),
        Mat4::from_translation(Vec3::new(0.0, -0.658, 0.0)),
    );
    append_mesh(
        &mut wood_cabinet,
        &build_chamfer_box(1.17, 0.036, 1.17, 0.010),
        Mat4::from_translation(Vec3::new(0.0, -0.620, 0.0)),
    );

    // Main Cabinet Body Core (y = -0.605 .. -0.315)
    append_mesh(
        &mut wood_cabinet,
        &build_chamfer_box(1.06, 0.295, 1.06, 0.012),
        Mat4::from_translation(Vec3::new(0.0, -0.460, 0.0)),
    );

    // 4 Raised Frame Moldings + Center Recessed Plaques on all 4 Cabinet Walls
    let frame_h = build_chamfer_box(0.76, 0.028, 0.024, 0.005);
    let frame_v = build_chamfer_box(0.028, 0.215, 0.024, 0.005);
    let inner_plaque = build_chamfer_box(0.66, 0.145, 0.016, 0.006);
    for i in 0..4 {
        let rot = Mat4::from_rotation_y((i as f32) * FRAC_PI_2);
        let wall_z = 0.534;
        append_mesh(&mut wood_cabinet, &frame_h, rot * Mat4::from_translation(Vec3::new(0.0, -0.365, wall_z)));
        append_mesh(&mut wood_cabinet, &frame_h, rot * Mat4::from_translation(Vec3::new(0.0, -0.555, wall_z)));
        append_mesh(&mut wood_cabinet, &frame_v, rot * Mat4::from_translation(Vec3::new(-0.366, -0.460, wall_z)));
        append_mesh(&mut wood_cabinet, &frame_v, rot * Mat4::from_translation(Vec3::new(0.366, -0.460, wall_z)));
        append_mesh(&mut wood_cabinet, &inner_plaque, rot * Mat4::from_translation(Vec3::new(0.0, -0.460, wall_z - 0.003)));
    }

    // Front Brass Manufacturer Medallion & Corner Rivets (on +Z front face)
    append_mesh(
        &mut brass_hardware,
        &build_chamfer_box(0.26, 0.075, 0.014, 0.004),
        Mat4::from_translation(Vec3::new(0.0, -0.460, 0.546)),
    );

    // 4 Fluted Corner Columns + Brass Bases & Capitals at (±0.515, y, ±0.515)
    let col_wood = build_lathe_y(
        &[
            (0.048, -0.592),
            (0.045, -0.530),
            (0.043, -0.460),
            (0.045, -0.390),
            (0.048, -0.328),
        ],
        24,
        10,
        0.09,
    );
    let col_brass_cap = build_lathe_y(
        &[
            (0.056, -0.604),
            (0.058, -0.594),
            (0.050, -0.588),
        ],
        20,
        0,
        0.0,
    );
    let col_brass_top = build_lathe_y(
        &[
            (0.050, -0.332),
            (0.058, -0.324),
            (0.056, -0.314),
        ],
        20,
        0,
        0.0,
    );
    for &cx in &[-0.515f32, 0.515f32] {
        for &cz in &[-0.515f32, 0.515f32] {
            let xf = Mat4::from_translation(Vec3::new(cx, 0.0, cz));
            append_mesh(&mut wood_cabinet, &col_wood, xf);
            append_mesh(&mut brass_hardware, &col_brass_cap, xf);
            append_mesh(&mut brass_hardware, &col_brass_top, xf);
        }
    }

    // Stepped Top Cornice Overhang & Recessed Motorboard
    append_mesh(
        &mut wood_cabinet,
        &build_chamfer_box(1.18, 0.036, 1.18, 0.010),
        Mat4::from_translation(Vec3::new(0.0, -0.298, 0.0)),
    );
    append_mesh(
        &mut wood_cabinet,
        &build_chamfer_box(1.25, 0.044, 1.25, 0.013),
        Mat4::from_translation(Vec3::new(0.0, -0.264, 0.0)),
    );
    append_mesh(
        &mut wood_cabinet,
        &build_chamfer_box(1.04, 0.022, 1.04, 0.006),
        Mat4::from_translation(Vec3::new(0.0, -0.236, 0.0)),
    );

    // =========================================================================
    // 2. MOTORBOARD CONTROLS (Speed Dial, Brake Lever, Needle Cup)
    // =========================================================================
    // Speed regulator dial at front-left (-0.40, -0.224, +0.40)
    append_mesh(
        &mut brass_hardware,
        &build_horizontal_disc(0.0, 0.058, 0.010, 24),
        Mat4::from_translation(Vec3::new(-0.40, -0.223, 0.40)),
    );
    append_mesh(
        &mut chrome_hardware,
        &build_lathe_y(&[(0.018, -0.220), (0.018, -0.195), (0.024, -0.190), (0.0, -0.186)], 16, 0, 0.0),
        Mat4::from_translation(Vec3::new(-0.40, 0.0, 0.40)),
    );
    // Turntable brake lever at front-right (+0.36, -0.22, +0.36)
    append_mesh(
        &mut chrome_hardware,
        &build_chamfer_box(0.11, 0.012, 0.020, 0.003),
        Mat4::from_translation(Vec3::new(0.36, -0.215, 0.37)) * Mat4::from_rotation_y(-0.45),
    );
    append_mesh(
        &mut brass_hardware,
        &build_horizontal_disc(0.0, 0.024, 0.020, 16),
        Mat4::from_translation(Vec3::new(0.39, -0.218, 0.39)),
    );
    // Steel needle cup with hollow rim at (+0.43, -0.21, +0.44)
    let needle_cup = build_lathe_y(
        &[
            (0.00, -0.225),
            (0.036, -0.225),
            (0.042, -0.195),
            (0.046, -0.190),
            (0.032, -0.190),
            (0.028, -0.216),
            (0.00, -0.216),
        ],
        20,
        0,
        0.0,
    );
    append_mesh(&mut brass_hardware, &needle_cup, Mat4::from_translation(Vec3::new(0.43, 0.0, 0.44)));

    // =========================================================================
    // 3. RIGHT-SIDE S-CURVE WINDING CRANK & TURNED WOODEN GRIP
    // =========================================================================
    // Escutcheon flange on right wall (x = +0.542, y = -0.46, z = +0.06)
    append_mesh(
        &mut brass_hardware,
        &build_horizontal_disc(0.0, 0.056, 0.016, 24),
        Mat4::from_translation(Vec3::new(0.542, -0.46, 0.06)) * Mat4::from_rotation_z(-FRAC_PI_2),
    );
    let crank_arm = sample_curve_tube(
        &[
            (Vec3::new(0.535, -0.46, 0.06), 0.018),
            (Vec3::new(0.635, -0.46, 0.06), 0.017),
            (Vec3::new(0.680, -0.41, 0.08), 0.015),
            (Vec3::new(0.705, -0.31, 0.11), 0.015),
            (Vec3::new(0.745, -0.28, 0.12), 0.014),
            (Vec3::new(0.865, -0.28, 0.12), 0.011),
        ],
        24,
        14,
        true,
    );
    append_mesh(&mut chrome_hardware, &crank_arm, Mat4::IDENTITY);

    // Turned wooden crank handle along +X at (0.755..0.875, -0.28, 0.12)
    let grip_lathe = build_lathe_y(
        &[
            (0.00, 0.00),
            (0.022, 0.005),
            (0.032, 0.045),
            (0.034, 0.075),
            (0.024, 0.112),
            (0.00, 0.118),
        ],
        20,
        0,
        0.0,
    );
    let mut wood_crank_grip = empty_mesh();
    append_mesh(
        &mut wood_crank_grip,
        &grip_lathe,
        Mat4::from_translation(Vec3::new(0.750, -0.28, 0.12)) * Mat4::from_rotation_z(-FRAC_PI_2),
    );
    // Brass end cap on grip
    append_mesh(
        &mut brass_hardware,
        &build_horizontal_disc(0.0, 0.018, 0.010, 16),
        Mat4::from_translation(Vec3::new(0.870, -0.28, 0.12)) * Mat4::from_rotation_z(-FRAC_PI_2),
    );

    // =========================================================================
    // 4. ORNATE CAST BACK BRACKET & CONDUIT SOCKET COLLAR
    // =========================================================================
    // Rear mounting plate on cabinet (-Z wall at z = -0.54)
    append_mesh(
        &mut dark_bracket,
        &build_chamfer_box(0.22, 0.18, 0.026, 0.006),
        Mat4::from_translation(Vec3::new(0.0, -0.39, -0.542)),
    );
    for &bx in &[-0.075f32, 0.075f32] {
        for &by in &[-0.445f32, -0.335f32] {
            append_mesh(
                &mut brass_hardware,
                &build_horizontal_disc(0.0, 0.014, 0.012, 12),
                Mat4::from_translation(Vec3::new(bx, by, -0.556)) * Mat4::from_rotation_x(FRAC_PI_2),
            );
        }
    }

    // Sweeping C-scroll structural back bracket arm
    let bracket_arm = sample_curve_tube(
        &[
            (Vec3::new(0.0, -0.39, -0.54), 0.046),
            (Vec3::new(0.0, -0.35, -0.66), 0.042),
            (Vec3::new(0.0, -0.14, -0.69), 0.038),
            (Vec3::new(0.0, 0.05, -0.59), 0.036),
            (Vec3::new(0.0, 0.12, -0.46), 0.040),
            (Vec3::new(0.0, 0.13, -0.43), 0.044),
        ],
        28,
        18,
        true,
    );
    append_mesh(&mut dark_bracket, &bracket_arm, Mat4::IDENTITY);

    // Decorative inner Victorian filigree scroll loop inside the bracket arch
    let scroll_ring = sample_curve_tube(
        &[
            (Vec3::new(0.0, -0.29, -0.61), 0.013),
            (Vec3::new(0.0, -0.19, -0.54), 0.012),
            (Vec3::new(0.0, -0.06, -0.52), 0.012),
            (Vec3::new(0.0, 0.04, -0.56), 0.013),
        ],
        18,
        12,
        true,
    );
    append_mesh(&mut brass_hardware, &scroll_ring, Mat4::IDENTITY);

    // Vertical conduit socket collar at (0.0, 0.06..0.20, -0.43)
    let socket_collar = build_lathe_y(
        &[
            (0.042, 0.055),
            (0.054, 0.070),
            (0.050, 0.135),
            (0.058, 0.185),
            (0.056, 0.205),
        ],
        24,
        0,
        0.0,
    );
    append_mesh(&mut brass_hardware, &socket_collar, Mat4::from_translation(Vec3::new(0.0, 0.0, -0.43)));

    // =========================================================================
    // 5. CURVED BRASS ELBOW & 10-PETAL MORNING-GLORY HORN
    // =========================================================================
    let horn_elbow = sample_curve_tube(
        &[
            (Vec3::new(0.0, 0.195, -0.43), 0.050),
            (Vec3::new(0.0, 0.305, -0.435), 0.054),
            (Vec3::new(0.0, 0.395, -0.380), 0.061),
            (Vec3::new(0.0, 0.455, -0.265), 0.069),
        ],
        22,
        24,
        false,
    );
    append_mesh(&mut brass_hardware, &horn_elbow, Mat4::IDENTITY);

    // Coupling bead collar at horn throat (0.0, 0.455, -0.265) + deep acoustic throat baffle
    let throat_collar = build_lathe_y(
        &[
            (0.066, -0.018),
            (0.077, -0.008),
            (0.079, 0.000),
            (0.077, 0.008),
            (0.068, 0.018),
        ],
        24,
        0,
        0.0,
    );
    let throat_xf = Mat4::from_translation(Vec3::new(0.0, 0.455, -0.265)) * Mat4::from_rotation_x(1.190);
    append_mesh(&mut brass_hardware, &throat_collar, throat_xf);
    append_mesh(
        &mut dark_bracket,
        &build_horizontal_disc(0.0, 0.064, 0.008, 24),
        Mat4::from_translation(Vec3::new(0.0, 0.449, -0.278)) * Mat4::from_rotation_x(1.190),
    );
    let (horn_outer, horn_inner) = build_morning_glory_horn();

    // =========================================================================
    // 6. ROTATING PLATTER, FELT MAT, 78-RPM RECORD & ALBUM LABEL (local origin = GRAMO_PLATTER_CENTER)
    // =========================================================================
    let platter_metal = build_lathe_y(
        &[
            (0.00, -0.015),
            (0.452, -0.015),
            (0.462, -0.004),
            (0.462, 0.012),
            (0.446, 0.016),
            (0.00, 0.016),
        ],
        64,
        0,
        0.0,
    );
    let felt_mat = build_horizontal_disc(0.018, 0.442, 0.008, 64);
    let shellac_disc = build_horizontal_disc(0.016, 0.428, 0.011, 64);
    let mut record_label = build_horizontal_disc(0.016, 0.148, 0.014, 48);
    // Center chrome spindle rising from platter center
    let spindle = build_lathe_y(
        &[
            (0.016, 0.00),
            (0.015, 0.055),
            (0.011, 0.072),
            (0.00, 0.078),
        ],
        18,
        0,
        0.0,
    );
    append_mesh(&mut chrome_hardware, &spindle, Mat4::from_translation(GRAMO_PLATTER_CENTER));
    // Slight Y offset on record_label so it sits cleanly above shellac_disc without z-fighting
    let mut shifted_label = empty_mesh();
    append_mesh(&mut shifted_label, &record_label, Mat4::from_translation(Vec3::new(0.0, 0.003, 0.0)));
    record_label = shifted_label;

    // =========================================================================
    // 7. PIVOTING GOOSENECK TONEARM, MICA SOUNDBOX & STEEL STYLUS (local origin = GRAMO_TONEARM_PIVOT)
    // =========================================================================
    let mut tonearm_metal = empty_mesh();
    let mut soundbox_mica = empty_mesh();

    let gooseneck = sample_curve_tube(
        &[
            (Vec3::new(0.0, 0.065, 0.0), 0.036),
            (Vec3::new(0.0, 0.015, 0.015), 0.033),
            (Vec3::new(0.095, 0.005, 0.145), 0.029),
            (Vec3::new(0.215, -0.015, 0.305), 0.024),
            (Vec3::new(0.255, -0.045, 0.425), 0.020),
            (Vec3::new(0.218, -0.082, 0.478), 0.017),
            (Vec3::new(0.172, -0.105, 0.452), 0.016),
        ],
        28,
        16,
        true,
    );
    append_mesh(&mut tonearm_metal, &gooseneck, Mat4::IDENTITY);

    // Exhibition Soundbox / Reproducer housing at (0.165, -0.118, 0.445)
    let sb_pos = Vec3::new(0.162, -0.118, 0.442);
    let sb_rot = Mat4::from_translation(sb_pos)
        * Mat4::from_rotation_y(-0.52)
        * Mat4::from_rotation_x(FRAC_PI_2);

    // Nickel outer bezel ring of the soundbox
    append_mesh(&mut tonearm_metal, &build_horizontal_disc(0.048, 0.064, 0.024, 32), sb_rot);
    append_mesh(
        &mut tonearm_metal,
        &build_horizontal_disc(0.0, 0.060, 0.008, 32),
        sb_rot * Mat4::from_translation(Vec3::new(0.0, -0.009, 0.0)),
    );
    // White/ivory Mica Diaphragm inside the soundbox
    append_mesh(
        &mut soundbox_mica,
        &build_horizontal_disc(0.0, 0.049, 0.006, 32),
        sb_rot * Mat4::from_translation(Vec3::new(0.0, 0.006, 0.0)),
    );
    // Center spider arm + thumbscrew chuck + angled steel stylus needle touching record surface (y ≈ -0.184)
    append_mesh(
        &mut tonearm_metal,
        &build_chamfer_box(0.010, 0.056, 0.008, 0.002),
        Mat4::from_translation(sb_pos + Vec3::new(-0.010, -0.018, 0.012)) * Mat4::from_rotation_z(0.28),
    );
    append_mesh(
        &mut tonearm_metal,
        &build_horizontal_disc(0.0, 0.014, 0.012, 14),
        Mat4::from_translation(sb_pos + Vec3::new(-0.016, -0.040, 0.016)) * Mat4::from_rotation_x(FRAC_PI_2),
    );
    let needle = sample_curve_tube(
        &[
            (sb_pos + Vec3::new(-0.016, -0.042, 0.016), 0.0045),
            (sb_pos + Vec3::new(-0.028, -0.068, 0.004), 0.0012),
        ],
        6,
        8,
        true,
    );
    append_mesh(&mut tonearm_metal, &needle, Mat4::IDENTITY);

    GramophoneMeshes {
        wood_cabinet,
        wood_crank_grip,
        dark_bracket,
        brass_hardware,
        chrome_hardware,
        horn_outer,
        horn_inner,
        platter_metal,
        felt_mat,
        shellac_disc,
        record_label,
        tonearm_metal,
        soundbox_mica,
    }
}

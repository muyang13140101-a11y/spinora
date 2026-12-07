use bytemuck::{Pod, Zeroable};

#[repr(C)]
#[derive(Copy, Clone, Pod, Zeroable)]
pub struct MeshVertex {
    pub pos: [f32; 3],
    pub normal: [f32; 3],
    pub uv: [f32; 2],
}

pub struct MeshData {
    pub vertices: Vec<MeshVertex>,
    pub indices: Vec<u16>,
}

pub fn build_box(sx: f32, sy: f32, sz: f32) -> MeshData {
    let hx = sx * 0.5;
    let hy = sy * 0.5;
    let hz = sz * 0.5;
    let faces: [([f32; 3], [[f32; 3]; 4]); 6] = [
        ([0.0, 0.0, 1.0], [[-hx, -hy, hz], [hx, -hy, hz], [hx, hy, hz], [-hx, hy, hz]]),
        ([0.0, 0.0, -1.0], [[hx, -hy, -hz], [-hx, -hy, -hz], [-hx, hy, -hz], [hx, hy, -hz]]),
        ([1.0, 0.0, 0.0], [[hx, -hy, hz], [hx, -hy, -hz], [hx, hy, -hz], [hx, hy, hz]]),
        ([-1.0, 0.0, 0.0], [[-hx, -hy, -hz], [-hx, -hy, hz], [-hx, hy, hz], [-hx, hy, -hz]]),
        ([0.0, 1.0, 0.0], [[-hx, hy, hz], [hx, hy, hz], [hx, hy, -hz], [-hx, hy, -hz]]),
        ([0.0, -1.0, 0.0], [[-hx, -hy, -hz], [hx, -hy, -hz], [hx, -hy, hz], [-hx, -hy, hz]]),
    ];
    let uvs = [[0.0, 1.0], [1.0, 1.0], [1.0, 0.0], [0.0, 0.0]];
    let mut vertices = Vec::with_capacity(24);
    let mut indices = Vec::with_capacity(36);
    for (i, (n, corners)) in faces.iter().enumerate() {
        let base = (i * 4) as u16;
        for (j, c) in corners.iter().enumerate() {
            vertices.push(MeshVertex { pos: *c, normal: *n, uv: uvs[j] });
        }
        indices.extend_from_slice(&[base, base + 1, base + 2, base, base + 2, base + 3]);
    }
    MeshData { vertices, indices }
}

pub fn build_ring_disc(inner_r: f32, outer_r: f32, thickness: f32, segments: u16) -> MeshData {
    let mut vertices = Vec::new();
    let mut indices = Vec::new();
    let hz = thickness * 0.5;
    let seg = segments.max(16);

    for side in [1.0f32, -1.0f32] {
        let base = vertices.len() as u16;
        let z = hz * side;
        let n = [0.0, 0.0, side];
        for i in 0..=seg {
            let a = (i as f32 / seg as f32) * std::f32::consts::TAU;
            let (sin_a, cos_a) = a.sin_cos();
            let ix = cos_a * inner_r;
            let iy = sin_a * inner_r;
            let ox = cos_a * outer_r;
            let oy = sin_a * outer_r;
            vertices.push(MeshVertex {
                pos: [ix, iy, z],
                normal: n,
                uv: [0.5 + cos_a * (inner_r / outer_r) * 0.5, 0.5 - sin_a * (inner_r / outer_r) * 0.5],
            });
            vertices.push(MeshVertex {
                pos: [ox, oy, z],
                normal: n,
                uv: [0.5 + cos_a * 0.5, 0.5 - sin_a * 0.5],
            });
        }
        for i in 0..seg {
            let i0 = base + i * 2;
            let i1 = i0 + 1;
            let i2 = i0 + 2;
            let i3 = i0 + 3;
            if side > 0.0 {
                indices.extend_from_slice(&[i0, i1, i3, i0, i3, i2]);
            } else {
                indices.extend_from_slice(&[i0, i3, i1, i0, i2, i3]);
            }
        }
    }

    MeshData { vertices, indices }
}

pub fn build_cylinder(radius: f32, height: f32, segments: u16) -> MeshData {
    let mut vertices = Vec::new();
    let mut indices = Vec::new();
    let seg = segments.max(12);
    let hy = height * 0.5;

    for i in 0..=seg {
        let a = (i as f32 / seg as f32) * std::f32::consts::TAU;
        let (s, c) = a.sin_cos();
        let u = i as f32 / seg as f32;
        vertices.push(MeshVertex { pos: [c * radius, -hy, s * radius], normal: [c, 0.0, s], uv: [u, 1.0] });
        vertices.push(MeshVertex { pos: [c * radius, hy, s * radius], normal: [c, 0.0, s], uv: [u, 0.0] });
    }
    for i in 0..seg {
        let i0 = i * 2;
        let i1 = i0 + 1;
        let i2 = i0 + 2;
        let i3 = i0 + 3;
        indices.extend_from_slice(&[i0, i2, i1, i1, i2, i3]);
    }
    // Top cap
    let top_center = vertices.len() as u16;
    vertices.push(MeshVertex { pos: [0.0, hy, 0.0], normal: [0.0, 1.0, 0.0], uv: [0.5, 0.5] });
    for i in 0..=seg {
        let a = (i as f32 / seg as f32) * std::f32::consts::TAU;
        let (s, c) = a.sin_cos();
        vertices.push(MeshVertex { pos: [c * radius, hy, s * radius], normal: [0.0, 1.0, 0.0], uv: [0.5 + c * 0.5, 0.5 - s * 0.5] });
    }
    for i in 0..seg {
        indices.extend_from_slice(&[top_center, top_center + 1 + i + 1, top_center + 1 + i]);
    }

    MeshData { vertices, indices }
}

/// Classical 8-petal morning-glory gramophone brass horn with smooth exponential flare.
pub fn build_gramophone_horn(r_base: f32, r_bell: f32, length: f32, segments: u16) -> MeshData {
    let mut vertices = Vec::new();
    let mut indices = Vec::new();
    let seg = segments.max(32);
    let rings = 12u16;

    for r in 0..=rings {
        let t = r as f32 / rings as f32;
        let y = t * length;
        let flare = r_base + (r_bell - r_base) * t.powf(2.35);
        for i in 0..=seg {
            let a = (i as f32 / seg as f32) * std::f32::consts::TAU;
            // Subtle 8-petal scalloped bell rim near mouth
            let scallop = 1.0 + 0.065 * t.powi(3) * (a * 8.0).cos();
            let rad = flare * scallop;
            let (s, c) = a.sin_cos();
            let slope = 0.25 + 0.75 * t;
            vertices.push(MeshVertex {
                pos: [c * rad, y, s * rad],
                normal: [c, -slope * 0.55, s],
                uv: [i as f32 / seg as f32, t],
            });
        }
    }

    let stride = seg + 1;
    for r in 0..rings {
        for i in 0..seg {
            let i0 = r * stride + i;
            let i1 = i0 + 1;
            let i2 = i0 + stride;
            let i3 = i2 + 1;
            // Double-sided horn (outer + inner brass surfaces)
            indices.extend_from_slice(&[i0, i2, i1, i1, i2, i3]);
            indices.extend_from_slice(&[i0, i1, i2, i1, i3, i2]);
        }
    }

    MeshData { vertices, indices }
}

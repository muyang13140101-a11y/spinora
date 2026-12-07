use bytemuck::{Pod, Zeroable};
use std::f32::consts::TAU;

#[repr(C)]
#[derive(Copy, Clone, Debug, Pod, Zeroable)]
pub struct CdVertex {
    pub position: [f32; 3],
    pub normal: [f32; 3],
    pub uv: [f32; 2],
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum CdPartId {
    // Jewel Case Main Body (moves with caseGroup)
    BackTray,
    BackInlayCard,
    SideWallLeft,
    SideWallRight,
    SideWallTop,
    SideWallBottom,
    SpindleHubOuter,
    SpindleHubInnerPin,
    // Front Lid Hinge Assembly (pivots around LID_HINGE_PIVOT = (-1.90, 0, +0.15))
    FrontLidAcrylic,
    StopperTabTopLeft,
    StopperTabTopRight,
    StopperTabBottomLeft,
    StopperTabBottomRight,
    BookletFront,
    BookletBack,
    // 6-Layer Composite CD Disc Assembly (moves with discPositioner + spins with discRotator)
    DiscMetallicSubstrate,   // Layer 0: R0..R3 @ z = 0.0
    DiscClearHubRing,        // Layer 1a: R0..R1 @ z = +cdThickness/2 + 0.001
    DiscSilverClampInner,    // Layer 1b: 0.138..0.143 @ z = +cdThickness/2 + 0.002
    DiscLaserEngravingRing,  // Layer 1c: 0.165..0.235 @ z = +cdThickness/2 + 0.0018
    DiscSilverClampOuter,    // Layer 1d: 0.244..0.249 @ z = +cdThickness/2 + 0.002
    DiscAlbumLabelRing,      // Layer 2: R1..R2 @ z = +cdThickness/2 + 0.002 (Radial UV)
    DiscFrostedOuterRim,     // Layer 3: R2..R3 @ z = +cdThickness/2 + 0.0025
    DiscDiffractionBackside, // Layer 4: R1..R3 @ z = -cdThickness/2 - 0.002 (rotY = PI)
    DiscMetallicOuterWall,   // Layer 5: Cylinder(R3, R3, cdThickness, 256)
    // Soft Gaussian Contact Shadow Plane
    ContactShadowPlane,
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
#[repr(u32)]
pub enum CdMaterialPass {
    FrostedTrayAcrylic = 0,      // Frosted translucent space-gray acrylic tray & side walls
    BackInlayPrintedCard = 1,    // Back inlay card with barcode/lyrics quote (back-facing only)
    SpindleHubPlastic = 2,       // Center hub tooth ring (synced to album darkMuted)
    SpindleHubChromePin = 3,     // Center chrome bearing pin & micro clamp rings
    ClearPmmaAcrylic = 4,        // Clear PMMA acrylic lid & stopper tabs (IOR 1.491)
    GlossyCoatedBooklet = 5,     // Front & back glossy coated paper album booklet
    TitaniumSilverSubstrate = 6, // Metallic titanium-silver substrate & outer cylinder wall
    ClearPolycarbonateHub = 7,   // Clear polycarbonate center clamping ring & outer rim
    LaserEngravedRing = 8,       // Custom hub laser engraving ring
    DiscPrintedLabel = 9,        // Radial-UV printed album art disc label with UV clearcoat
    HolographicDiffraction = 10, // Backside rainbow diffraction grating (CDDiffractionShader)
    ContactShadow = 11,          // 7-stop radial Gaussian contact shadow
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum CdNodeGroup {
    CaseBody,
    LidHinge,
    DiscAssembly,
    StageShadow,
}

pub struct CdSubMesh {
    pub part_id: CdPartId,
    pub group: CdNodeGroup,
    pub material: CdMaterialPass,
    pub vertices: Vec<CdVertex>,
    pub indices: Vec<u32>,
    pub double_sided: bool,
    pub depth_write: bool,
}

/// Exact v3 dimensions from `src/cdModel.js` lines 421-425 & 582-588
pub const CASE_GROUP_SCALE: f32 = 0.84;
pub const CASE_WIDTH: f32 = 3.80;
pub const CASE_HEIGHT: f32 = 3.80;
pub const CASE_DEPTH: f32 = 0.30;
pub const WALL_THICK: f32 = 0.055;
pub const EDGE_FILLET_R: f32 = 0.012;

pub const DISC_R0_HOLE: f32 = 0.115;
pub const DISC_R1_HUB: f32 = 0.250;
pub const DISC_R2_LABEL: f32 = 1.745;
pub const DISC_R3_OUTER: f32 = 1.800;
pub const DISC_THICKNESS: f32 = 0.075;
pub const DISC_SEGMENTS: u32 = 256;

pub const LID_HINGE_PIVOT: [f32; 3] = [-CASE_WIDTH * 0.5, 0.0, CASE_DEPTH * 0.5];

pub fn build_complete_cd_jewel_case_and_disc() -> Vec<CdSubMesh> {
    let mut meshes = Vec::with_capacity(26);

    // 0. Soft Gaussian Contact Shadow Plane under the jewel case
    meshes.push(build_contact_shadow_plane(4.8, 1.4, -2.08));

    // =========================================================================
    // A. Back Tray (`backTrayMesh`): Frosted translucent acrylic (NO barcode inside!)
    // =========================================================================
    meshes.push(build_rounded_box_mesh(
        CdPartId::BackTray,
        CdNodeGroup::CaseBody,
        CdMaterialPass::FrostedTrayAcrylic,
        CASE_WIDTH - WALL_THICK * 2.0,
        CASE_HEIGHT - WALL_THICK * 2.0,
        WALL_THICK,
        0.003,
        1,
        [0.0, 0.0, -CASE_DEPTH * 0.5 + WALL_THICK * 0.5],
        false,
        true,
    ));

    // =========================================================================
    // A2. Back Printed Inlay Card (`backInlayMesh`): Backside only (`rotY = PI`)
    // =========================================================================
    meshes.push(build_back_inlay_plane(
        CASE_WIDTH - 0.06,
        CASE_HEIGHT - 0.06,
        -CASE_DEPTH * 0.5 - 0.003,
    ));

    // =========================================================================
    // B. Four Rounded Injection-Molded Side Walls (`edgeR = 0.012`)
    // =========================================================================
    let back_depth = CASE_DEPTH - WALL_THICK;
    let side_z = -CASE_DEPTH * 0.5 + back_depth * 0.5;

    meshes.push(build_rounded_box_mesh(
        CdPartId::SideWallLeft,
        CdNodeGroup::CaseBody,
        CdMaterialPass::FrostedTrayAcrylic,
        WALL_THICK,
        CASE_HEIGHT,
        back_depth,
        EDGE_FILLET_R,
        3,
        [-CASE_WIDTH * 0.5 + WALL_THICK * 0.5, 0.0, side_z],
        false,
        true,
    ));
    meshes.push(build_rounded_box_mesh(
        CdPartId::SideWallRight,
        CdNodeGroup::CaseBody,
        CdMaterialPass::FrostedTrayAcrylic,
        WALL_THICK,
        CASE_HEIGHT,
        back_depth,
        EDGE_FILLET_R,
        3,
        [CASE_WIDTH * 0.5 - WALL_THICK * 0.5, 0.0, side_z],
        false,
        true,
    ));
    meshes.push(build_rounded_box_mesh(
        CdPartId::SideWallTop,
        CdNodeGroup::CaseBody,
        CdMaterialPass::FrostedTrayAcrylic,
        CASE_WIDTH - WALL_THICK * 2.0,
        WALL_THICK,
        back_depth,
        EDGE_FILLET_R,
        3,
        [0.0, CASE_HEIGHT * 0.5 - WALL_THICK * 0.5, side_z],
        false,
        true,
    ));
    meshes.push(build_rounded_box_mesh(
        CdPartId::SideWallBottom,
        CdNodeGroup::CaseBody,
        CdMaterialPass::FrostedTrayAcrylic,
        CASE_WIDTH - WALL_THICK * 2.0,
        WALL_THICK,
        back_depth,
        EDGE_FILLET_R,
        3,
        [0.0, -CASE_HEIGHT * 0.5 + WALL_THICK * 0.5, side_z],
        false,
        true,
    ));

    // =========================================================================
    // C. Center Spindle Tooth Hub (`hubMesh` + `hubInnerPin`)
    // =========================================================================
    meshes.push(build_z_cylinder_mesh(
        CdPartId::SpindleHubOuter,
        CdNodeGroup::CaseBody,
        CdMaterialPass::SpindleHubPlastic,
        0.105,
        0.115,
        0.075,
        32,
        false,
        [0.0, 0.0, -CASE_DEPTH * 0.5 + WALL_THICK + 0.038],
    ));
    meshes.push(build_z_cylinder_mesh(
        CdPartId::SpindleHubInnerPin,
        CdNodeGroup::CaseBody,
        CdMaterialPass::SpindleHubChromePin,
        0.048,
        0.048,
        0.095,
        24,
        false,
        [0.0, 0.0, -CASE_DEPTH * 0.5 + WALL_THICK + 0.046],
    ));

    // =========================================================================
    // D. Front Lid Hinge Assembly (`caseLidHinge`)
    //    Outer front face = Album Cover (`BookletFront` at z = +0.003, facing +Z outside)
    //    Inner lid & inner booklet = 20% transparent PMMA acrylic
    // =========================================================================
    let booklet_w = CASE_WIDTH * 0.968;
    let booklet_h = CASE_HEIGHT * 0.968;
    meshes.push(build_booklet_plane(
        CdPartId::BookletFront,
        booklet_w,
        booklet_h,
        [CASE_WIDTH * 0.5, 0.0, 0.004],
        false,
    ));
    meshes.push(build_booklet_plane(
        CdPartId::BookletBack,
        booklet_w,
        booklet_h,
        [CASE_WIDTH * 0.5, 0.0, -WALL_THICK - 0.004],
        true,
    ));

    //=========================================================================
    // E. 6-Layer Composite CD Disc (`buildCDDisc`)
    //=========================================================================
    // Layer 0: Metallic Titanium-Silver Substrate (R0..R3 @ z = 0.0)
    meshes.push(build_standard_ring_mesh(
        CdPartId::DiscMetallicSubstrate,
        CdNodeGroup::DiscAssembly,
        CdMaterialPass::TitaniumSilverSubstrate,
        DISC_R0_HOLE,
        DISC_R3_OUTER,
        DISC_SEGMENTS,
        0.0,
        false,
        true,
        true,
    ));

    // Layer 5: Metallic Outer Cylinder Wall
    meshes.push(build_z_cylinder_mesh(
        CdPartId::DiscMetallicOuterWall,
        CdNodeGroup::DiscAssembly,
        CdMaterialPass::TitaniumSilverSubstrate,
        DISC_R3_OUTER,
        DISC_R3_OUTER,
        DISC_THICKNESS,
        DISC_SEGMENTS,
        true,
        [0.0, 0.0, 0.0],
    ));

    // Layer 4: Backside Holographic Diffraction Grating (R1..R3 @ z = -cdThickness/2 - 0.002, rotY = PI)
    meshes.push(build_standard_ring_mesh(
        CdPartId::DiscDiffractionBackside,
        CdNodeGroup::DiscAssembly,
        CdMaterialPass::HolographicDiffraction,
        DISC_R1_HUB,
        DISC_R3_OUTER,
        DISC_SEGMENTS,
        -DISC_THICKNESS * 0.5 - 0.002,
        true,
        false,
        true,
    ));

    // Layer 2: Front Radial-UV Printed Album Cover Label (R1..R2 @ z = +cdThickness/2 + 0.002)
    meshes.push(build_ring_with_radial_uv(
        CdPartId::DiscAlbumLabelRing,
        CdNodeGroup::DiscAssembly,
        CdMaterialPass::DiscPrintedLabel,
        DISC_R1_HUB,
        DISC_R2_LABEL,
        DISC_SEGMENTS,
        DISC_THICKNESS * 0.5 + 0.002,
        true,
    ));

    // Layer 1b & 1d: Micro Silver Clamping Rings
    meshes.push(build_standard_ring_mesh(
        CdPartId::DiscSilverClampInner,
        CdNodeGroup::DiscAssembly,
        CdMaterialPass::SpindleHubChromePin,
        0.138,
        0.143,
        128,
        DISC_THICKNESS * 0.5 + 0.0022,
        false,
        true,
        true,
    ));
    meshes.push(build_standard_ring_mesh(
        CdPartId::DiscSilverClampOuter,
        CdNodeGroup::DiscAssembly,
        CdMaterialPass::SpindleHubChromePin,
        0.244,
        0.249,
        128,
        DISC_THICKNESS * 0.5 + 0.0022,
        false,
        true,
        true,
    ));

    // Layer 1a: Clear Polycarbonate Center Clamping Ring (R0..R1)
    meshes.push(build_standard_ring_mesh(
        CdPartId::DiscClearHubRing,
        CdNodeGroup::DiscAssembly,
        CdMaterialPass::ClearPolycarbonateHub,
        DISC_R0_HOLE,
        DISC_R1_HUB,
        128,
        DISC_THICKNESS * 0.5 + 0.001,
        false,
        true,
        false,
    ));

    // Layer 1c: Custom Hub Laser Engraving Ring (0.165..0.235)
    meshes.push(build_ring_with_radial_uv(
        CdPartId::DiscLaserEngravingRing,
        CdNodeGroup::DiscAssembly,
        CdMaterialPass::LaserEngravedRing,
        0.165,
        0.235,
        128,
        DISC_THICKNESS * 0.5 + 0.0025,
        false,
    ));

    // Layer 3: Frosted Polycarbonate Outer Protective Rim (R2..R3)
    meshes.push(build_standard_ring_mesh(
        CdPartId::DiscFrostedOuterRim,
        CdNodeGroup::DiscAssembly,
        CdMaterialPass::ClearPolycarbonateHub,
        DISC_R2_LABEL,
        DISC_R3_OUTER,
        DISC_SEGMENTS,
        DISC_THICKNESS * 0.5 + 0.0025,
        false,
        true,
        false,
    ));

    // Finally render Clear PMMA Acrylic Front Lid & 4 Booklet Stopper Tabs (transparent pass, depth_write = false)
    let tab_coords = [
        (CdPartId::StopperTabTopLeft, CASE_WIDTH * 0.5 - 0.95, CASE_HEIGHT * 0.5 - 0.045),
        (CdPartId::StopperTabTopRight, CASE_WIDTH * 0.5 + 0.95, CASE_HEIGHT * 0.5 - 0.045),
        (CdPartId::StopperTabBottomLeft, CASE_WIDTH * 0.5 - 0.95, -CASE_HEIGHT * 0.5 + 0.045),
        (CdPartId::StopperTabBottomRight, CASE_WIDTH * 0.5 + 0.95, -CASE_HEIGHT * 0.5 + 0.045),
    ];
    for (part_id, tx, ty) in tab_coords {
        meshes.push(build_rounded_box_mesh(
            part_id,
            CdNodeGroup::LidHinge,
            CdMaterialPass::ClearPmmaAcrylic,
            0.28,
            0.06,
            0.035,
            0.004,
            1,
            [tx, ty, -WALL_THICK - 0.012],
            true,
            false,
        ));
    }

    meshes.push(build_rounded_box_mesh(
        CdPartId::FrontLidAcrylic,
        CdNodeGroup::LidHinge,
        CdMaterialPass::ClearPmmaAcrylic,
        CASE_WIDTH,
        CASE_HEIGHT,
        WALL_THICK,
        0.008,
        2,
        [CASE_WIDTH * 0.5, 0.0, -WALL_THICK * 0.5],
        true,
        false,
    ));

    meshes
}

/// 1:1 port of `createRingWithRadialUV(innerRadius, outerRadius, thetaSegments)` (`cdModel.js` lines 3022-3044)
pub fn build_ring_with_radial_uv(
    part_id: CdPartId,
    group: CdNodeGroup,
    material: CdMaterialPass,
    inner_radius: f32,
    outer_radius: f32,
    theta_segments: u32,
    z_offset: f32,
    depth_write: bool,
) -> CdSubMesh {
    let mut vertices = Vec::with_capacity(((theta_segments + 1) * 2) as usize);
    let mut indices = Vec::with_capacity((theta_segments * 6) as usize);

    for i in 0..=theta_segments {
        let theta = (i as f32 / theta_segments as f32) * TAU;
        let cos_t = theta.cos();
        let sin_t = theta.sin();

        let x_in = inner_radius * cos_t;
        let y_in = inner_radius * sin_t;
        let u_in = 0.5 + (x_in / (outer_radius * 2.0));
        let v_in = 0.5 - (y_in / (outer_radius * 2.0));
        vertices.push(CdVertex {
            position: [x_in, y_in, z_offset],
            normal: [0.0, 0.0, 1.0],
            uv: [u_in, v_in],
        });

        let x_out = outer_radius * cos_t;
        let y_out = outer_radius * sin_t;
        let u_out = 0.5 + (x_out / (outer_radius * 2.0));
        let v_out = 0.5 - (y_out / (outer_radius * 2.0));
        vertices.push(CdVertex {
            position: [x_out, y_out, z_offset],
            normal: [0.0, 0.0, 1.0],
            uv: [u_out, v_out],
        });
    }

    for i in 0..theta_segments {
        let b = i * 2;
        indices.extend_from_slice(&[b, b + 1, b + 2, b + 1, b + 3, b + 2]);
    }

    CdSubMesh {
        part_id,
        group,
        material,
        vertices,
        indices,
        double_sided: false,
        depth_write,
    }
}

pub fn build_standard_ring_mesh(
    part_id: CdPartId,
    group: CdNodeGroup,
    material: CdMaterialPass,
    inner_radius: f32,
    outer_radius: f32,
    theta_segments: u32,
    z_offset: f32,
    flip_backside: bool,
    double_sided: bool,
    depth_write: bool,
) -> CdSubMesh {
    let mut vertices = Vec::with_capacity(((theta_segments + 1) * 2) as usize);
    let mut indices = Vec::with_capacity((theta_segments * 6) as usize);
    let nz = if flip_backside { -1.0 } else { 1.0 };

    for i in 0..=theta_segments {
        let theta = (i as f32 / theta_segments as f32) * TAU;
        let cos_t = theta.cos();
        let sin_t = theta.sin();

        for &r in &[inner_radius, outer_radius] {
            let x = if flip_backside { -r * cos_t } else { r * cos_t };
            let y = r * sin_t;
            let u = (r * cos_t / outer_radius + 1.0) * 0.5;
            let v = (r * sin_t / outer_radius + 1.0) * 0.5;
            vertices.push(CdVertex {
                position: [x, y, z_offset],
                normal: [0.0, 0.0, nz],
                uv: [u, v],
            });
        }
    }

    for i in 0..theta_segments {
        let b = i * 2;
        indices.extend_from_slice(&[b, b + 1, b + 2, b + 1, b + 3, b + 2]);
    }

    CdSubMesh {
        part_id,
        group,
        material,
        vertices,
        indices,
        double_sided,
        depth_write,
    }
}

pub fn build_z_cylinder_mesh(
    part_id: CdPartId,
    group: CdNodeGroup,
    material: CdMaterialPass,
    radius_top: f32,
    radius_bottom: f32,
    depth: f32,
    radial_segments: u32,
    open_ended: bool,
    offset: [f32; 3],
) -> CdSubMesh {
    let mut vertices = Vec::new();
    let mut indices = Vec::new();
    let half_d = depth * 0.5;

    for i in 0..=radial_segments {
        let u = i as f32 / radial_segments as f32;
        let theta = u * TAU;
        let cos_t = theta.cos();
        let sin_t = theta.sin();

        vertices.push(CdVertex {
            position: [offset[0] + radius_top * cos_t, offset[1] + radius_top * sin_t, offset[2] + half_d],
            normal: [cos_t, sin_t, 0.0],
            uv: [u, 0.0],
        });
        vertices.push(CdVertex {
            position: [offset[0] + radius_bottom * cos_t, offset[1] + radius_bottom * sin_t, offset[2] - half_d],
            normal: [cos_t, sin_t, 0.0],
            uv: [u, 1.0],
        });
    }

    for i in 0..radial_segments {
        let b = i * 2;
        indices.extend_from_slice(&[b, b + 1, b + 2, b + 1, b + 3, b + 2]);
    }

    if !open_ended {
        let front_center_idx = vertices.len() as u32;
        vertices.push(CdVertex {
            position: [offset[0], offset[1], offset[2] + half_d],
            normal: [0.0, 0.0, 1.0],
            uv: [0.5, 0.5],
        });
        for i in 0..=radial_segments {
            let theta = (i as f32 / radial_segments as f32) * TAU;
            let (c, s) = (theta.cos(), theta.sin());
            vertices.push(CdVertex {
                position: [offset[0] + radius_top * c, offset[1] + radius_top * s, offset[2] + half_d],
                normal: [0.0, 0.0, 1.0],
                uv: [0.5 + 0.5 * c, 0.5 - 0.5 * s],
            });
        }
        for i in 0..radial_segments {
            indices.extend_from_slice(&[front_center_idx, front_center_idx + 1 + i, front_center_idx + 2 + i]);
        }
    }

    CdSubMesh {
        part_id,
        group,
        material,
        vertices,
        indices,
        double_sided: open_ended,
        depth_write: true,
    }
}

pub fn build_rounded_box_mesh(
    part_id: CdPartId,
    group: CdNodeGroup,
    material: CdMaterialPass,
    width: f32,
    height: f32,
    depth: f32,
    radius: f32,
    smooth_steps: u32,
    offset: [f32; 3],
    double_sided: bool,
    depth_write: bool,
) -> CdSubMesh {
    let r = radius.min(width * 0.25).min(height * 0.25).min(depth * 0.25);
    let steps = smooth_steps.max(1) * 2;
    let mut vertices = Vec::new();
    let mut indices = Vec::new();

    let hw = width * 0.5 - r;
    let hh = height * 0.5 - r;
    let hd = depth * 0.5 - r;

    let project_rounded = |nx: f32, ny: f32, nz: f32| -> CdVertex {
        let sx = if nx >= 0.0 { 1.0 } else { -1.0 };
        let sy = if ny >= 0.0 { 1.0 } else { -1.0 };
        let sz = if nz >= 0.0 { 1.0 } else { -1.0 };
        let len = (nx * nx + ny * ny + nz * nz).sqrt().max(1e-5);
        let dir = [nx / len, ny / len, nz / len];
        let pos = [
            offset[0] + sx * hw + dir[0] * r,
            offset[1] + sy * hh + dir[1] * r,
            offset[2] + sz * hd + dir[2] * r,
        ];
        CdVertex {
            position: pos,
            normal: dir,
            uv: [(dir[0] + 1.0) * 0.5, (dir[1] + 1.0) * 0.5],
        }
    };

    // Counter-clockwise face definitions viewed from outside
    let faces: [([f32; 3], [f32; 3], [f32; 3]); 6] = [
        ([0.0, 0.0, 1.0], [1.0, 0.0, 0.0], [0.0, 1.0, 0.0]),   // +Z
        ([0.0, 0.0, -1.0], [-1.0, 0.0, 0.0], [0.0, 1.0, 0.0]), // -Z
        ([1.0, 0.0, 0.0], [0.0, 0.0, -1.0], [0.0, 1.0, 0.0]),  // +X
        ([-1.0, 0.0, 0.0], [0.0, 0.0, 1.0], [0.0, 1.0, 0.0]),  // -X
        ([0.0, 1.0, 0.0], [1.0, 0.0, 0.0], [0.0, 0.0, -1.0]),  // +Y
        ([0.0, -1.0, 0.0], [1.0, 0.0, 0.0], [0.0, 0.0, 1.0]),  // -Y
    ];

    for (n, u_axis, v_axis) in faces {
        let base_idx = vertices.len() as u32;
        for iy in 0..=steps {
            let ty = (iy as f32 / steps as f32) * 2.0 - 1.0;
            for ix in 0..=steps {
                let tx = (ix as f32 / steps as f32) * 2.0 - 1.0;
                let nx = n[0] + u_axis[0] * tx + v_axis[0] * ty;
                let ny = n[1] + u_axis[1] * tx + v_axis[1] * ty;
                let nz = n[2] + u_axis[2] * tx + v_axis[2] * ty;
                vertices.push(project_rounded(nx, ny, nz));
            }
        }
        let stride = steps + 1;
        for iy in 0..steps {
            for ix in 0..steps {
                let i0 = base_idx + iy * stride + ix;
                let i1 = i0 + 1;
                let i2 = i0 + stride;
                let i3 = i2 + 1;
                indices.extend_from_slice(&[i0, i1, i2, i1, i3, i2]);
            }
        }
    }

    CdSubMesh {
        part_id,
        group,
        material,
        vertices,
        indices,
        double_sided,
        depth_write,
    }
}

fn build_back_inlay_plane(width: f32, height: f32, z: f32) -> CdSubMesh {
    let hw = width * 0.5;
    let hh = height * 0.5;
    let vertices = vec![
        CdVertex { position: [hw, -hh, z], normal: [0.0, 0.0, -1.0], uv: [0.0, 1.0] },
        CdVertex { position: [-hw, -hh, z], normal: [0.0, 0.0, -1.0], uv: [1.0, 1.0] },
        CdVertex { position: [-hw, hh, z], normal: [0.0, 0.0, -1.0], uv: [1.0, 0.0] },
        CdVertex { position: [hw, hh, z], normal: [0.0, 0.0, -1.0], uv: [0.0, 0.0] },
    ];
    let indices = vec![0, 1, 2, 0, 2, 3];
    CdSubMesh {
        part_id: CdPartId::BackInlayCard,
        group: CdNodeGroup::CaseBody,
        material: CdMaterialPass::BackInlayPrintedCard,
        vertices,
        indices,
        double_sided: false,
        depth_write: true,
    }
}

fn build_booklet_plane(
    part_id: CdPartId,
    width: f32,
    height: f32,
    offset: [f32; 3],
    flip_back: bool,
) -> CdSubMesh {
    let hw = width * 0.5;
    let hh = height * 0.5;
    let (ox, oy, oz) = (offset[0], offset[1], offset[2]);
    let vertices = if !flip_back {
        vec![
            CdVertex { position: [ox - hw, oy - hh, oz], normal: [0.0, 0.0, 1.0], uv: [0.0, 1.0] },
            CdVertex { position: [ox + hw, oy - hh, oz], normal: [0.0, 0.0, 1.0], uv: [1.0, 1.0] },
            CdVertex { position: [ox + hw, oy + hh, oz], normal: [0.0, 0.0, 1.0], uv: [1.0, 0.0] },
            CdVertex { position: [ox - hw, oy + hh, oz], normal: [0.0, 0.0, 1.0], uv: [0.0, 0.0] },
        ]
    } else {
        vec![
            CdVertex { position: [ox + hw, oy - hh, oz], normal: [0.0, 0.0, -1.0], uv: [0.0, 1.0] },
            CdVertex { position: [ox - hw, oy - hh, oz], normal: [0.0, 0.0, -1.0], uv: [1.0, 1.0] },
            CdVertex { position: [ox - hw, oy + hh, oz], normal: [0.0, 0.0, -1.0], uv: [1.0, 0.0] },
            CdVertex { position: [ox + hw, oy + hh, oz], normal: [0.0, 0.0, -1.0], uv: [0.0, 0.0] },
        ]
    };
    let indices = vec![0, 1, 2, 0, 2, 3];
    CdSubMesh {
        part_id,
        group: CdNodeGroup::LidHinge,
        material: CdMaterialPass::GlossyCoatedBooklet,
        vertices,
        indices,
        double_sided: false,
        depth_write: true,
    }
}

fn build_contact_shadow_plane(width: f32, depth: f32, y_pos: f32) -> CdSubMesh {
    let hw = width * 0.5;
    let hd = depth * 0.5;
    let vertices = vec![
        CdVertex { position: [-hw, y_pos, hd], normal: [0.0, 1.0, 0.0], uv: [0.0, 1.0] },
        CdVertex { position: [hw, y_pos, hd], normal: [0.0, 1.0, 0.0], uv: [1.0, 1.0] },
        CdVertex { position: [hw, y_pos, -hd], normal: [0.0, 1.0, 0.0], uv: [1.0, 0.0] },
        CdVertex { position: [-hw, y_pos, -hd], normal: [0.0, 1.0, 0.0], uv: [0.0, 0.0] },
    ];
    let indices = vec![0, 1, 2, 0, 2, 3];
    CdSubMesh {
        part_id: CdPartId::ContactShadowPlane,
        group: CdNodeGroup::StageShadow,
        material: CdMaterialPass::ContactShadow,
        vertices,
        indices,
        double_sided: true,
        depth_write: false,
    }
}

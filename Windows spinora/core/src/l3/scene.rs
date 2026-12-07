use super::cassette_geometry::{
    CASS_MM, CASSETTE_HEIGHT_UNITS, CASSETTE_LEFT_REEL, CASSETTE_LEFT_ROLLER, CASSETTE_RIGHT_REEL,
    CASSETTE_RIGHT_ROLLER, CASSETTE_WIDTH_UNITS, GUIDE_ROLLER_RADIUS_MM, REEL_LEFT_PACK_RADIUS_MM,
    REEL_RIGHT_PACK_RADIUS_MM, build_complete_cassette,
};
use super::cd_ceremony_and_handson::CdStageController;
use super::cd_geometry::{
    CdMaterialPass, CdNodeGroup, CdSubMesh, CdVertex, build_complete_cd_jewel_case_and_disc,
};
use super::cd_textures::{
    CdInlayMetadata, create_cd_back_inlay_texture, create_contact_shadow_texture,
    create_laser_engraving_texture, create_radial_rainbow_texture,
};
use super::geometry::{MeshData, MeshVertex, build_box, build_ring_disc};
use super::gramophone_geometry::{
    GRAMO_PLATTER_CENTER, GRAMO_TONEARM_PIVOT, build_complete_gramophone,
};
use super::palette::{ExtractedPalette, extract_palette_from_rgba};
use super::spring::DampedSpring;
use super::vinyl_geometry::{
    VINYL_DUST_COVER_HINGE, VINYL_PLATTER_CENTER, VINYL_TONEARM_PIVOT,
    build_complete_vinyl_turntable,
};
use crate::l2::gpu::GpuContext;
use bytemuck::{Pod, Zeroable};
use glam::{Mat4, Vec3};
use wgpu::util::DeviceExt;

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
#[repr(u32)]
pub enum CarrierMode {
    Cd = 0,
    Vinyl = 1,
    Phonograph = 2,
    Cassette = 3,
    DynamicCover = 4,
}

impl CarrierMode {
    pub fn from_u32(v: u32) -> Self {
        match v {
            1 => Self::Vinyl,
            2 => Self::Phonograph,
            3 => Self::Cassette,
            4 => Self::DynamicCover,
            _ => Self::Cd,
        }
    }
}

#[repr(C)]
#[derive(Copy, Clone, Pod, Zeroable)]
struct CarrierUniforms {
    mvp: [[f32; 4]; 4],
    model: [[f32; 4]; 4],
    camera_pos: [f32; 4],
    light_dir: [f32; 4],
    tint_color: [f32; 4],
    material_params: [f32; 4],
    flags: [f32; 4],
    _pad: [u8; 64],
}

#[repr(C)]
#[derive(Copy, Clone, Pod, Zeroable)]
struct DynUniforms {
    params: [f32; 4],
    primary_color: [f32; 4],
    accent_color: [f32; 4],
}

#[repr(C)]
#[derive(Copy, Clone, Pod, Zeroable)]
struct AmbientUniforms {
    primary: [f32; 4],
    secondary: [f32; 4],
    accent: [f32; 4],
    params: [f32; 4],
}

#[repr(C)]
#[derive(Copy, Clone, Pod, Zeroable)]
struct CdDrawUniforms {
    mvp: [[f32; 4]; 4],
    model: [[f32; 4]; 4],
    camera_pos: [f32; 4],
    anim_params: [f32; 4],
    album_tint_color: [f32; 4],
    hub_plastic_color: [f32; 4],
    material_params: [f32; 4],
    optical_params: [f32; 4],
    _pad: [u8; 32],
}

struct CdGpuMesh {
    vb: wgpu::Buffer,
    ib: wgpu::Buffer,
    index_count: u32,
    part_id: crate::l3::cd_geometry::CdPartId,
    group: CdNodeGroup,
    material: CdMaterialPass,
    double_sided: bool,
    depth_write: bool,
}

impl CdGpuMesh {
    fn from_submesh(device: &wgpu::Device, idx: usize, sub: &CdSubMesh) -> Self {
        let vb = device.create_buffer_init(&wgpu::util::BufferInitDescriptor {
            label: Some(&format!("cd-submesh-{idx}-vb")),
            contents: bytemuck::cast_slice(&sub.vertices),
            usage: wgpu::BufferUsages::VERTEX,
        });
        let ib = device.create_buffer_init(&wgpu::util::BufferInitDescriptor {
            label: Some(&format!("cd-submesh-{idx}-ib")),
            contents: bytemuck::cast_slice(&sub.indices),
            usage: wgpu::BufferUsages::INDEX,
        });
        Self {
            vb,
            ib,
            index_count: sub.indices.len() as u32,
            part_id: sub.part_id,
            group: sub.group,
            material: sub.material,
            double_sided: sub.double_sided,
            depth_write: sub.depth_write,
        }
    }
}

const MAX_CD_DRAWS: usize = 32;

struct GpuMesh {
    vb: wgpu::Buffer,
    ib: wgpu::Buffer,
    index_count: u32,
}

impl GpuMesh {
    fn from_data(device: &wgpu::Device, label: &str, data: &MeshData) -> Self {
        let vb = device.create_buffer_init(&wgpu::util::BufferInitDescriptor {
            label: Some(&format!("{label}-vb")),
            contents: bytemuck::cast_slice(&data.vertices),
            usage: wgpu::BufferUsages::VERTEX,
        });
        let ib = device.create_buffer_init(&wgpu::util::BufferInitDescriptor {
            label: Some(&format!("{label}-ib")),
            contents: bytemuck::cast_slice(&data.indices),
            usage: wgpu::BufferUsages::INDEX,
        });
        Self {
            vb,
            ib,
            index_count: data.indices.len() as u32,
        }
    }
}

const MAX_DRAWS: usize = 64;
const UNIFORM_STRIDE: usize = 256;

pub struct L3Scene {
    pub mode: CarrierMode,
    pub palette: ExtractedPalette,
    pub is_playing: bool,
    pub time_secs: f32,
    pub rot_x: DampedSpring,
    pub rot_y: DampedSpring,
    pub zoom: DampedSpring,
    pub lid_open: DampedSpring,
    pub vinyl_cover_open: DampedSpring,
    pub cassette_open: DampedSpring,
    pub cassette_cover_press: DampedSpring,
    pub cassette_style: u32,
    pub cassette_pressed_part: u8,
    pub cassette_manual_spin: f32,
    pub cassette_reel_vel: f32,
    pub card_world_pos: [f32; 2],
    pub card_world_size: [f32; 2],
    pub tonearm_angle: DampedSpring,
    pub disc_spin_rad: f32,
    pub pointer_xy: [f32; 2],
    pub stage_ndc_offset: [f32; 2],
    pub stage_scale: f32,
    pub cd_ctrl: CdStageController,
    pub cd_inlay_meta: CdInlayMetadata,
    last_artwork_rgba: Option<(Vec<u8>, u32, u32)>,
    orbit_dragging: bool,
    orbit_drag_dist: f32,

    carrier_pipeline: wgpu::RenderPipeline,
    carrier_trans_pipeline: wgpu::RenderPipeline,
    cd_opaque_cull_pipeline: wgpu::RenderPipeline,
    cd_opaque_twoside_pipeline: wgpu::RenderPipeline,
    cd_trans_twoside_pipeline: wgpu::RenderPipeline,
    cd_ub: wgpu::Buffer,
    cd_bgl: wgpu::BindGroupLayout,
    cd_bg: wgpu::BindGroup,
    cd_back_inlay_tex: wgpu::Texture,
    cd_back_inlay_view: wgpu::TextureView,
    cd_rainbow_tex: wgpu::Texture,
    cd_rainbow_view: wgpu::TextureView,
    cd_engraving_tex: wgpu::Texture,
    cd_engraving_view: wgpu::TextureView,
    cd_shadow_tex: wgpu::Texture,
    cd_shadow_view: wgpu::TextureView,
    cd_meshes: Vec<CdGpuMesh>,
    dyn_pipeline: wgpu::RenderPipeline,
    ambient_pipeline: wgpu::RenderPipeline,
    carrier_ub: wgpu::Buffer,
    carrier_bgl: wgpu::BindGroupLayout,
    carrier_bg: wgpu::BindGroup,
    cass_back_bg: wgpu::BindGroup,
    dyn_ub: wgpu::Buffer,
    dyn_bgl: wgpu::BindGroupLayout,
    dyn_bg: wgpu::BindGroup,
    ambient_ub: wgpu::Buffer,
    ambient_bg: wgpu::BindGroup,
    artwork_tex: wgpu::Texture,
    artwork_view: wgpu::TextureView,
    cass_back_tex: wgpu::Texture,
    cass_back_view: wgpu::TextureView,
    sampler: wgpu::Sampler,
    depth_tex: wgpu::Texture,
    depth_view: wgpu::TextureView,
    msaa_tex: wgpu::Texture,
    msaa_view: wgpu::TextureView,
    target_format: wgpu::TextureFormat,
    depth_size: (u32, u32),

    mesh_cd_tray: GpuMesh,
    mesh_cd_spine: GpuMesh,
    mesh_cd_cover: GpuMesh,
    mesh_cd_lid: GpuMesh,
    mesh_cd_disc: GpuMesh,
    mesh_cd_label: GpuMesh,
    mesh_vinyl_deck: GpuMesh,
    mesh_vinyl_chassis_dark: GpuMesh,
    mesh_vinyl_silver: GpuMesh,
    mesh_vinyl_chrome: GpuMesh,
    mesh_vinyl_gold: GpuMesh,
    mesh_vinyl_led_red: GpuMesh,
    mesh_vinyl_led_green: GpuMesh,
    mesh_vinyl_led_warm: GpuMesh,
    mesh_vinyl_platter: GpuMesh,
    mesh_vinyl_mat: GpuMesh,
    mesh_vinyl_disc: GpuMesh,
    mesh_vinyl_label: GpuMesh,
    mesh_vinyl_arm_chrome: GpuMesh,
    mesh_vinyl_arm_dark: GpuMesh,
    mesh_vinyl_cartridge: GpuMesh,
    mesh_vinyl_dust_cover: GpuMesh,
    mesh_vinyl_dust_hw: GpuMesh,
    mesh_gramo_cabinet: GpuMesh,
    mesh_gramo_crank_grip: GpuMesh,
    mesh_gramo_bracket: GpuMesh,
    mesh_gramo_brass: GpuMesh,
    mesh_gramo_chrome: GpuMesh,
    mesh_gramo_horn_outer: GpuMesh,
    mesh_gramo_horn_inner: GpuMesh,
    mesh_gramo_platter: GpuMesh,
    mesh_gramo_felt: GpuMesh,
    mesh_gramo_disc: GpuMesh,
    mesh_gramo_label: GpuMesh,
    mesh_gramo_tonearm: GpuMesh,
    mesh_gramo_mica: GpuMesh,
    mesh_cass_skeleton: GpuMesh,
    mesh_cass_fasteners: GpuMesh,
    mesh_cass_dark: GpuMesh,
    mesh_cass_pins_chrome: GpuMesh,
    mesh_cass_copper: GpuMesh,
    mesh_cass_felt: GpuMesh,
    mesh_cass_tape_path: GpuMesh,
    mesh_cass_shell_rear: GpuMesh,
    mesh_cass_shell_front: GpuMesh,
    mesh_cass_cover_front: GpuMesh,
    mesh_cass_back_card: GpuMesh,
    mesh_cass_flange: GpuMesh,
    mesh_cass_hub: GpuMesh,
    mesh_cass_clamp: GpuMesh,
    mesh_cass_pack_l: GpuMesh,
    mesh_cass_pack_r: GpuMesh,
    mesh_cass_roller: GpuMesh,
}

impl L3Scene {
    pub fn new(gpu: &GpuContext, target_format: wgpu::TextureFormat, width: u32, height: u32) -> Self {
        let sampler = gpu.device.create_sampler(&wgpu::SamplerDescriptor {
            label: Some("spinora-l3-sampler"),
            mag_filter: wgpu::FilterMode::Linear,
            min_filter: wgpu::FilterMode::Linear,
            mipmap_filter: wgpu::FilterMode::Linear,
            anisotropy_clamp: 16,
            ..Default::default()
        });

        let (artwork_tex, artwork_view) = Self::create_default_artwork(&gpu.device, &gpu.queue);
        let (cass_back_tex, cass_back_view) = Self::create_default_cassette_back(&gpu.device, &gpu.queue);

        let carrier_bgl = gpu.device.create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
            label: Some("spinora-l3-carrier-bgl"),
            entries: &[
                wgpu::BindGroupLayoutEntry {
                    binding: 0,
                    visibility: wgpu::ShaderStages::VERTEX_FRAGMENT,
                    ty: wgpu::BindingType::Buffer {
                        ty: wgpu::BufferBindingType::Uniform,
                        has_dynamic_offset: true,
                        min_binding_size: wgpu::BufferSize::new(std::mem::size_of::<CarrierUniforms>() as u64),
                    },
                    count: None,
                },
                wgpu::BindGroupLayoutEntry {
                    binding: 1,
                    visibility: wgpu::ShaderStages::FRAGMENT,
                    ty: wgpu::BindingType::Texture {
                        sample_type: wgpu::TextureSampleType::Float { filterable: true },
                        view_dimension: wgpu::TextureViewDimension::D2,
                        multisampled: false,
                    },
                    count: None,
                },
                wgpu::BindGroupLayoutEntry {
                    binding: 2,
                    visibility: wgpu::ShaderStages::FRAGMENT,
                    ty: wgpu::BindingType::Sampler(wgpu::SamplerBindingType::Filtering),
                    count: None,
                },
            ],
        });

        let carrier_ub = gpu.device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("spinora-l3-carrier-ub"),
            size: (MAX_DRAWS * UNIFORM_STRIDE) as u64,
            usage: wgpu::BufferUsages::UNIFORM | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        });

        let carrier_bg = Self::build_carrier_bg(&gpu.device, &carrier_bgl, &carrier_ub, &artwork_view, &sampler);
        let cass_back_bg = Self::build_carrier_bg(&gpu.device, &carrier_bgl, &carrier_ub, &cass_back_view, &sampler);

        let carrier_shader = gpu.device.create_shader_module(wgpu::ShaderModuleDescriptor {
            label: Some("spinora-l3-carriers-shader"),
            source: wgpu::ShaderSource::Wgsl(include_str!("carriers.wgsl").into()),
        });
        let carrier_layout = gpu.device.create_pipeline_layout(&wgpu::PipelineLayoutDescriptor {
            label: Some("spinora-l3-carrier-layout"),
            bind_group_layouts: &[&carrier_bgl],
            push_constant_ranges: &[],
        });

        let build_carrier_pipe = |label: &str, cull: Option<wgpu::Face>, depth_write: bool, cmp: wgpu::CompareFunction| {
            gpu.device.create_render_pipeline(&wgpu::RenderPipelineDescriptor {
                label: Some(label),
                layout: Some(&carrier_layout),
                vertex: wgpu::VertexState {
                    module: &carrier_shader,
                    entry_point: Some("vs_main"),
                    compilation_options: Default::default(),
                    buffers: &[wgpu::VertexBufferLayout {
                        array_stride: std::mem::size_of::<MeshVertex>() as u64,
                        step_mode: wgpu::VertexStepMode::Vertex,
                        attributes: &[
                            wgpu::VertexAttribute { format: wgpu::VertexFormat::Float32x3, offset: 0, shader_location: 0 },
                            wgpu::VertexAttribute { format: wgpu::VertexFormat::Float32x3, offset: 12, shader_location: 1 },
                            wgpu::VertexAttribute { format: wgpu::VertexFormat::Float32x2, offset: 24, shader_location: 2 },
                        ],
                    }],
                },
                fragment: Some(wgpu::FragmentState {
                    module: &carrier_shader,
                    entry_point: Some("fs_main"),
                    compilation_options: Default::default(),
                    targets: &[Some(wgpu::ColorTargetState {
                        format: target_format,
                        blend: Some(wgpu::BlendState::ALPHA_BLENDING),
                        write_mask: wgpu::ColorWrites::ALL,
                    })],
                }),
                primitive: wgpu::PrimitiveState {
                    topology: wgpu::PrimitiveTopology::TriangleList,
                    cull_mode: cull,
                    ..Default::default()
                },
                depth_stencil: Some(wgpu::DepthStencilState {
                    format: wgpu::TextureFormat::Depth32Float,
                    depth_write_enabled: depth_write,
                    depth_compare: cmp,
                    stencil: Default::default(),
                    bias: Default::default(),
                }),
                multisample: wgpu::MultisampleState {
                    count: 4,
                    mask: !0,
                    alpha_to_coverage_enabled: false,
                },
                multiview: None,
                cache: None,
            })
        };

        let carrier_pipeline = build_carrier_pipe(
            "spinora-l3-carrier-pipeline",
            Some(wgpu::Face::Back),
            true,
            wgpu::CompareFunction::Less,
        );
        let carrier_trans_pipeline = build_carrier_pipe(
            "spinora-l3-carrier-trans-pipeline",
            None,
            false,
            wgpu::CompareFunction::LessEqual,
        );

        // Dynamic Cover pipeline (2.5D lightweight WGSL + 17-tap feathering)
        let dyn_bgl = gpu.device.create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
            label: Some("spinora-l3-dyn-bgl"),
            entries: &[
                wgpu::BindGroupLayoutEntry {
                    binding: 0,
                    visibility: wgpu::ShaderStages::FRAGMENT,
                    ty: wgpu::BindingType::Buffer {
                        ty: wgpu::BufferBindingType::Uniform,
                        has_dynamic_offset: false,
                        min_binding_size: None,
                    },
                    count: None,
                },
                wgpu::BindGroupLayoutEntry {
                    binding: 1,
                    visibility: wgpu::ShaderStages::FRAGMENT,
                    ty: wgpu::BindingType::Texture {
                        sample_type: wgpu::TextureSampleType::Float { filterable: true },
                        view_dimension: wgpu::TextureViewDimension::D2,
                        multisampled: false,
                    },
                    count: None,
                },
                wgpu::BindGroupLayoutEntry {
                    binding: 2,
                    visibility: wgpu::ShaderStages::FRAGMENT,
                    ty: wgpu::BindingType::Sampler(wgpu::SamplerBindingType::Filtering),
                    count: None,
                },
            ],
        });

        let dyn_ub = gpu.device.create_buffer_init(&wgpu::util::BufferInitDescriptor {
            label: Some("spinora-l3-dyn-ub"),
            contents: bytemuck::bytes_of(&DynUniforms {
                params: [0.0, 0.0, 0.0, 1.77],
                primary_color: [0.27, 0.36, 0.58, 1.0],
                accent_color: [0.47, 0.35, 0.66, 1.0],
            }),
            usage: wgpu::BufferUsages::UNIFORM | wgpu::BufferUsages::COPY_DST,
        });
        let dyn_bg = Self::build_dyn_bg(&gpu.device, &dyn_bgl, &dyn_ub, &artwork_view, &sampler);
        let dyn_shader = gpu.device.create_shader_module(wgpu::ShaderModuleDescriptor {
            label: Some("spinora-l3-dyn-shader"),
            source: wgpu::ShaderSource::Wgsl(include_str!("dynamic_cover.wgsl").into()),
        });
        let dyn_layout = gpu.device.create_pipeline_layout(&wgpu::PipelineLayoutDescriptor {
            label: Some("spinora-l3-dyn-layout"),
            bind_group_layouts: &[&dyn_bgl],
            push_constant_ranges: &[],
        });
        let dyn_pipeline = gpu.device.create_render_pipeline(&wgpu::RenderPipelineDescriptor {
            label: Some("spinora-l3-dyn-pipeline"),
            layout: Some(&dyn_layout),
            vertex: wgpu::VertexState {
                module: &dyn_shader,
                entry_point: Some("vs_main"),
                compilation_options: Default::default(),
                buffers: &[],
            },
            fragment: Some(wgpu::FragmentState {
                module: &dyn_shader,
                entry_point: Some("fs_main"),
                compilation_options: Default::default(),
                targets: &[Some(wgpu::ColorTargetState {
                    format: target_format,
                    blend: Some(wgpu::BlendState::REPLACE),
                    write_mask: wgpu::ColorWrites::ALL,
                })],
            }),
            primitive: Default::default(),
            depth_stencil: None,
            multisample: Default::default(),
            multiview: None,
            cache: None,
        });

        let ambient_bgl = gpu.device.create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
            label: Some("spinora-l3-ambient-bgl"),
            entries: &[wgpu::BindGroupLayoutEntry {
                binding: 0,
                visibility: wgpu::ShaderStages::FRAGMENT,
                ty: wgpu::BindingType::Buffer {
                    ty: wgpu::BufferBindingType::Uniform,
                    has_dynamic_offset: false,
                    min_binding_size: None,
                },
                count: None,
            }],
        });
        let ambient_ub = gpu.device.create_buffer_init(&wgpu::util::BufferInitDescriptor {
            label: Some("spinora-l3-ambient-ub"),
            contents: bytemuck::bytes_of(&AmbientUniforms {
                primary: [0.27, 0.36, 0.58, 1.0],
                secondary: [0.13, 0.18, 0.31, 1.0],
                accent: [0.47, 0.35, 0.66, 1.0],
                params: [0.0, 1.77, 0.0, 0.0],
            }),
            usage: wgpu::BufferUsages::UNIFORM | wgpu::BufferUsages::COPY_DST,
        });
        let ambient_bg = gpu.device.create_bind_group(&wgpu::BindGroupDescriptor {
            label: Some("spinora-l3-ambient-bg"),
            layout: &ambient_bgl,
            entries: &[wgpu::BindGroupEntry { binding: 0, resource: ambient_ub.as_entire_binding() }],
        });
        let ambient_shader = gpu.device.create_shader_module(wgpu::ShaderModuleDescriptor {
            label: Some("spinora-l3-ambient-shader"),
            source: wgpu::ShaderSource::Wgsl(include_str!("ambient.wgsl").into()),
        });
        let ambient_layout = gpu.device.create_pipeline_layout(&wgpu::PipelineLayoutDescriptor {
            label: Some("spinora-l3-ambient-layout"),
            bind_group_layouts: &[&ambient_bgl],
            push_constant_ranges: &[],
        });
        let ambient_pipeline = gpu.device.create_render_pipeline(&wgpu::RenderPipelineDescriptor {
            label: Some("spinora-l3-ambient-pipeline"),
            layout: Some(&ambient_layout),
            vertex: wgpu::VertexState {
                module: &ambient_shader,
                entry_point: Some("vs_main"),
                compilation_options: Default::default(),
                buffers: &[],
            },
            fragment: Some(wgpu::FragmentState {
                module: &ambient_shader,
                entry_point: Some("fs_main"),
                compilation_options: Default::default(),
                targets: &[Some(wgpu::ColorTargetState {
                    format: target_format,
                    blend: Some(wgpu::BlendState::REPLACE),
                    write_mask: wgpu::ColorWrites::ALL,
                })],
            }),
            primitive: Default::default(),
            depth_stencil: None,
            multisample: Default::default(),
            multiview: None,
            cache: None,
        });

        let (depth_tex, depth_view) = Self::create_depth(&gpu.device, width.max(1), height.max(1));
        let (msaa_tex, msaa_view) = Self::create_msaa(&gpu.device, target_format, width.max(1), height.max(1));

        // --- 1:1 v3 CD Jewel Case & 6-Layer Holographic CD Disc Pipelines & Textures ---
        let cd_inlay_meta = CdInlayMetadata::default();
        let inlay_rgba = create_cd_back_inlay_texture(512, &cd_inlay_meta, None);
        let (cd_back_inlay_tex, cd_back_inlay_view) =
            Self::upload_rgba_texture(&gpu.device, &gpu.queue, &inlay_rgba, 512, 512);

        let rainbow_rgba = create_radial_rainbow_texture(512);
        let (cd_rainbow_tex, cd_rainbow_view) =
            Self::upload_rgba_texture(&gpu.device, &gpu.queue, &rainbow_rgba, 512, 512);

        let engraving_rgba = create_laser_engraving_texture(512, "");
        let (cd_engraving_tex, cd_engraving_view) =
            Self::upload_rgba_texture(&gpu.device, &gpu.queue, &engraving_rgba, 512, 512);

        let shadow_rgba = create_contact_shadow_texture(256);
        let (cd_shadow_tex, cd_shadow_view) =
            Self::upload_rgba_texture(&gpu.device, &gpu.queue, &shadow_rgba, 256, 256);

        let cd_bgl = gpu.device.create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
            label: Some("spinora-l3-cd-bgl"),
            entries: &[
                wgpu::BindGroupLayoutEntry {
                    binding: 0,
                    visibility: wgpu::ShaderStages::VERTEX_FRAGMENT,
                    ty: wgpu::BindingType::Buffer {
                        ty: wgpu::BufferBindingType::Uniform,
                        has_dynamic_offset: true,
                        min_binding_size: wgpu::BufferSize::new(std::mem::size_of::<CdDrawUniforms>() as u64),
                    },
                    count: None,
                },
                wgpu::BindGroupLayoutEntry {
                    binding: 1,
                    visibility: wgpu::ShaderStages::FRAGMENT,
                    ty: wgpu::BindingType::Sampler(wgpu::SamplerBindingType::Filtering),
                    count: None,
                },
                wgpu::BindGroupLayoutEntry {
                    binding: 2,
                    visibility: wgpu::ShaderStages::FRAGMENT,
                    ty: wgpu::BindingType::Texture {
                        sample_type: wgpu::TextureSampleType::Float { filterable: true },
                        view_dimension: wgpu::TextureViewDimension::D2,
                        multisampled: false,
                    },
                    count: None,
                },
                wgpu::BindGroupLayoutEntry {
                    binding: 3,
                    visibility: wgpu::ShaderStages::FRAGMENT,
                    ty: wgpu::BindingType::Texture {
                        sample_type: wgpu::TextureSampleType::Float { filterable: true },
                        view_dimension: wgpu::TextureViewDimension::D2,
                        multisampled: false,
                    },
                    count: None,
                },
                wgpu::BindGroupLayoutEntry {
                    binding: 4,
                    visibility: wgpu::ShaderStages::FRAGMENT,
                    ty: wgpu::BindingType::Texture {
                        sample_type: wgpu::TextureSampleType::Float { filterable: true },
                        view_dimension: wgpu::TextureViewDimension::D2,
                        multisampled: false,
                    },
                    count: None,
                },
                wgpu::BindGroupLayoutEntry {
                    binding: 5,
                    visibility: wgpu::ShaderStages::FRAGMENT,
                    ty: wgpu::BindingType::Texture {
                        sample_type: wgpu::TextureSampleType::Float { filterable: true },
                        view_dimension: wgpu::TextureViewDimension::D2,
                        multisampled: false,
                    },
                    count: None,
                },
                wgpu::BindGroupLayoutEntry {
                    binding: 6,
                    visibility: wgpu::ShaderStages::FRAGMENT,
                    ty: wgpu::BindingType::Texture {
                        sample_type: wgpu::TextureSampleType::Float { filterable: true },
                        view_dimension: wgpu::TextureViewDimension::D2,
                        multisampled: false,
                    },
                    count: None,
                },
            ],
        });

        let cd_ub = gpu.device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("spinora-l3-cd-ub"),
            size: (MAX_CD_DRAWS * UNIFORM_STRIDE) as u64,
            usage: wgpu::BufferUsages::UNIFORM | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        });

        let cd_bg = Self::build_cd_bg(
            &gpu.device,
            &cd_bgl,
            &cd_ub,
            &sampler,
            &artwork_view,
            &cd_back_inlay_view,
            &cd_rainbow_view,
            &cd_engraving_view,
            &cd_shadow_view,
        );

        let cd_shader = gpu.device.create_shader_module(wgpu::ShaderModuleDescriptor {
            label: Some("spinora-l3-cd-shader"),
            source: wgpu::ShaderSource::Wgsl(include_str!("cd_materials.wgsl").into()),
        });
        let cd_layout = gpu.device.create_pipeline_layout(&wgpu::PipelineLayoutDescriptor {
            label: Some("spinora-l3-cd-layout"),
            bind_group_layouts: &[&cd_bgl],
            push_constant_ranges: &[],
        });

        let build_cd_pipe = |label: &str, cull: Option<wgpu::Face>, depth_write: bool| {
            gpu.device.create_render_pipeline(&wgpu::RenderPipelineDescriptor {
                label: Some(label),
                layout: Some(&cd_layout),
                vertex: wgpu::VertexState {
                    module: &cd_shader,
                    entry_point: Some("vs_main"),
                    compilation_options: Default::default(),
                    buffers: &[wgpu::VertexBufferLayout {
                        array_stride: std::mem::size_of::<CdVertex>() as u64,
                        step_mode: wgpu::VertexStepMode::Vertex,
                        attributes: &[
                            wgpu::VertexAttribute { format: wgpu::VertexFormat::Float32x3, offset: 0, shader_location: 0 },
                            wgpu::VertexAttribute { format: wgpu::VertexFormat::Float32x3, offset: 12, shader_location: 1 },
                            wgpu::VertexAttribute { format: wgpu::VertexFormat::Float32x2, offset: 24, shader_location: 2 },
                        ],
                    }],
                },
                fragment: Some(wgpu::FragmentState {
                    module: &cd_shader,
                    entry_point: Some("fs_main"),
                    compilation_options: Default::default(),
                    targets: &[Some(wgpu::ColorTargetState {
                        format: target_format,
                        blend: Some(wgpu::BlendState::ALPHA_BLENDING),
                        write_mask: wgpu::ColorWrites::ALL,
                    })],
                }),
                primitive: wgpu::PrimitiveState {
                    topology: wgpu::PrimitiveTopology::TriangleList,
                    cull_mode: cull,
                    ..Default::default()
                },
                depth_stencil: Some(wgpu::DepthStencilState {
                    format: wgpu::TextureFormat::Depth32Float,
                    depth_write_enabled: depth_write,
                    depth_compare: wgpu::CompareFunction::LessEqual,
                    stencil: Default::default(),
                    bias: Default::default(),
                }),
                multisample: wgpu::MultisampleState {
                    count: 4,
                    mask: !0,
                    alpha_to_coverage_enabled: false,
                },
                multiview: None,
                cache: None,
            })
        };

        let cd_opaque_cull_pipeline = build_cd_pipe("cd-opaque-cull", Some(wgpu::Face::Back), true);
        let cd_opaque_twoside_pipeline = build_cd_pipe("cd-opaque-twoside", None, true);
        let cd_trans_twoside_pipeline = build_cd_pipe("cd-trans-twoside", None, false);

        let cd_submeshes = build_complete_cd_jewel_case_and_disc();
        let cd_meshes: Vec<CdGpuMesh> = cd_submeshes
            .iter()
            .enumerate()
            .map(|(idx, sub)| CdGpuMesh::from_submesh(&gpu.device, idx, sub))
            .collect();
        let gramo = build_complete_gramophone();
        let vinyl = build_complete_vinyl_turntable();
        let cass = build_complete_cassette();

        Self {
            mode: CarrierMode::Cd,
            palette: ExtractedPalette::default(),
            is_playing: false,
            time_secs: 0.0,
            rot_x: DampedSpring::new(0.08, 180.0, 22.0),
            rot_y: DampedSpring::new(-0.18, 180.0, 22.0),
            zoom: DampedSpring::new(6.20, 190.0, 24.0),
            lid_open: DampedSpring::new(0.0, 220.0, 24.0),
            vinyl_cover_open: DampedSpring::new(1.0, 150.0, 20.0),
            cassette_open: DampedSpring::new(0.0, 175.0, 22.0),
            cassette_cover_press: DampedSpring::new(0.0, 380.0, 25.0),
            cassette_style: 0,
            cassette_pressed_part: 0,
            cassette_manual_spin: 0.0,
            cassette_reel_vel: 0.0,
            card_world_pos: [0.0, 0.16],
            card_world_size: [2.65, 2.85],
            tonearm_angle: DampedSpring::new(0.0, 140.0, 18.0),
            disc_spin_rad: 0.0,
            pointer_xy: [0.0, 0.0],
            stage_ndc_offset: [0.0, 0.0],
            stage_scale: 0.42,
            cd_ctrl: CdStageController::default(),
            cd_inlay_meta,
            last_artwork_rgba: None,
            orbit_dragging: false,
            orbit_drag_dist: 0.0,
            carrier_pipeline,
            carrier_trans_pipeline,
            cd_opaque_cull_pipeline,
            cd_opaque_twoside_pipeline,
            cd_trans_twoside_pipeline,
            cd_ub,
            cd_bgl,
            cd_bg,
            cd_back_inlay_tex,
            cd_back_inlay_view,
            cd_rainbow_tex,
            cd_rainbow_view,
            cd_engraving_tex,
            cd_engraving_view,
            cd_shadow_tex,
            cd_shadow_view,
            cd_meshes,
            dyn_pipeline,
            ambient_pipeline,
            carrier_ub,
            carrier_bgl,
            carrier_bg,
            cass_back_bg,
            dyn_ub,
            dyn_bgl,
            dyn_bg,
            ambient_ub,
            ambient_bg,
            artwork_tex,
            artwork_view,
            cass_back_tex,
            cass_back_view,
            sampler,
            depth_tex,
            depth_view,
            msaa_tex,
            msaa_view,
            target_format,
            depth_size: (width.max(1), height.max(1)),
            mesh_cd_tray: GpuMesh::from_data(&gpu.device, "cd-tray", &build_box(1.42, 1.26, 0.075)),
            mesh_cd_spine: GpuMesh::from_data(&gpu.device, "cd-spine", &build_box(0.11, 1.26, 0.09)),
            mesh_cd_cover: GpuMesh::from_data(&gpu.device, "cd-cover", &build_box(1.24, 1.20, 0.018)),
            mesh_cd_lid: GpuMesh::from_data(&gpu.device, "cd-lid", &build_box(1.42, 1.25, 0.024)),
            mesh_cd_disc: GpuMesh::from_data(&gpu.device, "cd-disc", &build_ring_disc(0.14, 0.56, 0.015, 64)),
            mesh_cd_label: GpuMesh::from_data(&gpu.device, "cd-label", &build_ring_disc(0.08, 0.24, 0.018, 48)),
            mesh_vinyl_deck: GpuMesh::from_data(&gpu.device, "vinyl-deck", &vinyl.plinth_deck),
            mesh_vinyl_chassis_dark: GpuMesh::from_data(&gpu.device, "vinyl-chassis-dark", &vinyl.chassis_dark),
            mesh_vinyl_silver: GpuMesh::from_data(&gpu.device, "vinyl-silver", &vinyl.metal_silver),
            mesh_vinyl_chrome: GpuMesh::from_data(&gpu.device, "vinyl-chrome", &vinyl.metal_chrome),
            mesh_vinyl_gold: GpuMesh::from_data(&gpu.device, "vinyl-gold", &vinyl.brass_gold),
            mesh_vinyl_led_red: GpuMesh::from_data(&gpu.device, "vinyl-led-red", &vinyl.emissive_red),
            mesh_vinyl_led_green: GpuMesh::from_data(&gpu.device, "vinyl-led-green", &vinyl.emissive_green),
            mesh_vinyl_led_warm: GpuMesh::from_data(&gpu.device, "vinyl-led-warm", &vinyl.emissive_warm),
            mesh_vinyl_platter: GpuMesh::from_data(&gpu.device, "vinyl-platter", &vinyl.platter_strobe),
            mesh_vinyl_mat: GpuMesh::from_data(&gpu.device, "vinyl-mat", &vinyl.rubber_mat),
            mesh_vinyl_disc: GpuMesh::from_data(&gpu.device, "vinyl-disc", &vinyl.lp_disc),
            mesh_vinyl_label: GpuMesh::from_data(&gpu.device, "vinyl-label", &vinyl.lp_label),
            mesh_vinyl_arm_chrome: GpuMesh::from_data(&gpu.device, "vinyl-arm-chrome", &vinyl.tonearm_chrome),
            mesh_vinyl_arm_dark: GpuMesh::from_data(&gpu.device, "vinyl-arm-dark", &vinyl.tonearm_dark),
            mesh_vinyl_cartridge: GpuMesh::from_data(&gpu.device, "vinyl-cartridge", &vinyl.tonearm_cartridge),
            mesh_vinyl_dust_cover: GpuMesh::from_data(&gpu.device, "vinyl-dust-cover", &vinyl.dust_cover_acrylic),
            mesh_vinyl_dust_hw: GpuMesh::from_data(&gpu.device, "vinyl-dust-hw", &vinyl.dust_cover_hardware),
            mesh_gramo_cabinet: GpuMesh::from_data(&gpu.device, "gramo-cabinet", &gramo.wood_cabinet),
            mesh_gramo_crank_grip: GpuMesh::from_data(&gpu.device, "gramo-crank-grip", &gramo.wood_crank_grip),
            mesh_gramo_bracket: GpuMesh::from_data(&gpu.device, "gramo-bracket", &gramo.dark_bracket),
            mesh_gramo_brass: GpuMesh::from_data(&gpu.device, "gramo-brass", &gramo.brass_hardware),
            mesh_gramo_chrome: GpuMesh::from_data(&gpu.device, "gramo-chrome", &gramo.chrome_hardware),
            mesh_gramo_horn_outer: GpuMesh::from_data(&gpu.device, "gramo-horn-outer", &gramo.horn_outer),
            mesh_gramo_horn_inner: GpuMesh::from_data(&gpu.device, "gramo-horn-inner", &gramo.horn_inner),
            mesh_gramo_platter: GpuMesh::from_data(&gpu.device, "gramo-platter", &gramo.platter_metal),
            mesh_gramo_felt: GpuMesh::from_data(&gpu.device, "gramo-felt", &gramo.felt_mat),
            mesh_gramo_disc: GpuMesh::from_data(&gpu.device, "gramo-disc", &gramo.shellac_disc),
            mesh_gramo_label: GpuMesh::from_data(&gpu.device, "gramo-label", &gramo.record_label),
            mesh_gramo_tonearm: GpuMesh::from_data(&gpu.device, "gramo-tonearm", &gramo.tonearm_metal),
            mesh_gramo_mica: GpuMesh::from_data(&gpu.device, "gramo-mica", &gramo.soundbox_mica),
            mesh_cass_skeleton: GpuMesh::from_data(&gpu.device, "cass-skeleton", &cass.internal_skeleton),
            mesh_cass_fasteners: GpuMesh::from_data(&gpu.device, "cass-fasteners", &cass.internal_fasteners),
            mesh_cass_dark: GpuMesh::from_data(&gpu.device, "cass-dark", &cass.internal_dark),
            mesh_cass_pins_chrome: GpuMesh::from_data(&gpu.device, "cass-pins-chrome", &cass.internal_pins_chrome),
            mesh_cass_copper: GpuMesh::from_data(&gpu.device, "cass-copper", &cass.copper_brass),
            mesh_cass_felt: GpuMesh::from_data(&gpu.device, "cass-felt", &cass.pressure_pad_felt),
            mesh_cass_tape_path: GpuMesh::from_data(&gpu.device, "cass-tape-path", &cass.tape_ribbon_path),
            mesh_cass_shell_rear: GpuMesh::from_data(&gpu.device, "cass-shell-rear", &cass.shell_rear_crystal),
            mesh_cass_shell_front: GpuMesh::from_data(&gpu.device, "cass-shell-front", &cass.shell_front_crystal),
            mesh_cass_cover_front: GpuMesh::from_data(&gpu.device, "cass-cover-front", &cass.cover_square_front),
            mesh_cass_back_card: GpuMesh::from_data(&gpu.device, "cass-back-card", &cass.back_masked_cover),
            mesh_cass_flange: GpuMesh::from_data(&gpu.device, "cass-flange", &cass.reel_metallic_flange),
            mesh_cass_hub: GpuMesh::from_data(&gpu.device, "cass-hub", &cass.reel_splined_hub),
            mesh_cass_clamp: GpuMesh::from_data(&gpu.device, "cass-clamp", &cass.reel_clamp_accent),
            mesh_cass_pack_l: GpuMesh::from_data(&gpu.device, "cass-pack-l", &cass.tape_pack_left),
            mesh_cass_pack_r: GpuMesh::from_data(&gpu.device, "cass-pack-r", &cass.tape_pack_right),
            mesh_cass_roller: GpuMesh::from_data(&gpu.device, "cass-roller", &cass.guide_roller),
        }
    }

    fn create_default_cassette_back(device: &wgpu::Device, queue: &wgpu::Queue) -> (wgpu::Texture, wgpu::TextureView) {
        let w = 256u32;
        let h = 128u32;
        let mut rgba = vec![0u8; (w * h * 4) as usize];
        for y in 0..h {
            let fy = y as f32 / h as f32;
            for x in 0..w {
                let fx = x as f32 / w as f32;
                let idx = ((y * w + x) * 4) as usize;
                rgba[idx] = (38.0 + fx * 34.0 + fy * 18.0) as u8;
                rgba[idx + 1] = (56.0 + fx * 26.0 + fy * 28.0) as u8;
                rgba[idx + 2] = (92.0 + (1.0 - fx) * 44.0) as u8;
                rgba[idx + 3] = 255;
            }
        }
        Self::upload_rgba_texture(device, queue, &rgba, w, h)
    }

    fn create_default_artwork(device: &wgpu::Device, queue: &wgpu::Queue) -> (wgpu::Texture, wgpu::TextureView) {
        let size = 64u32;
        let mut rgba = vec![0u8; (size * size * 4) as usize];
        for y in 0..size {
            for x in 0..size {
                let idx = ((y * size + x) * 4) as usize;
                let fx = x as f32 / size as f32;
                let fy = y as f32 / size as f32;
                rgba[idx] = (110.0 + fx * 110.0) as u8;
                rgba[idx + 1] = (85.0 + fy * 115.0) as u8;
                rgba[idx + 2] = 215;
                rgba[idx + 3] = 255;
            }
        }
        Self::upload_rgba_texture(device, queue, &rgba, size, size)
    }

    fn upload_rgba_texture(device: &wgpu::Device, queue: &wgpu::Queue, rgba: &[u8], w: u32, h: u32) -> (wgpu::Texture, wgpu::TextureView) {
        let tex = device.create_texture(&wgpu::TextureDescriptor {
            label: Some("spinora-l3-artwork"),
            size: wgpu::Extent3d { width: w.max(1), height: h.max(1), depth_or_array_layers: 1 },
            mip_level_count: 1,
            sample_count: 1,
            dimension: wgpu::TextureDimension::D2,
            format: wgpu::TextureFormat::Rgba8UnormSrgb,
            usage: wgpu::TextureUsages::TEXTURE_BINDING | wgpu::TextureUsages::COPY_DST,
            view_formats: &[],
        });
        queue.write_texture(
            wgpu::TexelCopyTextureInfo {
                texture: &tex,
                mip_level: 0,
                origin: wgpu::Origin3d::ZERO,
                aspect: wgpu::TextureAspect::All,
            },
            rgba,
            wgpu::TexelCopyBufferLayout {
                offset: 0,
                bytes_per_row: Some(w * 4),
                rows_per_image: Some(h),
            },
            wgpu::Extent3d { width: w, height: h, depth_or_array_layers: 1 },
        );
        let view = tex.create_view(&Default::default());
        (tex, view)
    }

    fn build_carrier_bg(
        device: &wgpu::Device,
        layout: &wgpu::BindGroupLayout,
        ub: &wgpu::Buffer,
        tex_view: &wgpu::TextureView,
        sampler: &wgpu::Sampler,
    ) -> wgpu::BindGroup {
        device.create_bind_group(&wgpu::BindGroupDescriptor {
            label: Some("spinora-l3-carrier-bg"),
            layout,
            entries: &[
                wgpu::BindGroupEntry {
                    binding: 0,
                    resource: wgpu::BindingResource::Buffer(wgpu::BufferBinding {
                        buffer: ub,
                        offset: 0,
                        size: wgpu::BufferSize::new(std::mem::size_of::<CarrierUniforms>() as u64),
                    }),
                },
                wgpu::BindGroupEntry { binding: 1, resource: wgpu::BindingResource::TextureView(tex_view) },
                wgpu::BindGroupEntry { binding: 2, resource: wgpu::BindingResource::Sampler(sampler) },
            ],
        })
    }

    fn build_dyn_bg(
        device: &wgpu::Device,
        layout: &wgpu::BindGroupLayout,
        ub: &wgpu::Buffer,
        tex_view: &wgpu::TextureView,
        sampler: &wgpu::Sampler,
    ) -> wgpu::BindGroup {
        device.create_bind_group(&wgpu::BindGroupDescriptor {
            label: Some("spinora-l3-dyn-bg"),
            layout,
            entries: &[
                wgpu::BindGroupEntry { binding: 0, resource: ub.as_entire_binding() },
                wgpu::BindGroupEntry { binding: 1, resource: wgpu::BindingResource::TextureView(tex_view) },
                wgpu::BindGroupEntry { binding: 2, resource: wgpu::BindingResource::Sampler(sampler) },
            ],
        })
    }

    #[allow(clippy::too_many_arguments)]
    fn build_cd_bg(
        device: &wgpu::Device,
        layout: &wgpu::BindGroupLayout,
        ub: &wgpu::Buffer,
        sampler: &wgpu::Sampler,
        cover_view: &wgpu::TextureView,
        inlay_view: &wgpu::TextureView,
        rainbow_view: &wgpu::TextureView,
        engraving_view: &wgpu::TextureView,
        shadow_view: &wgpu::TextureView,
    ) -> wgpu::BindGroup {
        device.create_bind_group(&wgpu::BindGroupDescriptor {
            label: Some("spinora-l3-cd-bg"),
            layout,
            entries: &[
                wgpu::BindGroupEntry {
                    binding: 0,
                    resource: wgpu::BindingResource::Buffer(wgpu::BufferBinding {
                        buffer: ub,
                        offset: 0,
                        size: wgpu::BufferSize::new(std::mem::size_of::<CdDrawUniforms>() as u64),
                    }),
                },
                wgpu::BindGroupEntry { binding: 1, resource: wgpu::BindingResource::Sampler(sampler) },
                wgpu::BindGroupEntry { binding: 2, resource: wgpu::BindingResource::TextureView(cover_view) },
                wgpu::BindGroupEntry { binding: 3, resource: wgpu::BindingResource::TextureView(inlay_view) },
                wgpu::BindGroupEntry { binding: 4, resource: wgpu::BindingResource::TextureView(rainbow_view) },
                wgpu::BindGroupEntry { binding: 5, resource: wgpu::BindingResource::TextureView(engraving_view) },
                wgpu::BindGroupEntry { binding: 6, resource: wgpu::BindingResource::TextureView(shadow_view) },
            ],
        })
    }

    fn rebuild_cd_bind_group(&mut self, device: &wgpu::Device) {
        self.cd_bg = Self::build_cd_bg(
            device,
            &self.cd_bgl,
            &self.cd_ub,
            &self.sampler,
            &self.artwork_view,
            &self.cd_back_inlay_view,
            &self.cd_rainbow_view,
            &self.cd_engraving_view,
            &self.cd_shadow_view,
        );
    }

    pub fn update_cd_inlay_metadata(
        &mut self,
        gpu: &GpuContext,
        title: &str,
        artist: &str,
        album: &str,
        line1: &str,
        line2: &str,
    ) {
        if !title.is_empty() {
            self.cd_inlay_meta.title = title.to_string();
        }
        if !artist.is_empty() {
            self.cd_inlay_meta.artist = artist.to_string();
        }
        if !album.is_empty() {
            self.cd_inlay_meta.album = album.to_string();
        }
        if !line1.is_empty() {
            self.cd_inlay_meta.lyrics_line1 = line1.to_string();
        }
        if !line2.is_empty() {
            self.cd_inlay_meta.lyrics_line2 = line2.to_string();
        }
        self.refresh_cd_back_inlay_texture(gpu);
    }

    fn refresh_cd_back_inlay_texture(&mut self, gpu: &GpuContext) {
        self.cd_inlay_meta.vibrant_rgb = [
            (self.palette.accent[0] * 255.0).clamp(0.0, 255.0) as u8,
            (self.palette.accent[1] * 255.0).clamp(0.0, 255.0) as u8,
            (self.palette.accent[2] * 255.0).clamp(0.0, 255.0) as u8,
        ];
        self.cd_inlay_meta.dark_muted_rgb = [
            (self.palette.secondary[0] * 255.0).clamp(0.0, 255.0) as u8,
            (self.palette.secondary[1] * 255.0).clamp(0.0, 255.0) as u8,
            (self.palette.secondary[2] * 255.0).clamp(0.0, 255.0) as u8,
        ];
        let cov_ref = self
            .last_artwork_rgba
            .as_ref()
            .map(|(buf, cw, ch)| (buf.as_slice(), *cw, *ch));
        let inlay_rgba = create_cd_back_inlay_texture(512, &self.cd_inlay_meta, cov_ref);
        let (tex, view) = Self::upload_rgba_texture(&gpu.device, &gpu.queue, &inlay_rgba, 512, 512);
        self.cd_back_inlay_tex = tex;
        self.cd_back_inlay_view = view;
        self.rebuild_cd_bind_group(&gpu.device);
    }

    pub fn set_laser_engraving(&mut self, gpu: &GpuContext, text: &str) {
        let engraving_rgba = create_laser_engraving_texture(512, text);
        let (tex, view) = Self::upload_rgba_texture(&gpu.device, &gpu.queue, &engraving_rgba, 512, 512);
        self.cd_engraving_tex = tex;
        self.cd_engraving_view = view;
        self.rebuild_cd_bind_group(&gpu.device);
    }

    fn compute_cassette_root(&self) -> Mat4 {
        let scale_w = (self.card_world_size[0] * 1.22) / CASSETTE_WIDTH_UNITS;
        let scale_h = (self.card_world_size[1] * 0.78) / CASSETTE_HEIGHT_UNITS;
        let cass_scale = scale_w.min(scale_h).clamp(0.55, 2.65);
        Mat4::from_translation(Vec3::new(self.card_world_pos[0], self.card_world_pos[1], 0.0))
            * Mat4::from_scale(Vec3::splat(cass_scale))
            * Mat4::from_rotation_y(self.rot_y.value)
            * Mat4::from_rotation_x(self.rot_x.value)
    }

    fn compute_vinyl_root(&self) -> Mat4 {
        // Match Cassette's fixed card_world_pos anchor & responsive card_world_size footprint
        const VINYL_SPAN_W: f32 = 2.12;
        const VINYL_SPAN_H: f32 = 1.88;
        let scale_w = (self.card_world_size[0] * 1.18) / VINYL_SPAN_W;
        let scale_h = (self.card_world_size[1] * 0.74) / VINYL_SPAN_H;
        let vinyl_scale = scale_w.min(scale_h).clamp(0.55, 2.20);
        Mat4::from_translation(Vec3::new(self.card_world_pos[0], self.card_world_pos[1], 0.0))
            * Mat4::from_scale(Vec3::splat(vinyl_scale))
            * Mat4::from_rotation_y(self.rot_y.value)
            * Mat4::from_rotation_x(self.rot_x.value)
            * Mat4::from_translation(Vec3::new(-0.02, -0.24, 0.02))
    }

    fn compute_phonograph_root(&self) -> Mat4 {
        // Match Cassette's fixed card_world_pos anchor & responsive card_world_size footprint
        const GRAMO_SPAN_W: f32 = 1.72;
        const GRAMO_SPAN_H: f32 = 2.08;
        let scale_w = (self.card_world_size[0] * 1.14) / GRAMO_SPAN_W;
        let scale_h = (self.card_world_size[1] * 0.76) / GRAMO_SPAN_H;
        let gramo_scale = scale_w.min(scale_h).clamp(0.50, 2.10);
        Mat4::from_translation(Vec3::new(self.card_world_pos[0], self.card_world_pos[1], 0.0))
            * Mat4::from_scale(Vec3::splat(gramo_scale))
            * Mat4::from_rotation_y(self.rot_y.value)
            * Mat4::from_rotation_x(self.rot_x.value)
            * Mat4::from_translation(Vec3::new(-0.04, -0.05, 0.02))
    }

    pub fn handle_stage_pointer_event(
        &mut self,
        event_kind: i32,
        pointer_id: u32,
        norm_x: f32,
        norm_y: f32,
        pixel_dx: f32,
        pixel_dy: f32,
        button_flags: i32,
    ) -> i32 {
        let (w, h) = self.depth_size;
        let cam_z = self.zoom.value.clamp(2.8, 8.8);
        let cam_pos = Vec3::new(0.0, 0.0, cam_z);
        let proj = Mat4::perspective_rh(38.0_f32.to_radians(), w as f32 / h.max(1) as f32, 0.1, 100.0);
        let view_mat = Mat4::look_at_rh(cam_pos, Vec3::ZERO, Vec3::Y);
        let vp = proj * view_mat;

        let carrier_scale = self.stage_scale.clamp(0.12, 1.35);
        let stage_root = Mat4::from_scale(Vec3::splat(carrier_scale))
            * Mat4::from_rotation_y(self.rot_y.value)
            * Mat4::from_rotation_x(self.rot_x.value);

        if self.mode == CarrierMode::Cd {
            let handled = self.cd_ctrl.handle_pointer_event(
                event_kind,
                pointer_id,
                norm_x,
                norm_y,
                pixel_dx,
                pixel_dy,
                button_flags,
                vp,
                cam_pos,
                stage_root,
            );
            if handled != 0 {
                self.orbit_dragging = false;
                return handled;
            }
        }

        // Diegetic 3D Raycast Interaction on Natural Cassette Anatomy (zero clunky UI buttons!):
        // - Center 1:1 Square Cover -> Play / Pause (`rc = 10`)
        // - Left Reel Spool -> Click = Previous Track (`rc = 11`), Drag = Hand-Wind Tape!
        // - Right Reel Spool -> Click = Next Track (`rc = 12`), Drag = Hand-Wind Tape!
        // - Corner Fastener Pins / Top Write-Protect Edge -> Cycle Cover-Harmonized Crystal Style (`0..5`)
        // - Bottom Raised Trapezoid -> Toggle Exploded Internal Inspection View
        if self.mode == CarrierMode::Cassette {
            let cass_root = self.compute_cassette_root();
            let inv_vp = vp.inverse();
            let inv_model = cass_root.inverse();
            let ndc_x = norm_x * 2.0 - 1.0;
            let ndc_y = 1.0 - norm_y * 2.0;
            let p_near = inv_model.transform_point3(inv_vp.project_point3(Vec3::new(ndc_x, ndc_y, 0.0)));
            let p_far = inv_model.transform_point3(inv_vp.project_point3(Vec3::new(ndc_x, ndc_y, 1.0)));
            let dir = (p_far - p_near).normalize_or_zero();
            let explode_z = self.cassette_open.value.clamp(0.0, 1.15) * 0.22;

            let hit_cassette_zone = |o: Vec3, d: Vec3| -> u8 {
                if d.z.abs() <= 1e-5 {
                    return 0;
                }
                let facing_front = o.z >= 0.0;
                let z_face = if facing_front { 4.6 * CASS_MM + explode_z } else { -4.6 * CASS_MM };
                let t_face = (z_face - o.z) / d.z;
                if t_face > 0.0 {
                    let hp = o + d * t_face;
                    let mx = hp.x / CASS_MM;
                    let my = hp.y / CASS_MM;
                    if (-51.0..=51.0).contains(&mx) && (-32.5..=32.5).contains(&my) {
                        // 1. Corner Fastener Pins or Top Write-Protect Notches -> Style Switch (`part = 1`)
                        if (mx.abs() >= 41.5 && my.abs() >= 23.0) || (my >= 27.5 && mx.abs() >= 34.0) {
                            return 1;
                        }
                        // 2. Center 1:1 Square Album Cover -> Play / Pause (`part = 4`)
                        if facing_front && (-12.2..=12.2).contains(&mx) && (-10.0..=14.4).contains(&my) {
                            return 4;
                        }
                        if !facing_front && (-45.0..=45.0).contains(&mx) && (-16.5..=29.5).contains(&my) {
                            return 4;
                        }
                        // 3. Bottom Raised Trapezoid -> Toggle Shell Open/Close Inspection (`part = 2`)
                        if facing_front && (-34.0..=34.0).contains(&mx) && (-32.2..=-18.0).contains(&my) {
                            return 2;
                        }
                    }
                }

                // 4. Left (`part = 6`) & Right (`part = 7`) Spinning Reel Windows (`z = 0`)
                let t_reel = -o.z / d.z;
                if t_reel > 0.0 {
                    let rp = o + d * t_reel;
                    if (rp.truncate() - CASSETTE_LEFT_REEL.truncate()).length() < 17.5 * CASS_MM {
                        return 6; // Left Reel: Click = Prev, Drag = Hand-Wind!
                    }
                    if (rp.truncate() - CASSETTE_RIGHT_REEL.truncate()).length() < 17.5 * CASS_MM {
                        return 7; // Right Reel: Click = Next, Drag = Hand-Wind!
                    }
                }
                0
            };

            match event_kind {
                0 => {
                    let part = hit_cassette_zone(p_near, dir);
                    self.cassette_pressed_part = part;
                    self.orbit_drag_dist = 0.0;
                    if part == 4 {
                        self.orbit_dragging = false;
                        self.cassette_cover_press.target = 1.0;
                        return 1;
                    } else if part == 1 || part == 2 {
                        self.orbit_dragging = false;
                        return 1;
                    } else if part == 6 || part == 7 {
                        self.orbit_dragging = false;
                        self.cassette_reel_vel = 0.0;
                        return 1;
                    }
                }
                1 => {
                    if self.cassette_pressed_part == 6 || self.cassette_pressed_part == 7 {
                        self.orbit_drag_dist += pixel_dx.hypot(pixel_dy);
                        let delta_spin = (-pixel_dx * 0.022) + (pixel_dy * 0.012);
                        self.cassette_manual_spin += delta_spin;
                        self.cassette_reel_vel = delta_spin * 42.0;
                        return 1;
                    } else if self.cassette_pressed_part != 0 {
                        self.orbit_drag_dist += pixel_dx.hypot(pixel_dy);
                        if self.orbit_drag_dist >= 8.0 {
                            // User started dragging smoothly -> transition cleanly into 360° camera orbit!
                            self.cassette_pressed_part = 0;
                            self.cassette_cover_press.target = 0.0;
                            self.orbit_dragging = true;
                            self.rot_y.target += pixel_dx * 0.008;
                            self.rot_x.target = (self.rot_x.target + pixel_dy * 0.008).clamp(-1.1, 1.1);
                        }
                        return 1;
                    }
                }
                2 => {
                    let prev_part = self.cassette_pressed_part;
                    self.cassette_pressed_part = 0;
                    self.cassette_cover_press.target = 0.0;
                    if prev_part != 0 {
                        if self.orbit_drag_dist < 8.0 {
                            match prev_part {
                                1 => {
                                    self.cassette_style = (self.cassette_style + 1) % 5;
                                    return 1;
                                }
                                2 => {
                                    self.cassette_open.target = if self.cassette_open.target > 0.5 { 0.0 } else { 1.0 };
                                    return 1;
                                }
                                4 => {
                                    self.is_playing = !self.is_playing;
                                    return 10; // Play / Pause!
                                }
                                6 => {
                                    self.cassette_reel_vel = -14.0;
                                    return 11; // Left Reel Click -> Previous Track!
                                }
                                7 => {
                                    self.cassette_reel_vel = 14.0;
                                    return 12; // Right Reel Click -> Next Track!
                                }
                                _ => {}
                            }
                        }
                        return 1;
                    }
                }
                _ => {}
            }
        }

        // Empty stage background fallback: OrbitCamera rotation, dust-cover click toggle & double-click reset
        match event_kind {
            0 => {
                self.orbit_dragging = true;
                self.orbit_drag_dist = 0.0;
                0
            }
            1 => {
                if self.orbit_dragging {
                    self.orbit_drag_dist += pixel_dx.hypot(pixel_dy);
                    self.rot_y.target += pixel_dx * 0.008;
                    self.rot_x.target = (self.rot_x.target + pixel_dy * 0.008).clamp(-1.1, 1.1);
                }
                0
            }
            2 => {
                let was_click = self.orbit_dragging && self.orbit_drag_dist < 4.5 && button_flags == 0;
                self.orbit_dragging = false;
                if was_click && self.mode == CarrierMode::Vinyl {
                    self.vinyl_cover_open.target = if self.vinyl_cover_open.target > 0.5 { 0.0 } else { 1.0 };
                    return 1;
                }
                0
            }
            3 => {
                match self.mode {
                    CarrierMode::Phonograph => {
                        self.rot_x.target = 0.30;
                        self.rot_y.target = -0.44;
                        self.zoom.target = 6.20;
                    }
                    CarrierMode::Vinyl => {
                        self.rot_x.target = 0.52;
                        self.rot_y.target = -0.34;
                        self.zoom.target = 6.20;
                        self.vinyl_cover_open.target = 1.0;
                    }
                    CarrierMode::Cassette => {
                        self.rot_x.target = 0.0;
                        self.rot_y.target = 0.0;
                        self.zoom.target = 6.20;
                        self.cassette_open.target = 0.0;
                    }
                    _ => {
                        self.rot_x.target = 0.08;
                        self.rot_y.target = -0.18;
                        self.zoom.target = 6.20;
                    }
                }
                self.cd_ctrl.reset_all_parts_to_pristine();
                1
            }
            _ => 0,
        }
    }

    fn create_depth(device: &wgpu::Device, w: u32, h: u32) -> (wgpu::Texture, wgpu::TextureView) {
        let tex = device.create_texture(&wgpu::TextureDescriptor {
            label: Some("spinora-l3-depth"),
            size: wgpu::Extent3d { width: w, height: h, depth_or_array_layers: 1 },
            mip_level_count: 1,
            sample_count: 4,
            dimension: wgpu::TextureDimension::D2,
            format: wgpu::TextureFormat::Depth32Float,
            usage: wgpu::TextureUsages::RENDER_ATTACHMENT,
            view_formats: &[],
        });
        let view = tex.create_view(&Default::default());
        (tex, view)
    }

    fn create_msaa(device: &wgpu::Device, format: wgpu::TextureFormat, w: u32, h: u32) -> (wgpu::Texture, wgpu::TextureView) {
        let tex = device.create_texture(&wgpu::TextureDescriptor {
            label: Some("spinora-l3-msaa"),
            size: wgpu::Extent3d { width: w, height: h, depth_or_array_layers: 1 },
            mip_level_count: 1,
            sample_count: 4,
            dimension: wgpu::TextureDimension::D2,
            format,
            usage: wgpu::TextureUsages::RENDER_ATTACHMENT,
            view_formats: &[],
        });
        let view = tex.create_view(&Default::default());
        (tex, view)
    }

    pub fn set_artwork_rgba(&mut self, gpu: &GpuContext, rgba: &[u8], width: u32, height: u32) {
        self.palette = extract_palette_from_rgba(rgba, width, height);
        self.last_artwork_rgba = Some((rgba.to_vec(), width, height));
        let (tex, view) = Self::upload_rgba_texture(&gpu.device, &gpu.queue, rgba, width, height);
        self.artwork_tex = tex;
        self.artwork_view = view;
        self.carrier_bg = Self::build_carrier_bg(&gpu.device, &self.carrier_bgl, &self.carrier_ub, &self.artwork_view, &self.sampler);
        self.dyn_bg = Self::build_dyn_bg(&gpu.device, &self.dyn_bgl, &self.dyn_ub, &self.artwork_view, &self.sampler);
        self.refresh_cd_back_inlay_texture(gpu);
        self.cd_ctrl.cover_crossfade_alpha = 0.0;
    }

    pub fn set_cassette_back_rgba(&mut self, gpu: &GpuContext, rgba: &[u8], width: u32, height: u32) {
        let (tex, view) = Self::upload_rgba_texture(&gpu.device, &gpu.queue, rgba, width, height);
        self.cass_back_tex = tex;
        self.cass_back_view = view;
        self.cass_back_bg = Self::build_carrier_bg(
            &gpu.device,
            &self.carrier_bgl,
            &self.carrier_ub,
            &self.cass_back_view,
            &self.sampler,
        );
    }

    pub fn has_active_animations(&self) -> bool {
        self.rot_x.is_active()
            || self.rot_y.is_active()
            || self.zoom.is_active()
            || self.lid_open.is_active()
            || self.vinyl_cover_open.is_active()
            || self.cassette_open.is_active()
            || self.cassette_cover_press.is_active()
            || self.cassette_reel_vel.abs() > 0.01
            || self.tonearm_angle.is_active()
            || self.is_playing
            || self.cd_ctrl.has_active_animations()
    }

    pub fn render(&mut self, gpu: &GpuContext, view: &wgpu::TextureView, width: u32, height: u32, dt_secs: f32) {
        self.render_with_backdrop(gpu, view, width, height, dt_secs, true);
    }

    pub fn render_with_backdrop(
        &mut self,
        gpu: &GpuContext,
        view: &wgpu::TextureView,
        width: u32,
        height: u32,
        dt_secs: f32,
        draw_opaque_backdrop: bool,
    ) {
        let w = width.max(1);
        let h = height.max(1);
        if self.depth_size != (w, h) {
            let (dt, dv) = Self::create_depth(&gpu.device, w, h);
            let (mt, mv) = Self::create_msaa(&gpu.device, self.target_format, w, h);
            self.depth_tex = dt;
            self.depth_view = dv;
            self.msaa_tex = mt;
            self.msaa_view = mv;
            self.depth_size = (w, h);
        }

        self.time_secs += dt_secs;
        self.rot_x.step(dt_secs);
        self.rot_y.step(dt_secs);
        self.zoom.step(dt_secs);
        self.lid_open.step(dt_secs);
        self.vinyl_cover_open.step(dt_secs);
        self.cassette_open.step(dt_secs);
        self.cassette_cover_press.step(dt_secs);
        if self.cassette_pressed_part != 6 && self.cassette_pressed_part != 7 && self.cassette_reel_vel.abs() > 0.001 {
            self.cassette_manual_spin += self.cassette_reel_vel * dt_secs;
            self.cassette_reel_vel *= (1.0 - 3.4 * dt_secs).clamp(0.0, 1.0);
        }
        self.tonearm_angle.target = if self.is_playing { 0.36 } else { 0.0 };
        self.tonearm_angle.step(dt_secs);
        if self.is_playing {
            self.disc_spin_rad += dt_secs * 1.8;
        }
        self.cd_ctrl.is_playing = self.is_playing;
        let _ = self.cd_ctrl.step(dt_secs);

        if self.mode == CarrierMode::DynamicCover {
            let dyn_u = DynUniforms {
                params: [self.time_secs, self.pointer_xy[0], self.pointer_xy[1], w as f32 / h as f32],
                primary_color: [self.palette.primary[0], self.palette.primary[1], self.palette.primary[2], 1.0],
                accent_color: [self.palette.accent[0], self.palette.accent[1], self.palette.accent[2], 1.0],
            };
            gpu.queue.write_buffer(&self.dyn_ub, 0, bytemuck::bytes_of(&dyn_u));
            let mut enc = gpu.device.create_command_encoder(&wgpu::CommandEncoderDescriptor { label: Some("dyn-enc") });
            {
                let mut rp = enc.begin_render_pass(&wgpu::RenderPassDescriptor {
                    label: Some("dyn-pass"),
                    color_attachments: &[Some(wgpu::RenderPassColorAttachment {
                        view,
                        resolve_target: None,
                        ops: wgpu::Operations { load: wgpu::LoadOp::Clear(wgpu::Color::BLACK), store: wgpu::StoreOp::Store },
                    })],
                    depth_stencil_attachment: None,
                    timestamp_writes: None,
                    occlusion_query_set: None,
                });
                rp.set_pipeline(&self.dyn_pipeline);
                rp.set_bind_group(0, &self.dyn_bg, &[]);
                rp.draw(0..3, 0..1);
            }
            gpu.queue.submit(Some(enc.finish()));
            return;
        }

        // Symmetric centered projection inside the dedicated Left 3D Stage viewport
        let cam_z = self.zoom.value.clamp(2.8, 17.0);
        let cam_pos = Vec3::new(0.0, 0.0, cam_z);
        let proj = Mat4::perspective_rh(38.0_f32.to_radians(), w as f32 / h as f32, 0.1, 100.0);
        let view_mat = Mat4::look_at_rh(cam_pos, Vec3::ZERO, Vec3::Y);
        let vp = proj * view_mat;

        // =========================================================================
        // 1:1 v3 High-Craft CD Jewel Case & 6-Layer Holographic Disc Render Path
        // =========================================================================
        if self.mode == CarrierMode::Cd {
            let carrier_scale = self.stage_scale.clamp(0.12, 1.25);
            let stage_root = Mat4::from_translation(Vec3::new(self.stage_ndc_offset[0], self.stage_ndc_offset[1], 0.0))
                * Mat4::from_scale(Vec3::splat(carrier_scale))
                * Mat4::from_rotation_y(self.rot_y.value)
                * Mat4::from_rotation_x(self.rot_x.value);

            let (case_mat, lid_mat, disc_mat, shadow_mat) = self.cd_ctrl.compute_node_matrices(stage_root);

            let album_tint = [
                self.palette.accent[0],
                self.palette.accent[1],
                self.palette.accent[2],
                1.0,
            ];
            let hub_tint = [
                (self.palette.secondary[0] * 0.55 + 0.08).clamp(0.08, 0.45),
                (self.palette.secondary[1] * 0.55 + 0.09).clamp(0.08, 0.45),
                (self.palette.secondary[2] * 0.55 + 0.12).clamp(0.10, 0.50),
                1.0,
            ];

            for (i, mesh) in self.cd_meshes.iter().enumerate().take(MAX_CD_DRAWS) {
                let model = match mesh.group {
                    CdNodeGroup::CaseBody => case_mat,
                    CdNodeGroup::LidHinge => lid_mat,
                    CdNodeGroup::DiscAssembly => disc_mat,
                    CdNodeGroup::StageShadow => shadow_mat,
                };

                // Material optical presets matching v3 `cdModel.js` lines 331-411
                let (mat_params, opt_params) = match mesh.material {
                    CdMaterialPass::FrostedTrayAcrylic => (
                        [0.0, 1.0, 0.74, 0.0],
                        [0.14, 0.45, 1.50, 0.0],
                    ),
                    CdMaterialPass::BackInlayPrintedCard => (
                        [1.0, 1.0, 0.38, 0.02],
                        [0.35, 0.25, 1.49, 0.0],
                    ),
                    CdMaterialPass::SpindleHubPlastic => (
                        [2.0, 1.0, 0.28, 0.45],
                        [0.30, 0.20, 1.50, 0.0],
                    ),
                    CdMaterialPass::SpindleHubChromePin => (
                        [3.0, 1.0, 0.16, 0.92],
                        [0.50, 0.08, 2.50, 0.0],
                    ),
                    CdMaterialPass::ClearPmmaAcrylic => (
                        [4.0, 0.20, 0.06, 0.0],
                        [1.0, 0.04, 1.491, 0.80],
                    ),
                    CdMaterialPass::GlossyCoatedBooklet => (
                        [5.0, if mesh.part_id == crate::l3::cd_geometry::CdPartId::BookletBack { 0.20 } else { 1.0 }, 0.16, 0.02],
                        [0.88, 0.08, 1.50, 0.0],
                    ),
                    CdMaterialPass::TitaniumSilverSubstrate => (
                        [6.0, 1.0, 0.19, 0.94],
                        [0.65, 0.08, 2.40, 0.0],
                    ),
                    CdMaterialPass::ClearPolycarbonateHub => (
                        [7.0, 0.36, 0.12, 0.05],
                        [1.0, 0.05, 1.585, 0.86],
                    ),
                    CdMaterialPass::LaserEngravedRing => (
                        [8.0, 0.90, 0.22, 0.35],
                        [0.60, 0.12, 1.52, 0.0],
                    ),
                    CdMaterialPass::DiscPrintedLabel => (
                        [9.0, 1.0, 0.14, 0.06],
                        [1.0, 0.06, 1.52, 0.0],
                    ),
                    CdMaterialPass::HolographicDiffraction => (
                        [10.0, 0.98, 0.12, 0.90],
                        [1.0, 0.04, 1.60, 0.0],
                    ),
                    CdMaterialPass::ContactShadow => (
                        [11.0, 0.72, 1.0, 0.0],
                        [0.0, 1.0, 1.0, 0.0],
                    ),
                };

                let u = CdDrawUniforms {
                    mvp: (vp * model).to_cols_array_2d(),
                    model: model.to_cols_array_2d(),
                    camera_pos: [cam_pos.x, cam_pos.y, cam_pos.z, 1.0],
                    anim_params: [
                        self.time_secs,
                        self.cd_ctrl.bass_pulse,
                        self.cd_ctrl.cover_crossfade_alpha,
                        1.25,
                    ],
                    album_tint_color: album_tint,
                    hub_plastic_color: hub_tint,
                    material_params: mat_params,
                    optical_params: opt_params,
                    _pad: [0; 32],
                };
                gpu.queue.write_buffer(&self.cd_ub, (i * UNIFORM_STRIDE) as u64, bytemuck::bytes_of(&u));
            }

            let amb_u = AmbientUniforms {
                primary: [self.palette.primary[0], self.palette.primary[1], self.palette.primary[2], 1.0],
                secondary: [self.palette.secondary[0], self.palette.secondary[1], self.palette.secondary[2], 1.0],
                accent: [self.palette.accent[0], self.palette.accent[1], self.palette.accent[2], 1.0],
                params: [self.time_secs, w as f32 / h as f32, 0.0, 0.0],
            };
            gpu.queue.write_buffer(&self.ambient_ub, 0, bytemuck::bytes_of(&amb_u));

            let mut enc = gpu.device.create_command_encoder(&wgpu::CommandEncoderDescriptor {
                label: Some("l3-cd-enc"),
            });
            if draw_opaque_backdrop {
                let mut amb_rp = enc.begin_render_pass(&wgpu::RenderPassDescriptor {
                    label: Some("l3-cd-ambient-pass"),
                    color_attachments: &[Some(wgpu::RenderPassColorAttachment {
                        view,
                        resolve_target: None,
                        ops: wgpu::Operations {
                            load: wgpu::LoadOp::Clear(wgpu::Color::BLACK),
                            store: wgpu::StoreOp::Store,
                        },
                    })],
                    depth_stencil_attachment: None,
                    timestamp_writes: None,
                    occlusion_query_set: None,
                });
                amb_rp.set_pipeline(&self.ambient_pipeline);
                amb_rp.set_bind_group(0, &self.ambient_bg, &[]);
                amb_rp.draw(0..3, 0..1);
            }
            {
                let load_op = if draw_opaque_backdrop {
                    wgpu::LoadOp::Load
                } else {
                    wgpu::LoadOp::Clear(wgpu::Color::TRANSPARENT)
                };
                let mut rp = enc.begin_render_pass(&wgpu::RenderPassDescriptor {
                    label: Some("l3-cd-pass"),
                    color_attachments: &[Some(wgpu::RenderPassColorAttachment {
                        view: &self.msaa_view,
                        resolve_target: Some(view),
                        ops: wgpu::Operations {
                            load: wgpu::LoadOp::Clear(wgpu::Color::TRANSPARENT),
                            store: wgpu::StoreOp::Discard,
                        },
                    })],
                    depth_stencil_attachment: Some(wgpu::RenderPassDepthStencilAttachment {
                        view: &self.depth_view,
                        depth_ops: Some(wgpu::Operations {
                            load: wgpu::LoadOp::Clear(1.0),
                            store: wgpu::StoreOp::Store,
                        }),
                        stencil_ops: None,
                    }),
                    timestamp_writes: None,
                    occlusion_query_set: None,
                });

                for (i, mesh) in self.cd_meshes.iter().enumerate().take(MAX_CD_DRAWS) {
                    if !mesh.depth_write {
                        rp.set_pipeline(&self.cd_trans_twoside_pipeline);
                    } else if mesh.double_sided {
                        rp.set_pipeline(&self.cd_opaque_twoside_pipeline);
                    } else {
                        rp.set_pipeline(&self.cd_opaque_cull_pipeline);
                    }
                    rp.set_bind_group(0, &self.cd_bg, &[(i * UNIFORM_STRIDE) as u32]);
                    rp.set_vertex_buffer(0, mesh.vb.slice(..));
                    rp.set_index_buffer(mesh.ib.slice(..), wgpu::IndexFormat::Uint32);
                    rp.draw_indexed(0..mesh.index_count, 0, 0..1);
                }
            }
            gpu.queue.submit(Some(enc.finish()));
            return;
        }

        let root_rot = match self.mode {
            CarrierMode::Cassette => self.compute_cassette_root(),
            CarrierMode::Vinyl => self.compute_vinyl_root(),
            CarrierMode::Phonograph => self.compute_phonograph_root(),
            _ => {
                let carrier_scale = 1.18 * self.stage_scale.clamp(0.12, 1.25);
                Mat4::from_translation(Vec3::new(self.stage_ndc_offset[0], self.stage_ndc_offset[1], 0.0))
                    * Mat4::from_scale(Vec3::splat(carrier_scale))
                    * Mat4::from_rotation_y(self.rot_y.value)
                    * Mat4::from_rotation_x(self.rot_x.value)
            }
        };

        // (mesh, uniforms, is_transparent_twoside)
        let mut draws: Vec<(&GpuMesh, CarrierUniforms, bool)> = Vec::new();

        let make_u = |model: Mat4, tint: [f32; 4], mat: [f32; 4], flags: [f32; 4]| CarrierUniforms {
            mvp: (vp * model).to_cols_array_2d(),
            model: model.to_cols_array_2d(),
            camera_pos: [cam_pos.x, cam_pos.y, cam_pos.z, 1.0],
            light_dir: [0.55, 0.85, 0.9, 0.0],
            tint_color: tint,
            material_params: mat,
            flags,
            _pad: [0; 64],
        };

        match self.mode {
            CarrierMode::Cd => {
                // Dark tray + clear ribbed left spine
                draws.push((&self.mesh_cd_tray, make_u(root_rot, [0.09, 0.10, 0.13, 1.0], [0.45, 0.12, 0.0, 1.0], [0.0, self.time_secs, 0.0, 0.0]), false));
                draws.push((&self.mesh_cd_spine, make_u(root_rot * Mat4::from_translation(Vec3::new(-0.65, 0.0, 0.01)), [0.75, 0.82, 0.92, 0.45], [0.10, 0.2, 0.0, 0.45], [0.0, self.time_secs, 0.0, 0.0]), true));
                // Center hub + holographic CD disc + album center label
                let disc_m = root_rot * Mat4::from_translation(Vec3::new(0.06, 0.0, 0.048)) * Mat4::from_rotation_z(-self.disc_spin_rad);
                draws.push((&self.mesh_cd_disc, make_u(disc_m, [0.86, 0.90, 0.96, 1.0], [0.10, 0.90, 0.72, 1.0], [1.0, self.time_secs, 1.0, 0.0]), false));
                draws.push((&self.mesh_cd_label, make_u(disc_m * Mat4::from_translation(Vec3::new(0.0, 0.0, 0.004)), [1.0, 1.0, 1.0, 1.0], [0.35, 0.05, 0.0, 1.0], [1.0, self.time_secs, 0.0, 0.0]), false));
                // Hinged acrylic jewel lid + full-bleed cover
                let hinge = Mat4::from_translation(Vec3::new(-0.70, 0.0, 0.06))
                    * Mat4::from_rotation_y(-self.lid_open.value * 1.85)
                    * Mat4::from_translation(Vec3::new(0.70, 0.0, 0.0));
                let lid_m = root_rot * hinge;
                draws.push((&self.mesh_cd_cover, make_u(lid_m * Mat4::from_translation(Vec3::new(0.06, 0.0, 0.01)), [1.0, 1.0, 1.0, 1.0], [0.32, 0.05, 0.0, 1.0], [1.0, self.time_secs, 0.0, 0.0]), false));
                draws.push((&self.mesh_cd_lid, make_u(lid_m * Mat4::from_translation(Vec3::new(0.0, 0.0, 0.036)), [0.88, 0.92, 0.98, 1.0], [0.06, 0.16, 0.0, 0.22], [0.0, self.time_secs, 0.0, 0.0]), true));
            }
            CarrierMode::Vinyl => {
                // 1:1 Anatomical Technics SL-1200 MK2 / Reference Direct-Drive Vinyl Turntable
                let p = self.palette.vinyl_plinth;
                let deck_alloy = [
                    (0.58 + p[0] * 0.14).clamp(0.46, 0.76),
                    (0.60 + p[1] * 0.14).clamp(0.48, 0.78),
                    (0.64 + p[2] * 0.14).clamp(0.52, 0.82),
                    1.0,
                ];
                let tnrc_dark = [0.09, 0.095, 0.105, 1.0];
                let satin_silver = [0.83, 0.85, 0.89, 1.0];
                let mirror_chrome = [0.92, 0.94, 0.98, 1.0];
                let phono_gold = [0.94, 0.76, 0.34, 1.0];
                let strobe_gain = if self.is_playing { 1.0 } else { 0.72 };
                let neon_red = [1.0 * strobe_gain, 0.16 * strobe_gain, 0.05 * strobe_gain, 1.0];
                let quartz_green = [0.10, 0.96, 0.44, 1.0];
                let target_warm = [1.0, 0.84, 0.52, 1.0];
                let cartridge_ruby = [0.82, 0.11, 0.14, 1.0];

                // 1. Static Chassis, Isolation Feet, Controls, Tonearm Base & Emissive Indicators
                draws.push((&self.mesh_vinyl_deck, make_u(root_rot, deck_alloy, [0.24, 0.86, 0.0, 1.0], [0.0, self.time_secs, 0.0, 7.0]), false));
                draws.push((&self.mesh_vinyl_chassis_dark, make_u(root_rot, tnrc_dark, [0.58, 0.16, 0.0, 1.0], [0.0, self.time_secs, 0.0, 0.0]), false));
                draws.push((&self.mesh_vinyl_silver, make_u(root_rot, satin_silver, [0.19, 0.92, 0.0, 1.0], [0.0, self.time_secs, 0.0, 0.0]), false));
                draws.push((&self.mesh_vinyl_chrome, make_u(root_rot, mirror_chrome, [0.09, 0.97, 0.0, 1.0], [0.0, self.time_secs, 0.0, 0.0]), false));
                draws.push((&self.mesh_vinyl_gold, make_u(root_rot, phono_gold, [0.16, 0.94, 0.0, 1.0], [0.0, self.time_secs, 0.0, 0.0]), false));
                draws.push((&self.mesh_vinyl_led_red, make_u(root_rot, neon_red, [0.12, 0.0, 0.0, 1.0], [0.0, self.time_secs, 0.0, 6.0]), false));
                draws.push((&self.mesh_vinyl_led_green, make_u(root_rot, quartz_green, [0.12, 0.0, 0.0, 1.0], [0.0, self.time_secs, 0.0, 6.0]), false));
                draws.push((&self.mesh_vinyl_led_warm, make_u(root_rot, target_warm, [0.12, 0.0, 0.0, 1.0], [0.0, self.time_secs, 0.0, 6.0]), false));

                // 2. Clockwise 33-1/3 RPM (3.49 rad/s) Spinning Stroboscopic Platter + Rubber Mat + 12" LP + Live Album Label
                let spin_m = root_rot
                    * Mat4::from_translation(VINYL_PLATTER_CENTER)
                    * Mat4::from_rotation_y(-self.disc_spin_rad * 1.94);
                draws.push((&self.mesh_vinyl_platter, make_u(spin_m, [0.88, 0.90, 0.94, 1.0], [0.14, 0.95, 0.0, 1.0], [0.0, self.time_secs, 0.0, 4.0]), false));
                draws.push((&self.mesh_vinyl_mat, make_u(spin_m, [0.065, 0.070, 0.080, 1.0], [0.78, 0.05, 0.0, 1.0], [0.0, self.time_secs, 0.0, 0.0]), false));
                draws.push((&self.mesh_vinyl_disc, make_u(spin_m, [0.025, 0.026, 0.030, 1.0], [0.14, 0.12, 0.0, 1.0], [0.0, self.time_secs, 1.0, 5.0]), false));
                draws.push((&self.mesh_vinyl_label, make_u(spin_m, [1.0, 1.0, 1.0, 1.0], [0.34, 0.04, 0.0, 1.0], [1.0, self.time_secs, 0.0, 0.0]), false));

                // 3. Pivoting 230 mm Universal S-Tonearm, Gimbal Housing, Counterweight, SME Headshell & Cartridge
                let play_t = (self.tonearm_angle.value / 0.36).clamp(0.0, 1.0);
                let groove_progress = if self.is_playing {
                    0.5 + 0.5 * (self.time_secs * 0.11).sin()
                } else {
                    0.25
                };
                // Paused: parked on arm rest (yaw = 0.0, pitch = -0.038). Playing: tracks across LP grooves (yaw = -0.36 .. -0.46, pitch = 0.0).
                let yaw_y = (-0.36 - 0.095 * groove_progress) * play_t;
                let pitch_x = -0.038 * (1.0 - play_t);
                let arm_m = root_rot
                    * Mat4::from_translation(VINYL_TONEARM_PIVOT)
                    * Mat4::from_rotation_y(yaw_y)
                    * Mat4::from_rotation_x(pitch_x);
                draws.push((&self.mesh_vinyl_arm_chrome, make_u(arm_m, mirror_chrome, [0.09, 0.97, 0.0, 1.0], [0.0, self.time_secs, 0.0, 0.0]), false));
                draws.push((&self.mesh_vinyl_arm_dark, make_u(arm_m, [0.12, 0.13, 0.15, 1.0], [0.32, 0.42, 0.0, 1.0], [0.0, self.time_secs, 0.0, 0.0]), false));
                draws.push((&self.mesh_vinyl_cartridge, make_u(arm_m, cartridge_ruby, [0.20, 0.18, 0.0, 1.0], [0.0, self.time_secs, 0.0, 0.0]), false));

                // 4. Hinged Molded Smoked-Clear PMMA Acrylic Dust Cover (click turntable to open/close!)
                let cover_rad = self.vinyl_cover_open.value.clamp(0.0, 1.15) * 0.82;
                let cover_m = root_rot
                    * Mat4::from_translation(VINYL_DUST_COVER_HINGE)
                    * Mat4::from_rotation_x(-cover_rad);
                draws.push((&self.mesh_vinyl_dust_hw, make_u(cover_m, [0.18, 0.19, 0.22, 1.0], [0.30, 0.70, 0.0, 1.0], [0.0, self.time_secs, 0.0, 0.0]), false));
                draws.push((&self.mesh_vinyl_dust_cover, make_u(cover_m, [0.84, 0.89, 0.96, 1.0], [0.05, 0.12, 0.0, 0.12], [0.0, self.time_secs, 0.0, 0.0]), true));
            }
            CarrierMode::Phonograph => {
                // 1:1 Anatomical Antique External-Horn Disc Gramophone (Victor / HMV Monarch architecture)
                let p = self.palette.vinyl_plinth;
                // Rich satin mahogany/walnut cabinet modulated gently by album warmth (flags.w = 1.0 -> 3D wood grain)
                let wood_cabinet_col = [
                    (0.36 + p[0] * 0.18).clamp(0.28, 0.52),
                    (0.15 + p[1] * 0.10).clamp(0.11, 0.28),
                    (0.07 + p[2] * 0.06).clamp(0.05, 0.16),
                    1.0,
                ];
                let wood_grip_col = [
                    wood_cabinet_col[0] * 0.82,
                    wood_cabinet_col[1] * 0.80,
                    wood_cabinet_col[2] * 0.78,
                    1.0,
                ];
                let dark_cast_bronze = [0.15, 0.13, 0.11, 1.0];
                let antique_brass = [0.90, 0.71, 0.33, 1.0];
                let horn_outer_brass = [0.93, 0.74, 0.34, 1.0];
                let horn_inner_brass = [0.86, 0.62, 0.24, 1.0];
                let polished_nickel = [0.88, 0.90, 0.94, 1.0];
                let baize_green_felt = [0.07, 0.29, 0.16, 1.0];
                let shellac_black = [0.05, 0.05, 0.06, 1.0];
                let mica_diaphragm = [0.93, 0.90, 0.83, 0.94];

                // 1. Static cabinet, turned crank grip, cast back bracket, brass & nickel hardware
                draws.push((&self.mesh_gramo_cabinet, make_u(root_rot, wood_cabinet_col, [0.28, 0.06, 0.0, 1.0], [0.0, self.time_secs, 0.0, 1.0]), false));
                draws.push((&self.mesh_gramo_crank_grip, make_u(root_rot, wood_grip_col, [0.30, 0.05, 0.0, 1.0], [0.0, self.time_secs, 0.0, 1.0]), false));
                draws.push((&self.mesh_gramo_bracket, make_u(root_rot, dark_cast_bronze, [0.34, 0.74, 0.0, 1.0], [0.0, self.time_secs, 0.0, 0.0]), false));
                draws.push((&self.mesh_gramo_brass, make_u(root_rot, antique_brass, [0.18, 0.92, 0.0, 1.0], [0.0, self.time_secs, 0.0, 2.0]), false));
                draws.push((&self.mesh_gramo_chrome, make_u(root_rot, polished_nickel, [0.13, 0.95, 0.0, 1.0], [0.0, self.time_secs, 0.0, 0.0]), false));

                // 2. 10-Petal Scalloped Morning-Glory Horn (subtle acoustic micro-resonance when playing)
                let horn_vib = if self.is_playing {
                    0.0035 * (self.time_secs * 19.0).sin() + 0.0020 * (self.time_secs * 31.0).cos()
                } else {
                    0.0
                };
                let horn_pivot = Vec3::new(0.0, 0.455, -0.265);
                let horn_m = root_rot
                    * Mat4::from_translation(horn_pivot)
                    * Mat4::from_rotation_x(horn_vib)
                    * Mat4::from_translation(-horn_pivot);
                draws.push((&self.mesh_gramo_horn_inner, make_u(horn_m, horn_inner_brass, [0.14, 0.94, 0.0, 1.0], [0.0, self.time_secs, 0.0, 2.0]), false));
                draws.push((&self.mesh_gramo_horn_outer, make_u(horn_m, horn_outer_brass, [0.16, 0.93, 0.0, 1.0], [0.0, self.time_secs, 0.0, 2.0]), false));

                // 3. Horizontally spinning cast platter + green baize felt + 78-RPM grooved shellac record + live album label
                let spin_m = Mat4::from_rotation_y(-self.disc_spin_rad * 1.35);
                let platter_base = root_rot * Mat4::from_translation(GRAMO_PLATTER_CENTER + Vec3::new(0.0, 0.002, 0.0)) * spin_m;
                let felt_m = root_rot * Mat4::from_translation(GRAMO_PLATTER_CENTER + Vec3::new(0.0, 0.022, 0.0)) * spin_m;
                let disc_m = root_rot * Mat4::from_translation(GRAMO_PLATTER_CENTER + Vec3::new(0.0, 0.032, 0.0)) * spin_m;
                let label_m = root_rot * Mat4::from_translation(GRAMO_PLATTER_CENTER + Vec3::new(0.0, 0.030, 0.0)) * spin_m;

                draws.push((&self.mesh_gramo_platter, make_u(platter_base, polished_nickel, [0.16, 0.94, 0.0, 1.0], [0.0, self.time_secs, 0.0, 0.0]), false));
                draws.push((&self.mesh_gramo_felt, make_u(felt_m, baize_green_felt, [0.86, 0.04, 0.0, 1.0], [0.0, self.time_secs, 0.0, 3.0]), false));
                draws.push((&self.mesh_gramo_disc, make_u(disc_m, shellac_black, [0.20, 0.16, 0.0, 1.0], [0.0, self.time_secs, 1.0, 0.0]), false));
                draws.push((&self.mesh_gramo_label, make_u(label_m, [1.0, 1.0, 1.0, 1.0], [0.38, 0.05, 0.0, 1.0], [1.0, self.time_secs, 0.0, 0.0]), false));

                // 4. Pivoting tapered gooseneck tonearm + Exhibition mica soundbox + steel stylus tracking the groove
                let play_t = (self.tonearm_angle.value / 0.36).clamp(0.0, 1.0);
                let groove_drift = if self.is_playing {
                    0.045 * (self.time_secs * 0.16).sin()
                } else {
                    0.0
                };
                let yaw_y = 0.58 * (1.0 - play_t) + (0.28 + groove_drift) * play_t;
                let pitch_x = -0.075 * (1.0 - play_t) + (-0.012) * play_t;
                let arm_m = root_rot
                    * Mat4::from_translation(GRAMO_TONEARM_PIVOT)
                    * Mat4::from_rotation_y(yaw_y)
                    * Mat4::from_rotation_x(pitch_x);
                draws.push((&self.mesh_gramo_tonearm, make_u(arm_m, polished_nickel, [0.14, 0.95, 0.0, 1.0], [0.0, self.time_secs, 0.0, 0.0]), false));
                draws.push((&self.mesh_gramo_mica, make_u(arm_m, mica_diaphragm, [0.22, 0.08, 0.0, 0.94], [0.0, self.time_secs, 0.0, 0.0]), true));
            }
            CarrierMode::Cassette => {
                // =========================================================================
                // Pure Colored-Transparent 1:1 Compact Cassette
                // - All 5 styles feature colored-transparent crystal windows harmonized with the cover!
                // - Zero opaque black bridge blocks or clunky UI buttons!
                // - Symmetrical & scaled dynamically to PlayerCard below!
                // =========================================================================
                let cc = self.palette.cassette_crystal;
                let ca = self.palette.cassette_accent;

                let (shell_col, shell_alpha, shell_irid, reel_col, clamp_col) = match self.cassette_style % 5 {
                    0 => (
                        // Style 0 (Default): Pure Cover-Extracted Jewel Crystal!
                        [cc[0], cc[1], cc[2], 1.0],
                        0.28,
                        0.0,
                        [ca[0], ca[1], ca[2], 1.0],
                        [cc[0], cc[1], cc[2], 1.0],
                    ),
                    1 => (
                        // Style 1: Warm Sunset-Amber Cover-Harmonized Crystal!
                        [
                            (cc[0] * 0.45 + 0.52).clamp(0.35, 0.98),
                            (cc[1] * 0.45 + 0.22).clamp(0.18, 0.72),
                            (cc[2] * 0.35 + 0.08).clamp(0.08, 0.55),
                            1.0,
                        ],
                        0.29,
                        0.0,
                        [0.92, 0.78, 0.52, 1.0],
                        [0.95, 0.32, 0.16, 1.0],
                    ),
                    2 => (
                        // Style 2: Glacial Optical Clear Crystal Kissed by Cover Hue!
                        [
                            cc[0] * 0.38 + 0.54,
                            cc[1] * 0.38 + 0.58,
                            cc[2] * 0.38 + 0.61,
                            1.0,
                        ],
                        0.20,
                        0.0,
                        [0.88, 0.91, 0.96, 1.0],
                        [cc[0], cc[1], cc[2], 1.0],
                    ),
                    3 => (
                        // Style 3: Deep Smoked Cover-Tinted Obsidian Crystal + 24K Gold Open-Reels!
                        [
                            (cc[0] * 0.58 + 0.04).clamp(0.08, 0.62),
                            (cc[1] * 0.58 + 0.04).clamp(0.08, 0.62),
                            (cc[2] * 0.58 + 0.06).clamp(0.10, 0.66),
                            1.0,
                        ],
                        0.34,
                        0.0,
                        [0.93, 0.76, 0.38, 1.0],
                        [0.92, 0.72, 0.28, 1.0],
                    ),
                    _ => (
                        // Style 4: Cyber-Aurora Iridescent Cover Crystal!
                        [
                            (cc[0] * 0.75 + 0.22).clamp(0.25, 0.98),
                            (cc[1] * 0.75 + 0.18).clamp(0.20, 0.96),
                            (cc[2] * 0.75 + 0.25).clamp(0.28, 0.98),
                            1.0,
                        ],
                        0.25,
                        0.26,
                        [ca[0], ca[1], ca[2], 1.0],
                        [cc[0], cc[1], cc[2], 1.0],
                    ),
                };

                let skeleton_col = [
                    (0.56 + cc[0] * 0.22).clamp(0.42, 0.84),
                    (0.58 + cc[1] * 0.22).clamp(0.44, 0.86),
                    (0.62 + cc[2] * 0.22).clamp(0.48, 0.90),
                    1.0,
                ];
                // Internal corner fastening pillars match the shell's deep crystal hue (never stark grey!)
                let fastener_col = [
                    (shell_col[0] * 0.68 + 0.14).clamp(0.16, 0.86),
                    (shell_col[1] * 0.68 + 0.14).clamp(0.16, 0.86),
                    (shell_col[2] * 0.68 + 0.16).clamp(0.18, 0.88),
                    1.0,
                ];
                let dark_internal = [0.08, 0.085, 0.098, 1.0];
                let mirror_chrome = [0.91, 0.93, 0.97, 1.0];
                let copper_col = [0.90, 0.54, 0.28, 1.0];
                let pad_felt = [0.76, 0.70, 0.62, 1.0];
                let hub_ivory = [0.94, 0.94, 0.95, 1.0];
                let ferric_tape = [0.075, 0.045, 0.032, 1.0];

                let explode_z = self.cassette_open.value.clamp(0.0, 1.15) * 0.22;
                let front_m = root_rot * Mat4::from_translation(Vec3::new(0.0, 0.0, explode_z));
                let cover_press_z = -self.cassette_cover_press.value.clamp(0.0, 1.2) * (0.65 * CASS_MM);
                let front_cov_m = front_m * Mat4::from_translation(Vec3::new(0.0, 0.0, cover_press_z));

                // Exact Zero-Slip Physical Kinematics (`v = 47.88 mm/s = 4.79 cm/s`, `omega = v / R`):
                let total_spin = self.disc_spin_rad + self.cassette_manual_spin;
                let linear_mm = total_spin * 26.6;
                let theta_left = linear_mm / REEL_LEFT_PACK_RADIUS_MM;
                let theta_right = linear_mm / REEL_RIGHT_PACK_RADIUS_MM;
                let theta_roller = linear_mm / GUIDE_ROLLER_RADIUS_MM;
                let tape_uv_scroll = linear_mm / 20.0;

                // 1. All-Internal Skeleton, Harmonized Fastener Pillars, Copper Spring, Felt Pad & Zero-Slip Tape Path
                draws.push((&self.mesh_cass_skeleton, make_u(root_rot, skeleton_col, [0.22, 0.86, 0.0, 1.0], [0.0, self.time_secs, 0.0, 7.0]), false));
                draws.push((&self.mesh_cass_fasteners, make_u(root_rot, fastener_col, [0.24, 0.65, 0.0, 1.0], [0.0, self.time_secs, 0.0, 0.0]), false));
                draws.push((&self.mesh_cass_dark, make_u(root_rot, dark_internal, [0.46, 0.22, 0.0, 1.0], [0.0, self.time_secs, 0.0, 0.0]), false));
                draws.push((&self.mesh_cass_pins_chrome, make_u(root_rot, mirror_chrome, [0.11, 0.96, 0.0, 1.0], [0.0, self.time_secs, 0.0, 0.0]), false));
                draws.push((&self.mesh_cass_copper, make_u(root_rot, copper_col, [0.18, 0.92, 0.0, 1.0], [0.0, self.time_secs, 0.0, 0.0]), false));
                draws.push((&self.mesh_cass_felt, make_u(root_rot, pad_felt, [0.88, 0.02, 0.0, 1.0], [0.0, self.time_secs, 0.0, 3.0]), false));
                draws.push((&self.mesh_cass_tape_path, make_u(root_rot, ferric_tape, [0.20, 0.34, 0.0, 1.0], [0.0, tape_uv_scroll, 0.0, 9.0]), false));

                // 2. Zero-Slip Differential CCW Spools & Smooth-Barrel Corner Guide Rollers
                let reel_l_m = root_rot
                    * Mat4::from_translation(CASSETTE_LEFT_REEL)
                    * Mat4::from_rotation_z(theta_left);
                let reel_r_m = root_rot
                    * Mat4::from_translation(CASSETTE_RIGHT_REEL)
                    * Mat4::from_rotation_z(theta_right);
                let roller_l_m = root_rot
                    * Mat4::from_translation(CASSETTE_LEFT_ROLLER)
                    * Mat4::from_rotation_z(theta_roller);
                let roller_r_m = root_rot
                    * Mat4::from_translation(CASSETTE_RIGHT_ROLLER)
                    * Mat4::from_rotation_z(theta_roller);

                draws.push((&self.mesh_cass_pack_l, make_u(reel_l_m, ferric_tape, [0.19, 0.32, 0.0, 1.0], [0.0, tape_uv_scroll, 0.0, 9.0]), false));
                draws.push((&self.mesh_cass_pack_r, make_u(reel_r_m, ferric_tape, [0.19, 0.32, 0.0, 1.0], [0.0, tape_uv_scroll, 0.0, 9.0]), false));
                draws.push((&self.mesh_cass_hub, make_u(reel_l_m, hub_ivory, [0.26, 0.06, 0.0, 1.0], [0.0, self.time_secs, 0.0, 0.0]), false));
                draws.push((&self.mesh_cass_hub, make_u(reel_r_m, hub_ivory, [0.26, 0.06, 0.0, 1.0], [0.0, self.time_secs, 0.0, 0.0]), false));
                draws.push((&self.mesh_cass_clamp, make_u(reel_l_m, clamp_col, [0.22, 0.30, 0.0, 1.0], [0.0, self.time_secs, 0.0, 0.0]), false));
                draws.push((&self.mesh_cass_clamp, make_u(reel_r_m, clamp_col, [0.22, 0.30, 0.0, 1.0], [0.0, self.time_secs, 0.0, 0.0]), false));
                draws.push((&self.mesh_cass_flange, make_u(reel_l_m, reel_col, [0.15, 0.94, 0.0, 1.0], [0.0, self.time_secs, 0.0, 8.0]), false));
                draws.push((&self.mesh_cass_flange, make_u(reel_r_m, reel_col, [0.15, 0.94, 0.0, 1.0], [0.0, self.time_secs, 0.0, 8.0]), false));
                draws.push((&self.mesh_cass_roller, make_u(roller_l_m, hub_ivory, [0.25, 0.05, 0.0, 1.0], [0.0, self.time_secs, 0.0, 0.0]), false));
                draws.push((&self.mesh_cass_roller, make_u(roller_r_m, hub_ivory, [0.25, 0.05, 0.0, 1.0], [0.0, self.time_secs, 0.0, 0.0]), false));

                // 3. Side-B Ultra-HD SDF-Masked Center-Cropped Cover (`Mode 12` direct `artwork_tex`!) & Side-A 1:1 Square Cover
                draws.push((&self.mesh_cass_back_card, make_u(root_rot, [1.0, 1.0, 1.0, 1.0], [0.16, 0.04, 0.0, 1.0], [1.0, self.time_secs, 0.0, 12.0]), false));
                draws.push((&self.mesh_cass_cover_front, make_u(front_cov_m, [1.0, 1.0, 1.0, 1.0], [0.18, 0.04, 0.0, 1.0], [1.0, self.time_secs, 0.0, 0.0]), false));

                // 4. Flush Colored-Transparent Crystal Rear & Front Shell Halves
                draws.push((&self.mesh_cass_shell_rear, make_u(root_rot, shell_col, [0.07, 0.14, shell_irid, shell_alpha], [0.0, self.time_secs, 0.0, 10.0]), true));
                draws.push((&self.mesh_cass_shell_front, make_u(front_m, shell_col, [0.07, 0.14, shell_irid, shell_alpha], [0.0, self.time_secs, 0.0, 10.0]), true));
            }
            CarrierMode::DynamicCover => {}
        }

        let amb_u = AmbientUniforms {
            primary: [self.palette.primary[0], self.palette.primary[1], self.palette.primary[2], 1.0],
            secondary: [self.palette.secondary[0], self.palette.secondary[1], self.palette.secondary[2], 1.0],
            accent: [self.palette.accent[0], self.palette.accent[1], self.palette.accent[2], 1.0],
            params: [self.time_secs, w as f32 / h as f32, 0.0, 0.0],
        };
        gpu.queue.write_buffer(&self.ambient_ub, 0, bytemuck::bytes_of(&amb_u));

        for (i, (_, u, _)) in draws.iter().enumerate().take(MAX_DRAWS) {
            gpu.queue.write_buffer(&self.carrier_ub, (i * UNIFORM_STRIDE) as u64, bytemuck::bytes_of(u));
        }

        let mut enc = gpu.device.create_command_encoder(&wgpu::CommandEncoderDescriptor { label: Some("l3-carrier-enc") });
        if draw_opaque_backdrop {
            let mut amb_rp = enc.begin_render_pass(&wgpu::RenderPassDescriptor {
                label: Some("l3-ambient-pass"),
                color_attachments: &[Some(wgpu::RenderPassColorAttachment {
                    view,
                    resolve_target: None,
                    ops: wgpu::Operations { load: wgpu::LoadOp::Clear(wgpu::Color::BLACK), store: wgpu::StoreOp::Store },
                })],
                depth_stencil_attachment: None,
                timestamp_writes: None,
                occlusion_query_set: None,
            });
            amb_rp.set_pipeline(&self.ambient_pipeline);
            amb_rp.set_bind_group(0, &self.ambient_bg, &[]);
            amb_rp.draw(0..3, 0..1);
        }
        {
            let mut rp = enc.begin_render_pass(&wgpu::RenderPassDescriptor {
                label: Some("l3-carrier-pass"),
                color_attachments: &[Some(wgpu::RenderPassColorAttachment {
                    view: &self.msaa_view,
                    resolve_target: Some(view),
                    ops: wgpu::Operations { load: wgpu::LoadOp::Clear(wgpu::Color::TRANSPARENT), store: wgpu::StoreOp::Discard },
                })],
                depth_stencil_attachment: Some(wgpu::RenderPassDepthStencilAttachment {
                    view: &self.depth_view,
                    depth_ops: Some(wgpu::Operations { load: wgpu::LoadOp::Clear(1.0), store: wgpu::StoreOp::Store }),
                    stencil_ops: None,
                }),
                timestamp_writes: None,
                occlusion_query_set: None,
            });
            // Pass 1: Opaque back-culled depth-writing meshes (all bind full-res `carrier_bg`!)
            rp.set_pipeline(&self.carrier_pipeline);
            for (i, (mesh, _, is_trans)) in draws.iter().enumerate().take(MAX_DRAWS) {
                if *is_trans {
                    continue;
                }
                rp.set_bind_group(0, &self.carrier_bg, &[(i * UNIFORM_STRIDE) as u32]);
                rp.set_vertex_buffer(0, mesh.vb.slice(..));
                rp.set_index_buffer(mesh.ib.slice(..), wgpu::IndexFormat::Uint16);
                rp.draw_indexed(0..mesh.index_count, 0, 0..1);
            }
            // Pass 2: Transparent two-sided non-depth-writing acrylic / mica meshes
            rp.set_pipeline(&self.carrier_trans_pipeline);
            for (i, (mesh, _, is_trans)) in draws.iter().enumerate().take(MAX_DRAWS) {
                if !*is_trans {
                    continue;
                }
                rp.set_bind_group(0, &self.carrier_bg, &[(i * UNIFORM_STRIDE) as u32]);
                rp.set_vertex_buffer(0, mesh.vb.slice(..));
                rp.set_index_buffer(mesh.ib.slice(..), wgpu::IndexFormat::Uint16);
                rp.draw_indexed(0..mesh.index_count, 0, 0..1);
            }
        }
        gpu.queue.submit(Some(enc.finish()));
    }
}

//! Native Direct3D 11 + HLSL Atrium Liquid Glass Engine (`atrium_glass.rs`).
//!
//! 1:1 faithful implementation of `atrium-desktop`'s full Liquid Glass pipeline:
//! - Self-excluded live desktop capture via `IDXGIOutput5::DuplicateOutput1` + `WCA_EXCLUDED_FROM_DDA = 24`
//!   (keeping Dynamic Island visible to screenshots/OBS!) with automatic GDI/WDA fallback.
//! - Live GPU scene compositor (`atrium_scene_compose.hlsl`) for zero-copy in-app MainWindow & modal backdrops.
//! - Padded (`kPad = 64 px`) & 64-px grid-aligned ROI (`alignedBackdrop`) + `atrium_backdrop_edge.hlsl` border clamp.
//! - Hardware `GenerateMips` + 5-tap cross filter + circular lens cross-section refraction + RGB chromatic dispersion
//!   + pre-tint Vibrancy boost + dual-side Fresnel rim + anti-muddy bevel + soft drop shadow + press `Ripple`
//!   + `C3` smooth union `smin` (`PartRect[10]`) + analytical `G3` implicit contour (`atrium_glass.hlsl`).
//! - `16x16` GPU compute echo detector (`atrium_compare.hlsl`) + 3-slot `D3D11_MAP_FLAG_DO_NOT_WAIT` readback
//!   feeding `20 DIP` regional `InkGrid` with dual-threshold hysteresis (`0.50` / `0.42`) & `250 ms` settle debounce.

use std::collections::{HashMap, VecDeque};
use std::ffi::{CStr, c_void};
use std::mem::{size_of, zeroed};
use std::ptr::null_mut;
use std::sync::{Mutex, OnceLock};
use std::time::Instant;

use windows::Win32::Foundation::{BOOL, HMODULE, HWND, LUID, POINT, RECT};
use windows::Win32::Graphics::Direct3D::Fxc::{D3DCompile, D3DCOMPILE_OPTIMIZATION_LEVEL3};
use windows::Win32::Graphics::Direct3D::{
    D3D_DRIVER_TYPE_HARDWARE, D3D_FEATURE_LEVEL_11_0, D3D_FEATURE_LEVEL_11_1,
    D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST, ID3DBlob,
};
use windows::Win32::Graphics::Direct3D11::*;
use windows::Win32::Graphics::Dxgi::Common::*;
use windows::Win32::Graphics::Dxgi::*;
use windows::Win32::Graphics::Gdi::{
    BI_RGB, BITMAPINFO, BITMAPINFOHEADER, BitBlt, CreateCompatibleDC, CreateDIBSection,
    DIB_RGB_COLORS, DeleteDC, DeleteObject, GetDC, GetMonitorInfoW, HMONITOR, MONITOR_DEFAULTTONEAREST,
    MONITORINFO, ReleaseDC, SRCCOPY, SelectObject,
};
use windows::Win32::System::LibraryLoader::{GetModuleHandleW, GetProcAddress};
use windows::Win32::UI::WindowsAndMessaging::{
    SetWindowDisplayAffinity, WDA_EXCLUDEFROMCAPTURE, WDA_NONE,
};
use windows::core::{GUID, Interface, PCSTR, s, w};

const GLASS_HLSL: &str = include_str!("atrium_glass.hlsl");
const EDGE_HLSL: &str = include_str!("atrium_backdrop_edge.hlsl");
const COMPARE_HLSL: &str = include_str!("atrium_compare.hlsl");
const SCENE_COMPOSE_HLSL: &str = include_str!("atrium_scene_compose.hlsl");

pub const K_PAD: i32 = 64;
const K_COMPARE_GROUP: u32 = 16;
const K_SLOTS: usize = 3;
pub const K_MAX_GLASS_PARTS: usize = 10;
const K_DARK_INK_ABOVE: f32 = 0.50;
const K_LIGHT_INK_BELOW: f32 = 0.42;
const K_DESKTOP_SETTLE_MS: f64 = 250.0;
const WCA_EXCLUDED_FROM_DDA: u32 = 24;
const E_SURFACE_CONTENTS_LOST: i32 = 0x802B_0020u32 as i32;

const IID_ISURFACE_IMAGE_SOURCE_NATIVE: GUID =
    GUID::from_u128(0xe4cecd6c_f14b_4f46_83c3_8bbda27c6504);

#[repr(C)]
struct ISurfaceImageSourceNativeVtbl {
    query_interface: unsafe extern "system" fn(*mut c_void, *const GUID, *mut *mut c_void) -> i32,
    add_ref: unsafe extern "system" fn(*mut c_void) -> u32,
    release: unsafe extern "system" fn(*mut c_void) -> u32,
    set_device: unsafe extern "system" fn(*mut c_void, *mut c_void) -> i32,
    begin_draw: unsafe extern "system" fn(*mut c_void, RECT, *mut *mut c_void, *mut POINT) -> i32,
    end_draw: unsafe extern "system" fn(*mut c_void) -> i32,
}

#[repr(C)]
struct RawSurfaceImageSourceNative {
    vtbl: *const ISurfaceImageSourceNativeVtbl,
}

#[repr(C)]
struct WindowCompositionAttribData {
    attrib: u32,
    pv_data: *mut c_void,
    cb_data: usize,
}

type SetWindowCompositionAttributeFn =
    unsafe extern "system" fn(HWND, *mut WindowCompositionAttribData) -> BOOL;

fn get_set_window_composition_attribute() -> Option<SetWindowCompositionAttributeFn> {
    static FN_CELL: OnceLock<Option<SetWindowCompositionAttributeFn>> = OnceLock::new();
    *FN_CELL.get_or_init(|| unsafe {
        let hmod: HMODULE = GetModuleHandleW(w!("user32.dll")).ok()?;
        let proc = GetProcAddress(hmod, s!("SetWindowCompositionAttribute"))?;
        Some(std::mem::transmute::<
            unsafe extern "system" fn() -> isize,
            SetWindowCompositionAttributeFn,
        >(proc))
    })
}

/// Exact 528-byte HLSL `cbuffer GlassParams : register(b0)` layout.
#[repr(C)]
#[derive(Clone, Copy, PartialEq)]
pub struct GlassParams {
    pub size: [f32; 2],
    pub roi_origin: [f32; 2],
    pub roi_size: [f32; 2],
    pub radius: f32,
    pub edge: f32,
    pub refract: f32,
    pub dispersion: f32,
    pub blur_lod: f32,
    pub tint_mix: f32,
    pub tint: [f32; 4],
    pub highlight: f32,
    pub shadow: f32,
    pub light_dir: [f32; 2],
    pub inset: f32,
    pub blur_mix: f32,
    pub fade: f32,
    pub rotate: f32,
    pub shape: [f32; 4],
    pub ripple: [f32; 4],
    pub part_rect: [[f32; 4]; K_MAX_GLASS_PARTS],
    pub part_radii: [[f32; 4]; K_MAX_GLASS_PARTS],
    pub part_count: f32,
    pub melt: f32,
    pub part_mix: f32,
    pub pad1: f32,
    pub tail: [f32; 4],
    pub wave: [f32; 4],
    pub from_area: [f32; 4],
    pub from_area_offset: [f32; 2],
    pub pad2: [f32; 2],
}

const _: () = assert!(size_of::<GlassParams>() == 528);

impl Default for GlassParams {
    fn default() -> Self {
        Self {
            size: [0.0, 0.0],
            roi_origin: [0.0, 0.0],
            roi_size: [1.0, 1.0],
            radius: 22.0,
            edge: 24.0,
            refract: 30.0,
            dispersion: 0.30,
            blur_lod: 3.25,
            tint_mix: 0.06,
            tint: [1.0, 1.0, 1.0, 1.0],
            highlight: 0.80,
            shadow: 0.28,
            light_dir: [-0.6, -0.8],
            inset: 14.0,
            blur_mix: 1.0,
            fade: 0.0,
            rotate: 0.0,
            shape: [0.0, 0.0, 0.0, 0.0],
            ripple: [0.0, 0.0, 0.0, 0.0],
            part_rect: [[0.0; 4]; K_MAX_GLASS_PARTS],
            part_radii: [[0.0; 4]; K_MAX_GLASS_PARTS],
            part_count: 0.0,
            melt: 0.0,
            part_mix: 0.0,
            pad1: 0.0,
            tail: [0.0; 4],
            wave: [0.0; 4],
            from_area: [1.0, 0.0, 0.0, 1.0],
            from_area_offset: [0.0, 0.0],
            pad2: [0.0, 0.0],
        }
    }
}

/// Compact C# FFI descriptor for rendering a surface frame.
#[repr(C)]
#[derive(Clone, Copy)]
pub struct GlassRenderRequest {
    pub backdrop_kind: i32, // 0 = MainScene, 1 = ModalScene, 2 = LiveDesktopCapture
    pub src_x: i32,         // physical px X inside backdrop (or screen physical X for desktop)
    pub src_y: i32,         // physical px Y inside backdrop (or screen physical Y for desktop)
    pub comp_scale_x: f32,  // SwapChainPanel.CompositionScaleX
    pub comp_scale_y: f32,  // SwapChainPanel.CompositionScaleY
    pub radius_px: f32,
    pub edge_px: f32,
    pub refract_px: f32,
    pub dispersion: f32,
    pub blur: f32,          // 0..1 Atrium blur parameter -> BlurLod = 1 + 4.5*blur, BlurMix = min(1, blur*4)
    pub tint_mix: f32,      // 1.0 - transparency (e.g. 0.05 for Liquid, 0.18 for Frosted)
    pub tint_r: f32,
    pub tint_g: f32,
    pub tint_b: f32,
    pub highlight: f32,
    pub shadow: f32,
    pub inset_px: f32,
    pub fade: f32,
    pub rotate_rad: f32,
    pub shape_l: f32,       // if shape_r <= shape_l, defaults to (inset, inset, w-inset, h-inset)
    pub shape_t: f32,
    pub shape_r: f32,
    pub shape_b: f32,
    pub ripple_x: f32,
    pub ripple_y: f32,
    pub ripple_r: f32,
    pub ripple_a: f32,
    pub wave_x: f32,
    pub wave_w: f32,
    pub wave_h: f32,
    pub wave_y: f32,
    pub flow_phase: f32,
    pub vel_x: f32,
    pub vel_y: f32,
    pub part_count: i32,
    pub melt_px: f32,
    pub part_mix: f32,
    pub part_rects: [[f32; 4]; 4], // optional up to 4 smin sub-parts via compact FFI
    pub part_radii: [[f32; 4]; 4],
}

#[repr(C)]
#[derive(Clone, Copy, Default)]
struct SceneComposeParams {
    win_size: [f32; 2],
    cover_size: [f32; 2],
    stop1: [f32; 4],
    stop2: [f32; 4],
    stop3: [f32; 4],
    orb1: [f32; 4],
    orb2: [f32; 4],
    stage_rect: [f32; 4],
    overlay_rect: [f32; 4],
    mode: f32,
    stage_visible: f32,
    modal_dim: f32,
    has_overlay_snap: f32,
    has_ambient_snap: f32,
    has_unified_tex: f32,
    scene_pad: [f32; 2],
    motion_video_params: [f32; 4],
}

const _: () = assert!(size_of::<SceneComposeParams>() == 176);

struct StagingSlot {
    counters: ID3D11Buffer,
    grid: ID3D11Texture2D,
    origin: POINT,
}

#[derive(Clone, Default)]
struct ReadbackData {
    changed: bool,
    grid_w: usize,
    grid_h: usize,
    cell_x: f32,
    cell_y: f32,
    origin: POINT,
    luma: Vec<f32>,
}

impl ReadbackData {
    fn region_luma(&self, x0: f32, y0: f32, x1: f32, y1: f32) -> f32 {
        if self.luma.is_empty() || self.grid_w == 0 || self.grid_h == 0 {
            return 0.35;
        }
        let gx0 = ((x0 / self.cell_x.max(1.0)).floor() as isize).clamp(0, self.grid_w as isize - 1) as usize;
        let gx1 = ((x1 / self.cell_x.max(1.0)).floor() as isize).clamp(0, self.grid_w as isize - 1) as usize;
        let gy0 = ((y0 / self.cell_y.max(1.0)).floor() as isize).clamp(0, self.grid_h as isize - 1) as usize;
        let gy1 = ((y1 / self.cell_y.max(1.0)).floor() as isize).clamp(0, self.grid_h as isize - 1) as usize;
        let mut sum = 0.0f32;
        let mut n = 0usize;
        for y in gy0..=gy1.max(gy0) {
            for x in gx0..=gx1.max(gx0) {
                sum += self.luma[y * self.grid_w + x];
                n += 1;
            }
        }
        if n > 0 { sum / (n as f32) } else { 0.35 }
    }
}

/// 20 DIP spatial luminance grid with Atrium's 0.50 / 0.42 dual-threshold hysteresis.
#[derive(Clone, Default)]
pub struct InkGrid {
    pub w: usize,
    pub h: usize,
    pub cell_x: f32,
    pub cell_y: f32,
    pub dark: Vec<u8>,
    pub luma: Vec<f32>,
}

impl InkGrid {
    pub fn query_rect(&self, x0: f32, y0: f32, x1: f32, y1: f32) -> (bool, f32) {
        if self.dark.is_empty() || self.w == 0 || self.h == 0 {
            return (false, 0.25);
        }
        let gx0 = ((x0 / self.cell_x.max(1.0)).floor() as isize).clamp(0, self.w as isize - 1) as usize;
        let gx1 = ((x1 / self.cell_x.max(1.0)).floor() as isize).clamp(0, self.w as isize - 1) as usize;
        let gy0 = ((y0 / self.cell_y.max(1.0)).floor() as isize).clamp(0, self.h as isize - 1) as usize;
        let gy1 = ((y1 / self.cell_y.max(1.0)).floor() as isize).clamp(0, self.h as isize - 1) as usize;
        let mut dark_votes = 0usize;
        let mut total = 0usize;
        let mut luma_vals = Vec::with_capacity(16);
        for y in gy0..=gy1.max(gy0) {
            for x in gx0..=gx1.max(gx0) {
                let idx = y * self.w + x;
                if self.dark[idx] != 0 {
                    dark_votes += 1;
                }
                luma_vals.push(self.luma[idx]);
                total += 1;
            }
        }
        if total == 0 {
            return (false, 0.25);
        }
        luma_vals.sort_by(|a, b| a.partial_cmp(b).unwrap_or(std::cmp::Ordering::Equal));
        let upper_median = luma_vals[luma_vals.len() / 2];
        (dark_votes * 2 >= total, upper_median)
    }
}

struct GlassSurfaceSlot {
    sis_native_raw: usize, // RawSurfaceImageSourceNative* (AddRef'd via QI)
    w: u32,
    h: u32,
    aligned_backdrop: bool,
    roi_w: u32,
    roi_h: u32,
    roi_origin: POINT,
    roi_tex: ID3D11Texture2D,
    roi_srv: ID3D11ShaderResourceView,
    roi_rtv: ID3D11RenderTargetView,
    edge_source_tex: Option<ID3D11Texture2D>,
    edge_source_srv: Option<ID3D11ShaderResourceView>,
    presented_tex: ID3D11Texture2D,
    presented_srv: ID3D11ShaderResourceView,
    cmp_cb: ID3D11Buffer,
    cmp_out: ID3D11Buffer,
    cmp_uav: ID3D11UnorderedAccessView,
    grid_mip: u32,
    grid_w: usize,
    grid_h: usize,
    slots: [StagingSlot; K_SLOTS],
    next_slot: usize,
    in_flight: VecDeque<usize>,
    last_readback: Option<ReadbackData>,
    ink_grid: InkGrid,
    pending_ink_grid: InkGrid,
    ink_dirty: bool,
    ink_settle_ms: f64,
    majority_dark: bool,
    mips_dirty: bool,
    has_backdrop: bool,
    has_presented: bool,
    comparison_pending: bool,
    last_params: GlassParams,
    last_src_version: u64,
    last_src_pos: (i32, i32, i32),
}

impl Drop for GlassSurfaceSlot {
    fn drop(&mut self) {
        unsafe {
            if self.sis_native_raw != 0 {
                let raw = self.sis_native_raw as *mut RawSurfaceImageSourceNative;
                let _ = ((*(*raw).vtbl).release)(raw as *mut c_void);
                self.sis_native_raw = 0;
            }
        }
    }
}

struct MonitorDuplication {
    monitor: HMONITOR,
    bounds: RECT,
    duplication: Option<IDXGIOutputDuplication>,
    cache_tex: Option<ID3D11Texture2D>,
    version: u64,
    using_dda: bool,
    last_gdi_ms: f64,
}

struct SceneCompositor {
    win_w: u32,
    win_h: u32,
    params: SceneComposeParams,
    cover_tex: Option<ID3D11Texture2D>,
    cover_srv: Option<ID3D11ShaderResourceView>,
    stage_tex: Option<ID3D11Texture2D>,
    stage_srv: Option<ID3D11ShaderResourceView>,
    unified_tex: Option<ID3D11Texture2D>,
    unified_srv: Option<ID3D11ShaderResourceView>,
    overlay_tex: Option<ID3D11Texture2D>,
    overlay_srv: Option<ID3D11ShaderResourceView>,
    ambient_tex: Option<ID3D11Texture2D>,
    ambient_srv: Option<ID3D11ShaderResourceView>,
    motion_video_tex: Option<ID3D11Texture2D>,
    motion_video_srv: Option<ID3D11ShaderResourceView>,
    dummy_srv: ID3D11ShaderResourceView,
    base_tex: Option<ID3D11Texture2D>,
    base_rtv: Option<ID3D11RenderTargetView>,
    modal_tex: Option<ID3D11Texture2D>,
    modal_rtv: Option<ID3D11RenderTargetView>,
    base_dirty: bool,
    modal_dirty: bool,
    base_version: u64,
    modal_version: u64,
}

pub struct AtriumGlassEngine {
    device: ID3D11Device,
    context: ID3D11DeviceContext,
    adapter_luid: LUID,
    clock_start: Instant,
    vs: ID3D11VertexShader,
    glass_ps: ID3D11PixelShader,
    glass_basic_ps: ID3D11PixelShader,
    edge_ps: ID3D11PixelShader,
    compare_cs: ID3D11ComputeShader,
    scene_vs: ID3D11VertexShader,
    scene_ps: ID3D11PixelShader,
    glass_cb: ID3D11Buffer,
    edge_cb: ID3D11Buffer,
    scene_cb: ID3D11Buffer,
    linear_sampler: ID3D11SamplerState,
    premul_blend: ID3D11BlendState,
    scissor_rs: ID3D11RasterizerState,
    scene: SceneCompositor,
    surfaces: HashMap<u32, GlassSurfaceSlot>,
    next_surface_id: u32,
    desktop_monitors: HashMap<isize, MonitorDuplication>,
}

// SAFETY: All access to `AtriumGlassEngine` goes through `Mutex<Option<AtriumGlassEngine>>`.
unsafe impl Send for AtriumGlassEngine {}

static GLASS_ENGINE: OnceLock<Mutex<Option<AtriumGlassEngine>>> = OnceLock::new();

fn engine_lock() -> &'static Mutex<Option<AtriumGlassEngine>> {
    GLASS_ENGINE.get_or_init(|| Mutex::new(None))
}

fn shader_cache_path(source: &str, entry: &str, target: &str) -> Option<std::path::PathBuf> {
    use sha2::{Digest, Sha256};
    let mut dir = dirs_next::cache_dir().or_else(dirs_next::data_local_dir)?;
    dir.push("SpinoraNative");
    dir.push("Cache");
    dir.push("Shaders");
    let mut hasher = Sha256::new();
    hasher.update(entry.as_bytes());
    hasher.update(b"|");
    hasher.update(target.as_bytes());
    hasher.update(b"|");
    hasher.update(source.as_bytes());
    let digest = hasher.finalize();
    let hex: String = digest.iter().take(8).map(|b| format!("{b:02x}")).collect();
    dir.push(format!("{entry}_{target}_{hex}.dxbc"));
    Some(dir)
}

fn compile_hlsl(source: &str, entry: &str, target: &str) -> Result<Vec<u8>, String> {
    if let Some(cache_path) = shader_cache_path(source, entry, target)
        && let Ok(cached) = std::fs::read(&cache_path)
        && cached.len() >= 32
        && &cached[..4] == b"DXBC"
    {
        return Ok(cached);
    }

    let mut entry_bytes = entry.as_bytes().to_vec();
    entry_bytes.push(0);
    let mut target_bytes = target.as_bytes().to_vec();
    target_bytes.push(0);

    let mut code_blob: Option<ID3DBlob> = None;
    let mut err_blob: Option<ID3DBlob> = None;
    let hr = unsafe {
        D3DCompile(
            source.as_ptr() as *const c_void,
            source.len(),
            PCSTR::null(),
            None,
            None,
            PCSTR(entry_bytes.as_ptr()),
            PCSTR(target_bytes.as_ptr()),
            D3DCOMPILE_OPTIMIZATION_LEVEL3,
            0,
            &mut code_blob,
            Some(&mut err_blob),
        )
    };
    if let Err(e) = hr {
        let msg = if let Some(err) = err_blob {
            unsafe {
                let slice = std::slice::from_raw_parts(
                    err.GetBufferPointer() as *const u8,
                    err.GetBufferSize(),
                );
                String::from_utf8_lossy(slice).into_owned()
            }
        } else {
            format!("{e:?}")
        };
        return Err(format!("D3DCompile({entry}, {target}) failed: {msg}"));
    }
    let blob = code_blob.ok_or_else(|| "D3DCompile returned null blob".to_string())?;
    let bytes = unsafe {
        std::slice::from_raw_parts(blob.GetBufferPointer() as *const u8, blob.GetBufferSize())
            .to_vec()
    };
    if let Some(cache_path) = shader_cache_path(source, entry, target) {
        if let Some(parent) = cache_path.parent() {
            let _ = std::fs::create_dir_all(parent);
        }
        let tmp = cache_path.with_extension("dxbc.tmp");
        if std::fs::write(&tmp, &bytes).is_ok() {
            let _ = std::fs::rename(&tmp, &cache_path);
        }
    }
    Ok(bytes)
}

fn compute_glass_luma(backdrop_luma: f32, highlight: f32, tint_mix: f32, tint: [f32; 3]) -> f32 {
    // Match glass.hlsl: Vibrancy brightness boost before mixing Tint!
    let vibrant = (backdrop_luma * (1.0 + 0.04 * highlight)).clamp(0.0, 1.0);
    let tint_luma = 0.2126 * tint[0] + 0.7152 * tint[1] + 0.0722 * tint[2];
    vibrant * (1.0 - tint_mix) + tint_luma * tint_mix
}

fn shape_scissor_rect(p: &GlassParams, w: u32, h: u32) -> RECT {
    let mut l = p.shape[0];
    let mut t = p.shape[1] - p.wave[2].max(0.0);
    let mut r = p.shape[2];
    let mut b = p.shape[3] + p.tail[2].max(0.0);
    if p.rotate != 0.0 {
        let cx = (l + r) * 0.5;
        let cy = (t + b) * 0.5;
        let half = ((r - l).hypot(b - t)) * 0.5;
        l = cx - half;
        t = cy - half;
        r = cx + half;
        b = cy + half;
    }
    let count = (p.part_count as usize).min(K_MAX_GLASS_PARTS);
    for i in 0..count {
        l = l.min(p.part_rect[i][0]);
        t = t.min(p.part_rect[i][1]);
        r = r.max(p.part_rect[i][2]);
        b = b.max(p.part_rect[i][3]);
    }
    let m = 2.0 * p.inset.max(1.0) + 2.0;
    RECT {
        left: (l - m).floor().max(0.0) as i32,
        top: (t - m).floor().max(0.0) as i32,
        right: ((r + m).ceil().min(w as f32)) as i32,
        bottom: ((b + m).ceil().min(h as f32)) as i32,
    }
}

impl AtriumGlassEngine {
    pub fn new() -> Result<Self, String> {
        unsafe {
            // Create D3D11 device on the process default hardware adapter so ISurfaceImageSourceNative::SetDevice
            // shares WinUI 3 / DirectComposition's exact GPU adapter with zero cross-adapter overhead!
            let feature_levels = [D3D_FEATURE_LEVEL_11_1, D3D_FEATURE_LEVEL_11_0];
            let mut device_opt: Option<ID3D11Device> = None;
            let mut context_opt: Option<ID3D11DeviceContext> = None;
            let mut fl = D3D_FEATURE_LEVEL_11_0;

            D3D11CreateDevice(
                None,
                D3D_DRIVER_TYPE_HARDWARE,
                HMODULE::default(),
                D3D11_CREATE_DEVICE_BGRA_SUPPORT,
                Some(&feature_levels),
                D3D11_SDK_VERSION,
                Some(&mut device_opt),
                Some(&mut fl),
                Some(&mut context_opt),
            )
            .map_err(|e| format!("D3D11CreateDevice failed: {e}"))?;

            let device = device_opt.ok_or_else(|| "D3D11 device is null".to_string())?;
            let context = context_opt.ok_or_else(|| "D3D11 context is null".to_string())?;

            // CRITICAL: WinUI 3's DirectComposition / SurfaceImageSource render thread accesses the shared
            // DXGI device concurrently with our UI thread (especially across multiple Windows like MainWindow
            // + DynamicIslandWindow). Microsoft mandates enabling ID3D11Multithread protection!
            if let Ok(mt) = device.cast::<ID3D11Multithread>() {
                let _ = mt.SetMultithreadProtected(true);
            } else if let Ok(mt_ctx) = context.cast::<ID3D11Multithread>() {
                let _ = mt_ctx.SetMultithreadProtected(true);
            }

            let dxgi_dev: IDXGIDevice = device.cast().map_err(|e| format!("cast IDXGIDevice: {e}"))?;
            let actual_adapter = dxgi_dev.GetAdapter().map_err(|e| format!("GetAdapter: {e}"))?;
            let adapter_desc = actual_adapter.GetDesc().map_err(|e| format!("GetDesc: {e}"))?;
            let adapter_luid = adapter_desc.AdapterLuid;

            let vs_bc = compile_hlsl(GLASS_HLSL, "VS", "vs_5_0")?;
            let ps_bc = compile_hlsl(GLASS_HLSL, "PS", "ps_5_0")?;
            let basic_bc = compile_hlsl(GLASS_HLSL, "PSBasic", "ps_5_0")?;
            let edge_bc = compile_hlsl(EDGE_HLSL, "PS", "ps_5_0")?;
            let cmp_bc = compile_hlsl(COMPARE_HLSL, "CS", "cs_5_0")?;
            let sc_vs_bc = compile_hlsl(SCENE_COMPOSE_HLSL, "VS", "vs_5_0")?;
            let sc_ps_bc = compile_hlsl(SCENE_COMPOSE_HLSL, "PS", "ps_5_0")?;

            let mut vs = None;
            device.CreateVertexShader(&vs_bc, None, Some(&mut vs)).map_err(|e| e.to_string())?;
            let mut glass_ps = None;
            device.CreatePixelShader(&ps_bc, None, Some(&mut glass_ps)).map_err(|e| e.to_string())?;
            let mut glass_basic_ps = None;
            device.CreatePixelShader(&basic_bc, None, Some(&mut glass_basic_ps)).map_err(|e| e.to_string())?;
            let mut edge_ps = None;
            device.CreatePixelShader(&edge_bc, None, Some(&mut edge_ps)).map_err(|e| e.to_string())?;
            let mut compare_cs = None;
            device.CreateComputeShader(&cmp_bc, None, Some(&mut compare_cs)).map_err(|e| e.to_string())?;
            let mut scene_vs = None;
            device.CreateVertexShader(&sc_vs_bc, None, Some(&mut scene_vs)).map_err(|e| e.to_string())?;
            let mut scene_ps = None;
            device.CreatePixelShader(&sc_ps_bc, None, Some(&mut scene_ps)).map_err(|e| e.to_string())?;

            let mk_cb = |byte_width: u32| -> Result<ID3D11Buffer, String> {
                let desc = D3D11_BUFFER_DESC {
                    ByteWidth: byte_width,
                    Usage: D3D11_USAGE_DEFAULT,
                    BindFlags: D3D11_BIND_CONSTANT_BUFFER.0 as u32,
                    CPUAccessFlags: 0,
                    MiscFlags: 0,
                    StructureByteStride: 0,
                };
                let mut buf = None;
                device.CreateBuffer(&desc, None, Some(&mut buf)).map_err(|e| e.to_string())?;
                buf.ok_or_else(|| "null buffer".to_string())
            };

            let glass_cb = mk_cb(size_of::<GlassParams>() as u32)?;
            let edge_cb = mk_cb(16)?;
            let scene_cb = mk_cb(size_of::<SceneComposeParams>() as u32)?;

            let samp_desc = D3D11_SAMPLER_DESC {
                Filter: D3D11_FILTER_MIN_MAG_MIP_LINEAR,
                AddressU: D3D11_TEXTURE_ADDRESS_CLAMP,
                AddressV: D3D11_TEXTURE_ADDRESS_CLAMP,
                AddressW: D3D11_TEXTURE_ADDRESS_CLAMP,
                MipLODBias: 0.0,
                MaxAnisotropy: 1,
                ComparisonFunc: D3D11_COMPARISON_NEVER,
                BorderColor: [0.0; 4],
                MinLOD: 0.0,
                MaxLOD: D3D11_FLOAT32_MAX,
            };
            let mut linear_sampler = None;
            device.CreateSamplerState(&samp_desc, Some(&mut linear_sampler)).map_err(|e| e.to_string())?;

            let mut blend_desc: D3D11_BLEND_DESC = zeroed();
            blend_desc.RenderTarget[0] = D3D11_RENDER_TARGET_BLEND_DESC {
                BlendEnable: BOOL(1),
                SrcBlend: D3D11_BLEND_ONE,
                DestBlend: D3D11_BLEND_INV_SRC_ALPHA,
                BlendOp: D3D11_BLEND_OP_ADD,
                SrcBlendAlpha: D3D11_BLEND_ONE,
                DestBlendAlpha: D3D11_BLEND_INV_SRC_ALPHA,
                BlendOpAlpha: D3D11_BLEND_OP_ADD,
                RenderTargetWriteMask: D3D11_COLOR_WRITE_ENABLE_ALL.0 as u8,
            };
            let mut premul_blend = None;
            device.CreateBlendState(&blend_desc, Some(&mut premul_blend)).map_err(|e| e.to_string())?;

            let rs_desc = D3D11_RASTERIZER_DESC {
                FillMode: D3D11_FILL_SOLID,
                CullMode: D3D11_CULL_NONE,
                FrontCounterClockwise: BOOL(0),
                DepthBias: 0,
                DepthBiasClamp: 0.0,
                SlopeScaledDepthBias: 0.0,
                DepthClipEnable: BOOL(1),
                ScissorEnable: BOOL(1),
                MultisampleEnable: BOOL(0),
                AntialiasedLineEnable: BOOL(0),
            };
            let mut scissor_rs = None;
            device.CreateRasterizerState(&rs_desc, Some(&mut scissor_rs)).map_err(|e| e.to_string())?;

            // Create 1x1 transparent dummy texture for unbound scene SRVs
            let dummy_px: [u8; 4] = [36, 72, 184, 0];
            let dummy_td = D3D11_TEXTURE2D_DESC {
                Width: 1,
                Height: 1,
                MipLevels: 1,
                ArraySize: 1,
                Format: DXGI_FORMAT_B8G8R8A8_UNORM,
                SampleDesc: DXGI_SAMPLE_DESC { Count: 1, Quality: 0 },
                Usage: D3D11_USAGE_IMMUTABLE,
                BindFlags: D3D11_BIND_SHADER_RESOURCE.0 as u32,
                CPUAccessFlags: 0,
                MiscFlags: 0,
            };
            let dummy_sub = D3D11_SUBRESOURCE_DATA {
                pSysMem: dummy_px.as_ptr() as *const c_void,
                SysMemPitch: 4,
                SysMemSlicePitch: 4,
            };
            let mut dummy_tex = None;
            device.CreateTexture2D(&dummy_td, Some(&dummy_sub), Some(&mut dummy_tex)).map_err(|e| e.to_string())?;
            let dummy_tex = dummy_tex.unwrap();
            let mut dummy_srv = None;
            device.CreateShaderResourceView(&dummy_tex, None, Some(&mut dummy_srv)).map_err(|e| e.to_string())?;

            let mut default_scene_params = SceneComposeParams::default();
            default_scene_params.win_size = [1280.0, 720.0];
            default_scene_params.stop1 = [0x24 as f32 / 255.0, 0x48 as f32 / 255.0, 0xB8 as f32 / 255.0, 1.0];
            default_scene_params.stop2 = [0x5A as f32 / 255.0, 0x2A as f32 / 255.0, 0x96 as f32 / 255.0, 1.0];
            default_scene_params.stop3 = [0x28 as f32 / 255.0, 0x1C as f32 / 255.0, 0x54 as f32 / 255.0, 1.0];
            default_scene_params.orb1 = [0x38 as f32 / 255.0, 0xBD as f32 / 255.0, 0xF8 as f32 / 255.0, 0.53];
            default_scene_params.orb2 = [0xA8 as f32 / 255.0, 0x55 as f32 / 255.0, 0xF7 as f32 / 255.0, 0.53];
            default_scene_params.stage_visible = 1.0;

            Ok(Self {
                device,
                context,
                adapter_luid,
                clock_start: Instant::now(),
                vs: vs.unwrap(),
                glass_ps: glass_ps.unwrap(),
                glass_basic_ps: glass_basic_ps.unwrap(),
                edge_ps: edge_ps.unwrap(),
                compare_cs: compare_cs.unwrap(),
                scene_vs: scene_vs.unwrap(),
                scene_ps: scene_ps.unwrap(),
                glass_cb,
                edge_cb,
                scene_cb,
                linear_sampler: linear_sampler.unwrap(),
                premul_blend: premul_blend.unwrap(),
                scissor_rs: scissor_rs.unwrap(),
                scene: SceneCompositor {
                    win_w: 1280,
                    win_h: 720,
                    params: default_scene_params,
                    cover_tex: None,
                    cover_srv: None,
                    stage_tex: None,
                    stage_srv: None,
                    unified_tex: None,
                    unified_srv: None,
                    overlay_tex: None,
                    overlay_srv: None,
                    ambient_tex: None,
                    ambient_srv: None,
                    motion_video_tex: None,
                    motion_video_srv: None,
                    dummy_srv: dummy_srv.unwrap(),
                    base_tex: None,
                    base_rtv: None,
                    modal_tex: None,
                    modal_rtv: None,
                    base_dirty: true,
                    modal_dirty: true,
                    base_version: 1,
                    modal_version: 1,
                },
                surfaces: HashMap::new(),
                next_surface_id: 1,
                desktop_monitors: HashMap::new(),
            })
        }
    }

    fn now_ms(&self) -> f64 {
        self.clock_start.elapsed().as_secs_f64() * 1000.0
    }

    fn upload_texture_bgra(
        device: &ID3D11Device,
        context: &ID3D11DeviceContext,
        slot_tex: &mut Option<ID3D11Texture2D>,
        slot_srv: &mut Option<ID3D11ShaderResourceView>,
        w: u32,
        h: u32,
        bgra: &[u8],
    ) -> Result<(), String> {
        if w == 0 || h == 0 || bgra.len() < (w as usize) * (h as usize) * 4 {
            return Ok(());
        }
        unsafe {
            let need_recreate = match slot_tex {
                Some(t) => {
                    let mut d = zeroed();
                    t.GetDesc(&mut d);
                    d.Width != w || d.Height != h
                }
                None => true,
            };
            if need_recreate {
                let td = D3D11_TEXTURE2D_DESC {
                    Width: w,
                    Height: h,
                    MipLevels: 1,
                    ArraySize: 1,
                    Format: DXGI_FORMAT_B8G8R8A8_UNORM,
                    SampleDesc: DXGI_SAMPLE_DESC { Count: 1, Quality: 0 },
                    Usage: D3D11_USAGE_DEFAULT,
                    BindFlags: D3D11_BIND_SHADER_RESOURCE.0 as u32,
                    CPUAccessFlags: 0,
                    MiscFlags: 0,
                };
                let sub = D3D11_SUBRESOURCE_DATA {
                    pSysMem: bgra.as_ptr() as *const c_void,
                    SysMemPitch: w * 4,
                    SysMemSlicePitch: w * h * 4,
                };
                let mut tex = None;
                device.CreateTexture2D(&td, Some(&sub), Some(&mut tex)).map_err(|e| e.to_string())?;
                let tex = tex.unwrap();
                let mut srv = None;
                device.CreateShaderResourceView(&tex, None, Some(&mut srv)).map_err(|e| e.to_string())?;
                *slot_tex = Some(tex);
                *slot_srv = Some(srv.unwrap());
            } else if let Some(tex) = slot_tex.as_ref() {
                context.UpdateSubresource(tex, 0, None, bgra.as_ptr() as *const c_void, w * 4, w * h * 4);
            }
        }
        Ok(())
    }

    pub fn update_artwork_rgba(&mut self, rgba: &[u8], w: u32, h: u32) {
        if w == 0 || h == 0 || rgba.len() < (w as usize) * (h as usize) * 4 {
            return;
        }
        let mut bgra = Vec::with_capacity((w as usize) * (h as usize) * 4);
        for px in rgba.chunks_exact(4) {
            bgra.push(px[2]);
            bgra.push(px[1]);
            bgra.push(px[0]);
            bgra.push(px[3]);
        }
        if Self::upload_texture_bgra(
            &self.device,
            &self.context,
            &mut self.scene.cover_tex,
            &mut self.scene.cover_srv,
            w,
            h,
            &bgra,
        )
        .is_ok()
        {
            self.scene.params.cover_size = [w as f32, h as f32];
            self.scene.base_dirty = true;
            self.scene.modal_dirty = true;
        }
    }

    pub fn update_stage_bgra(&mut self, bgra: &[u8], w: u32, h: u32) {
        if Self::upload_texture_bgra(
            &self.device,
            &self.context,
            &mut self.scene.stage_tex,
            &mut self.scene.stage_srv,
            w,
            h,
            bgra,
        )
        .is_ok()
        {
            self.scene.base_dirty = true;
            self.scene.modal_dirty = true;
        }
    }

    pub fn update_unified_cover_bgra(&mut self, bgra: &[u8], w: u32, h: u32) {
        if Self::upload_texture_bgra(
            &self.device,
            &self.context,
            &mut self.scene.unified_tex,
            &mut self.scene.unified_srv,
            w,
            h,
            bgra,
        )
        .is_ok()
        {
            self.scene.params.has_unified_tex = 1.0;
            self.scene.base_dirty = true;
            self.scene.modal_dirty = true;
        }
    }

    pub fn update_motion_video_bgra(
        &mut self,
        bgra: Option<&[u8]>,
        w: u32,
        h: u32,
        width_frac: f32,
        aspect: f32,
        alpha: f32,
    ) {
        if let Some(bytes) = bgra {
            if w > 0
                && h > 0
                && alpha > 0.001
                && Self::upload_texture_bgra(
                    &self.device,
                    &self.context,
                    &mut self.scene.motion_video_tex,
                    &mut self.scene.motion_video_srv,
                    w,
                    h,
                    bytes,
                )
                .is_ok()
            {
                self.scene.params.motion_video_params = [
                    alpha.clamp(0.0, 1.0),
                    width_frac.clamp(0.05, 1.0),
                    aspect.clamp(0.1, 4.0),
                    0.68,
                ];
                self.scene.base_dirty = true;
                self.scene.modal_dirty = true;
                return;
            }
        }
        if self.scene.params.motion_video_params[0] > 0.0 {
            self.scene.params.motion_video_params = [0.0, 0.0, 1.0, 0.68];
            self.scene.base_dirty = true;
            self.scene.modal_dirty = true;
        }
    }

    pub fn update_ambient_backdrop_bgra(&mut self, bgra: &[u8], w: u32, h: u32) {
        if Self::upload_texture_bgra(
            &self.device,
            &self.context,
            &mut self.scene.ambient_tex,
            &mut self.scene.ambient_srv,
            w,
            h,
            bgra,
        )
        .is_ok()
        {
            self.scene.params.has_ambient_snap = 1.0;
            self.scene.base_dirty = true;
            self.scene.modal_dirty = true;
        }
    }

    pub fn update_overlay_snapshot_bgra(&mut self, bgra: Option<&[u8]>, x: f32, y: f32, w: u32, h: u32) {
        if let Some(bytes) = bgra {
            if w > 0 && h > 0 && Self::upload_texture_bgra(
                &self.device,
                &self.context,
                &mut self.scene.overlay_tex,
                &mut self.scene.overlay_srv,
                w,
                h,
                bytes,
            )
            .is_ok()
            {
                self.scene.params.overlay_rect = [x, y, w as f32, h as f32];
                self.scene.params.has_overlay_snap = 1.0;
                self.scene.modal_dirty = true;
                return;
            }
        }
        if self.scene.params.has_overlay_snap > 0.0 {
            self.scene.params.has_overlay_snap = 0.0;
            self.scene.modal_dirty = true;
        }
    }

    pub fn update_scene_state(
        &mut self,
        win_w: u32,
        win_h: u32,
        mode: u32,
        stage_visible: bool,
        stage_rect: [f32; 4],
        stop1: [f32; 4],
        stop2: [f32; 4],
        stop3: [f32; 4],
        orb1: [f32; 4],
        orb2: [f32; 4],
    ) {
        let safe_w = win_w.clamp(64, 4096);
        let safe_h = win_h.clamp(64, 4096);
        if self.scene.win_w != safe_w || self.scene.win_h != safe_h {
            self.scene.win_w = safe_w;
            self.scene.win_h = safe_h;
            self.scene.base_tex = None;
            self.scene.base_rtv = None;
            self.scene.modal_tex = None;
            self.scene.modal_rtv = None;
        }
        self.scene.params.win_size = [safe_w as f32, safe_h as f32];
        self.scene.params.mode = mode as f32;
        self.scene.params.stage_visible = if stage_visible { 1.0 } else { 0.0 };
        self.scene.params.stage_rect = stage_rect;
        self.scene.params.stop1 = stop1;
        self.scene.params.stop2 = stop2;
        self.scene.params.stop3 = stop3;
        self.scene.params.orb1 = orb1;
        self.scene.params.orb2 = orb2;
        self.scene.base_dirty = true;
        self.scene.modal_dirty = true;
    }

    fn ensure_scene_texture(&mut self, modal_layer: bool) -> Option<(ID3D11Texture2D, u64)> {
        unsafe {
            let w = self.scene.win_w.max(64);
            let h = self.scene.win_h.max(64);
            let (slot_tex, slot_rtv, dirty, ver) = if modal_layer {
                (
                    &mut self.scene.modal_tex,
                    &mut self.scene.modal_rtv,
                    &mut self.scene.modal_dirty,
                    &mut self.scene.modal_version,
                )
            } else {
                (
                    &mut self.scene.base_tex,
                    &mut self.scene.base_rtv,
                    &mut self.scene.base_dirty,
                    &mut self.scene.base_version,
                )
            };

            if slot_tex.is_none() || slot_rtv.is_none() {
                let td = D3D11_TEXTURE2D_DESC {
                    Width: w,
                    Height: h,
                    MipLevels: 1,
                    ArraySize: 1,
                    Format: DXGI_FORMAT_B8G8R8A8_UNORM,
                    SampleDesc: DXGI_SAMPLE_DESC { Count: 1, Quality: 0 },
                    Usage: D3D11_USAGE_DEFAULT,
                    BindFlags: (D3D11_BIND_RENDER_TARGET.0 | D3D11_BIND_SHADER_RESOURCE.0) as u32,
                    CPUAccessFlags: 0,
                    MiscFlags: 0,
                };
                let mut tex = None;
                self.device.CreateTexture2D(&td, None, Some(&mut tex)).ok()?;
                let tex = tex?;
                let mut rtv = None;
                self.device.CreateRenderTargetView(&tex, None, Some(&mut rtv)).ok()?;
                *slot_tex = Some(tex);
                *slot_rtv = Some(rtv?);
                *dirty = true;
            }

            if *dirty {
                *dirty = false;
                *ver = ver.wrapping_add(1);
                let mut p = self.scene.params;
                p.modal_dim = if modal_layer { 0.30 } else { 0.0 };
                if !modal_layer {
                    p.has_overlay_snap = 0.0;
                }
                self.context.UpdateSubresource(
                    &self.scene_cb,
                    0,
                    None,
                    &p as *const _ as *const c_void,
                    0,
                    0,
                );
                let rtv = slot_rtv.as_ref()?.clone();
                self.context.OMSetRenderTargets(Some(&[Some(rtv)]), None);
                self.context.OMSetBlendState(None, None, 0xFFFF_FFFF);
                let vp = D3D11_VIEWPORT {
                    TopLeftX: 0.0,
                    TopLeftY: 0.0,
                    Width: w as f32,
                    Height: h as f32,
                    MinDepth: 0.0,
                    MaxDepth: 1.0,
                };
                self.context.RSSetViewports(Some(&[vp]));
                self.context.RSSetState(None);
                self.context.IASetInputLayout(None);
                self.context.IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
                self.context.VSSetShader(&self.scene_vs, None);
                self.context.PSSetShader(&self.scene_ps, None);
                self.context.PSSetConstantBuffers(0, Some(&[Some(self.scene_cb.clone())]));
                let srvs = [
                    Some(self.scene.cover_srv.clone().unwrap_or_else(|| self.scene.dummy_srv.clone())),
                    Some(self.scene.stage_srv.clone().unwrap_or_else(|| self.scene.dummy_srv.clone())),
                    Some(self.scene.unified_srv.clone().unwrap_or_else(|| self.scene.dummy_srv.clone())),
                    Some(self.scene.overlay_srv.clone().unwrap_or_else(|| self.scene.dummy_srv.clone())),
                    Some(self.scene.ambient_srv.clone().unwrap_or_else(|| self.scene.dummy_srv.clone())),
                    Some(self.scene.motion_video_srv.clone().unwrap_or_else(|| self.scene.dummy_srv.clone())),
                ];
                self.context.PSSetShaderResources(0, Some(&srvs));
                self.context.PSSetSamplers(0, Some(&[Some(self.linear_sampler.clone())]));
                self.context.Draw(3, 0);
                let clear_srvs: [Option<ID3D11ShaderResourceView>; 6] = [None, None, None, None, None, None];
                self.context.PSSetShaderResources(0, Some(&clear_srvs));
                self.context.OMSetRenderTargets(None, None);
            }

            Some((slot_tex.as_ref()?.clone(), *ver))
        }
    }

    fn acquire_desktop_monitor_texture(
        &mut self,
        screen_rect: RECT,
    ) -> Option<(ID3D11Texture2D, RECT, u64, bool)> {
        unsafe {
            let hmon = windows::Win32::Graphics::Gdi::MonitorFromRect(&screen_rect, MONITOR_DEFAULTTONEAREST);
            if hmon.is_invalid() {
                return None;
            }
            let mut mi = MONITORINFO {
                cbSize: size_of::<MONITORINFO>() as u32,
                ..zeroed()
            };
            if !GetMonitorInfoW(hmon, &mut mi).as_bool() {
                return None;
            }
            let mon_bounds = mi.rcMonitor;
            let mon_w = (mon_bounds.right - mon_bounds.left).max(1) as u32;
            let mon_h = (mon_bounds.bottom - mon_bounds.top).max(1) as u32;
            let now = self.now_ms();

            if !self.desktop_monitors.contains_key(&(hmon.0 as isize)) {
                let dup = self.try_create_duplication(hmon);
                let using_dda = dup.is_some();
                self.desktop_monitors.insert(
                    hmon.0 as isize,
                    MonitorDuplication {
                        monitor: hmon,
                        bounds: mon_bounds,
                        duplication: dup,
                        cache_tex: None,
                        version: 0,
                        using_dda,
                        last_gdi_ms: -1e9,
                    },
                );
            }

            // Re-create duplication if lost on UAC/unlock
            let need_reopen = self
                .desktop_monitors
                .get(&(hmon.0 as isize))
                .map(|m| m.duplication.is_none() && (now - m.last_gdi_ms > 1500.0))
                .unwrap_or(false);
            if need_reopen {
                if let Some(new_dup) = self.try_create_duplication(hmon) {
                    if let Some(m) = self.desktop_monitors.get_mut(&(hmon.0 as isize)) {
                        m.duplication = Some(new_dup);
                        m.using_dda = true;
                    }
                }
            }

            let entry = self.desktop_monitors.get_mut(&(hmon.0 as isize))?;
            entry.bounds = mon_bounds;

            // Ensure monitor cache texture exists
            let need_cache = match &entry.cache_tex {
                Some(t) => {
                    let mut d = zeroed();
                    t.GetDesc(&mut d);
                    d.Width != mon_w || d.Height != mon_h
                }
                None => true,
            };
            if need_cache {
                let td = D3D11_TEXTURE2D_DESC {
                    Width: mon_w,
                    Height: mon_h,
                    MipLevels: 1,
                    ArraySize: 1,
                    Format: DXGI_FORMAT_B8G8R8A8_UNORM,
                    SampleDesc: DXGI_SAMPLE_DESC { Count: 1, Quality: 0 },
                    Usage: D3D11_USAGE_DEFAULT,
                    BindFlags: D3D11_BIND_SHADER_RESOURCE.0 as u32,
                    CPUAccessFlags: 0,
                    MiscFlags: 0,
                };
                let mut tex = None;
                self.device.CreateTexture2D(&td, None, Some(&mut tex)).ok()?;
                entry.cache_tex = tex;
            }

            let mut dda_lost = false;
            let mut got_dda_frame = false;
            if let Some(ref dup) = entry.duplication {
                let mut info: DXGI_OUTDUPL_FRAME_INFO = zeroed();
                let mut res: Option<IDXGIResource> = None;
                let timeout_ms = if entry.version == 0 { 16 } else { 0 };
                match dup.AcquireNextFrame(timeout_ms, &mut info, &mut res) {
                    Ok(()) => {
                        if let Some(r) = res {
                            if info.LastPresentTime != 0 || entry.version == 0 {
                                if let Ok(frame_tex) = r.cast::<ID3D11Texture2D>() {
                                    if let Some(ref cache) = entry.cache_tex {
                                        let mut fdesc: D3D11_TEXTURE2D_DESC = zeroed();
                                        let mut cdesc: D3D11_TEXTURE2D_DESC = zeroed();
                                        frame_tex.GetDesc(&mut fdesc);
                                        cache.GetDesc(&mut cdesc);
                                        let copy_w = fdesc.Width.min(cdesc.Width);
                                        let copy_h = fdesc.Height.min(cdesc.Height);
                                        if copy_w > 0 && copy_h > 0 {
                                            if fdesc.Width == cdesc.Width && fdesc.Height == cdesc.Height {
                                                self.context.CopyResource(cache, &frame_tex);
                                            } else {
                                                let src_box = D3D11_BOX {
                                                    left: 0,
                                                    top: 0,
                                                    front: 0,
                                                    right: copy_w,
                                                    bottom: copy_h,
                                                    back: 1,
                                                };
                                                self.context.CopySubresourceRegion(
                                                    cache,
                                                    0,
                                                    0,
                                                    0,
                                                    0,
                                                    &frame_tex,
                                                    0,
                                                    Some(&src_box),
                                                );
                                            }
                                            entry.version = entry.version.wrapping_add(1);
                                            got_dda_frame = true;
                                        }
                                    }
                                }
                            }
                        }
                        if dup.ReleaseFrame().is_err() {
                            dda_lost = true;
                        }
                    }
                    Err(e) if e.code() == DXGI_ERROR_WAIT_TIMEOUT => {
                        // Desktop is completely static! Reuse cached monitor texture at 0% capture cost.
                    }
                    Err(_) => {
                        dda_lost = true;
                    }
                }
            }

            if dda_lost {
                entry.duplication = None;
                entry.using_dda = false;
            }

            // If DDA hasn't populated the initial frame yet (or DDA is unavailable), capture ROI via GDI into cache_tex
            if (!entry.using_dda || entry.version == 0) && !got_dda_frame && (now - entry.last_gdi_ms >= 30.0) {
                entry.last_gdi_ms = now;
                if let Some(ref cache) = entry.cache_tex {
                    // Capture padded ROI around screen_rect into cache_tex
                    let rx0 = (screen_rect.left - K_PAD - 64).max(mon_bounds.left);
                    let ry0 = (screen_rect.top - K_PAD - 64).max(mon_bounds.top);
                    let rx1 = (screen_rect.right + K_PAD + 64).min(mon_bounds.right);
                    let ry1 = (screen_rect.bottom + K_PAD + 64).min(mon_bounds.bottom);
                    let cw = (rx1 - rx0).max(0);
                    let ch = (ry1 - ry0).max(0);
                    if cw > 0 && ch > 0 {
                        let hdc_screen = GetDC(HWND::default());
                        if !hdc_screen.is_invalid() {
                            let hdc_mem = CreateCompatibleDC(hdc_screen);
                            let mut bmi: BITMAPINFO = zeroed();
                            bmi.bmiHeader = BITMAPINFOHEADER {
                                biSize: size_of::<BITMAPINFOHEADER>() as u32,
                                biWidth: cw,
                                biHeight: -ch,
                                biPlanes: 1,
                                biBitCount: 32,
                                biCompression: BI_RGB.0,
                                ..zeroed()
                            };
                            let mut bits: *mut c_void = null_mut();
                            if let Ok(hbmp) = CreateDIBSection(hdc_mem, &bmi, DIB_RGB_COLORS, &mut bits, None, 0) {
                                if !hbmp.is_invalid() && !bits.is_null() {
                                    let old = SelectObject(hdc_mem, hbmp);
                                    if BitBlt(hdc_mem, 0, 0, cw, ch, hdc_screen, rx0, ry0, SRCCOPY).is_ok() {
                                        let slice = std::slice::from_raw_parts_mut(bits as *mut u8, (cw * ch * 4) as usize);
                                        for a in slice.iter_mut().skip(3).step_by(4) {
                                            *a = 255;
                                        }
                                        let dst_box = D3D11_BOX {
                                            left: (rx0 - mon_bounds.left) as u32,
                                            top: (ry0 - mon_bounds.top) as u32,
                                            front: 0,
                                            right: (rx1 - mon_bounds.left) as u32,
                                            bottom: (ry1 - mon_bounds.top) as u32,
                                            back: 1,
                                        };
                                        self.context.UpdateSubresource(
                                            cache,
                                            0,
                                            Some(&dst_box),
                                            slice.as_ptr() as *const c_void,
                                            (cw * 4) as u32,
                                            (cw * ch * 4) as u32,
                                        );
                                        entry.version = entry.version.wrapping_add(1);
                                    }
                                    SelectObject(hdc_mem, old);
                                    let _ = DeleteObject(hbmp);
                                }
                            }
                            let _ = DeleteDC(hdc_mem);
                            ReleaseDC(HWND::default(), hdc_screen);
                        }
                    }
                }
            }

            Some((
                entry.cache_tex.as_ref()?.clone(),
                entry.bounds,
                entry.version,
                entry.using_dda,
            ))
        }
    }

    unsafe fn try_create_duplication(&self, monitor: HMONITOR) -> Option<IDXGIOutputDuplication> {
        unsafe {
            let dxgi_dev: IDXGIDevice = self.device.cast().ok()?;
            let adapter = dxgi_dev.GetAdapter().ok()?;
            let mut idx = 0u32;
            let mut found_output: Option<IDXGIOutput> = None;
            while let Ok(out) = adapter.EnumOutputs(idx) {
                idx += 1;
                if let Ok(desc) = out.GetDesc() {
                    if desc.Monitor == monitor {
                        found_output = Some(out);
                        break;
                    }
                }
            }
            let output = found_output?;
            let dup = if let Ok(o5) = output.cast::<IDXGIOutput5>() {
                o5.DuplicateOutput1(&self.device, 0, &[DXGI_FORMAT_B8G8R8A8_UNORM]).ok()?
            } else {
                let o1: IDXGIOutput1 = output.cast().ok()?;
                o1.DuplicateOutput(&self.device).ok()?
            };
            let desc = dup.GetDesc();
            if desc.Rotation != DXGI_MODE_ROTATION_IDENTITY
                && desc.Rotation != DXGI_MODE_ROTATION_UNSPECIFIED
            {
                return None;
            }
            let _ = self.adapter_luid;
            Some(dup)
        }
    }

    pub fn can_use_dda_on_monitor(&self, hwnd: HWND) -> bool {
        unsafe {
            let mut rc = RECT::default();
            let _ = windows::Win32::UI::WindowsAndMessaging::GetWindowRect(hwnd, &mut rc);
            let hmon = windows::Win32::Graphics::Gdi::MonitorFromRect(&rc, MONITOR_DEFAULTTONEAREST);
            self.try_create_duplication(hmon).is_some()
        }
    }

    fn build_size_dependent_resources(
        device: &ID3D11Device,
        context: &ID3D11DeviceContext,
        w: u32,
        h: u32,
        aligned_backdrop: bool,
    ) -> Result<
        (
            u32,
            u32,
            ID3D11Texture2D,
            ID3D11ShaderResourceView,
            ID3D11RenderTargetView,
            ID3D11Texture2D,
            ID3D11ShaderResourceView,
            ID3D11Buffer,
            ID3D11Buffer,
            ID3D11UnorderedAccessView,
            u32,
            usize,
            usize,
            [StagingSlot; K_SLOTS],
        ),
        String,
    > {
        unsafe {
            let extent = |sz: u32| -> u32 {
                if aligned_backdrop {
                    ((sz + (2 * K_PAD as u32) + 63 + 63) / 64) * 64
                } else {
                    sz + 2 * (K_PAD as u32)
                }
            };
            let rw = extent(w.max(1));
            let rh = extent(h.max(1));

            let roi_td = D3D11_TEXTURE2D_DESC {
                Width: rw,
                Height: rh,
                MipLevels: 0,
                ArraySize: 1,
                Format: DXGI_FORMAT_B8G8R8A8_UNORM,
                SampleDesc: DXGI_SAMPLE_DESC { Count: 1, Quality: 0 },
                Usage: D3D11_USAGE_DEFAULT,
                BindFlags: (D3D11_BIND_SHADER_RESOURCE.0 | D3D11_BIND_RENDER_TARGET.0) as u32,
                CPUAccessFlags: 0,
                MiscFlags: D3D11_RESOURCE_MISC_GENERATE_MIPS.0 as u32,
            };
            let mut roi_tex = None;
            device.CreateTexture2D(&roi_td, None, Some(&mut roi_tex)).map_err(|e| e.to_string())?;
            let roi_tex = roi_tex.unwrap();
            let mut roi_srv = None;
            device.CreateShaderResourceView(&roi_tex, None, Some(&mut roi_srv)).map_err(|e| e.to_string())?;
            let rtv_desc = D3D11_RENDER_TARGET_VIEW_DESC {
                Format: DXGI_FORMAT_B8G8R8A8_UNORM,
                ViewDimension: D3D11_RTV_DIMENSION_TEXTURE2D,
                Anonymous: D3D11_RENDER_TARGET_VIEW_DESC_0 {
                    Texture2D: D3D11_TEX2D_RTV { MipSlice: 0 },
                },
            };
            let mut roi_rtv = None;
            device
                .CreateRenderTargetView(&roi_tex, Some(&rtv_desc), Some(&mut roi_rtv))
                .map_err(|e| e.to_string())?;

            let mut created_desc = zeroed();
            roi_tex.GetDesc(&mut created_desc);
            let mut grid_mip = 0u32;
            while grid_mip + 1 < created_desc.MipLevels && (rw >> grid_mip) > 96 {
                grid_mip += 1;
            }
            let grid_w = ((rw >> grid_mip).max(1)) as usize;
            let grid_h = ((rh >> grid_mip).max(1)) as usize;

            let pres_td = D3D11_TEXTURE2D_DESC {
                MipLevels: 1,
                BindFlags: D3D11_BIND_SHADER_RESOURCE.0 as u32,
                MiscFlags: 0,
                ..roi_td
            };
            let mut presented_tex = None;
            device.CreateTexture2D(&pres_td, None, Some(&mut presented_tex)).map_err(|e| e.to_string())?;
            let presented_tex = presented_tex.unwrap();
            let mut presented_srv = None;
            device
                .CreateShaderResourceView(&presented_tex, None, Some(&mut presented_srv))
                .map_err(|e| e.to_string())?;

            let cmp_cb_desc = D3D11_BUFFER_DESC {
                ByteWidth: 16,
                Usage: D3D11_USAGE_DEFAULT,
                BindFlags: D3D11_BIND_CONSTANT_BUFFER.0 as u32,
                CPUAccessFlags: 0,
                MiscFlags: 0,
                StructureByteStride: 0,
            };
            let mut cmp_cb = None;
            device.CreateBuffer(&cmp_cb_desc, None, Some(&mut cmp_cb)).map_err(|e| e.to_string())?;
            let cmp_cb = cmp_cb.unwrap();
            let cp: [u32; 4] = [rw, rh, 1, 1u32 << 30];
            context.UpdateSubresource(&cmp_cb, 0, None, cp.as_ptr() as *const c_void, 0, 0);

            let uav_buf_desc = D3D11_BUFFER_DESC {
                ByteWidth: 16,
                Usage: D3D11_USAGE_DEFAULT,
                BindFlags: D3D11_BIND_UNORDERED_ACCESS.0 as u32,
                CPUAccessFlags: 0,
                MiscFlags: D3D11_RESOURCE_MISC_BUFFER_STRUCTURED.0 as u32,
                StructureByteStride: 4,
            };
            let mut cmp_out = None;
            device.CreateBuffer(&uav_buf_desc, None, Some(&mut cmp_out)).map_err(|e| e.to_string())?;
            let cmp_out = cmp_out.unwrap();
            let uav_desc = D3D11_UNORDERED_ACCESS_VIEW_DESC {
                Format: DXGI_FORMAT_UNKNOWN,
                ViewDimension: D3D11_UAV_DIMENSION_BUFFER,
                Anonymous: D3D11_UNORDERED_ACCESS_VIEW_DESC_0 {
                    Buffer: D3D11_BUFFER_UAV {
                        FirstElement: 0,
                        NumElements: 4,
                        Flags: 0,
                    },
                },
            };
            let mut cmp_uav = None;
            device
                .CreateUnorderedAccessView(&cmp_out, Some(&uav_desc), Some(&mut cmp_uav))
                .map_err(|e| e.to_string())?;

            let stg_buf_desc = D3D11_BUFFER_DESC {
                ByteWidth: 16,
                Usage: D3D11_USAGE_STAGING,
                BindFlags: 0,
                CPUAccessFlags: D3D11_CPU_ACCESS_READ.0 as u32,
                MiscFlags: 0,
                StructureByteStride: 0,
            };
            let stg_tex_desc = D3D11_TEXTURE2D_DESC {
                Width: grid_w as u32,
                Height: grid_h as u32,
                MipLevels: 1,
                ArraySize: 1,
                Format: DXGI_FORMAT_B8G8R8A8_UNORM,
                SampleDesc: DXGI_SAMPLE_DESC { Count: 1, Quality: 0 },
                Usage: D3D11_USAGE_STAGING,
                BindFlags: 0,
                CPUAccessFlags: D3D11_CPU_ACCESS_READ.0 as u32,
                MiscFlags: 0,
            };
            let mk_slot = || -> Result<StagingSlot, String> {
                let mut counters = None;
                device.CreateBuffer(&stg_buf_desc, None, Some(&mut counters)).map_err(|e| e.to_string())?;
                let mut grid = None;
                device.CreateTexture2D(&stg_tex_desc, None, Some(&mut grid)).map_err(|e| e.to_string())?;
                Ok(StagingSlot {
                    counters: counters.unwrap(),
                    grid: grid.unwrap(),
                    origin: POINT::default(),
                })
            };
            let slots = [mk_slot()?, mk_slot()?, mk_slot()?];

            Ok((
                rw,
                rh,
                roi_tex,
                roi_srv.unwrap(),
                roi_rtv.unwrap(),
                presented_tex,
                presented_srv.unwrap(),
                cmp_cb,
                cmp_out,
                cmp_uav.unwrap(),
                grid_mip,
                grid_w,
                grid_h,
                slots,
            ))
        }
    }

    unsafe fn bind_sis_native(
        device: &ID3D11Device,
        sis_unknown_ptr: *mut c_void,
    ) -> Result<usize, String> {
        if sis_unknown_ptr.is_null() {
            return Err("sis_unknown_ptr is null".to_string());
        }
        unsafe {
            let unk_vtbl = *(sis_unknown_ptr as *const *const ISurfaceImageSourceNativeVtbl);
            let mut native_ptr: *mut c_void = null_mut();
            let qi_hr = ((*unk_vtbl).query_interface)(
                sis_unknown_ptr,
                &IID_ISURFACE_IMAGE_SOURCE_NATIVE,
                &mut native_ptr,
            );
            if qi_hr < 0 || native_ptr.is_null() {
                return Err(format!("QI ISurfaceImageSourceNative failed: 0x{qi_hr:08X}"));
            }
            let raw = native_ptr as *mut RawSurfaceImageSourceNative;
            let dxgi_dev: IDXGIDevice = match device.cast() {
                Ok(d) => d,
                Err(e) => {
                    let _ = ((*(*raw).vtbl).release)(native_ptr);
                    return Err(format!("cast IDXGIDevice failed: {e}"));
                }
            };
            let sd_hr = ((*(*raw).vtbl).set_device)(native_ptr, dxgi_dev.as_raw());
            if sd_hr < 0 {
                let _ = ((*(*raw).vtbl).release)(native_ptr);
                return Err(format!("ISurfaceImageSourceNative::SetDevice failed: 0x{sd_hr:08X}"));
            }
            Ok(native_ptr as usize)
        }
    }

    pub unsafe fn create_surface(
        &mut self,
        sis_unknown_ptr: *mut c_void,
        width: u32,
        height: u32,
        aligned_backdrop: bool,
    ) -> Result<u32, String> {
        let w = width.clamp(2, 4096);
        let h = height.clamp(2, 4096);

        unsafe {
            let sis_native_raw = Self::bind_sis_native(&self.device, sis_unknown_ptr)?;

            let (
                roi_w,
                roi_h,
                roi_tex,
                roi_srv,
                roi_rtv,
                presented_tex,
                presented_srv,
                cmp_cb,
                cmp_out,
                cmp_uav,
                grid_mip,
                grid_w,
                grid_h,
                slots,
            ) = match Self::build_size_dependent_resources(&self.device, &self.context, w, h, aligned_backdrop) {
                Ok(r) => r,
                Err(e) => {
                    let raw = sis_native_raw as *mut RawSurfaceImageSourceNative;
                    let _ = ((*(*raw).vtbl).release)(raw as *mut c_void);
                    return Err(e);
                }
            };

            let id = self.next_surface_id;
            self.next_surface_id = self.next_surface_id.wrapping_add(1).max(1);
            self.surfaces.insert(
                id,
                GlassSurfaceSlot {
                    sis_native_raw,
                    w,
                    h,
                    aligned_backdrop,
                    roi_w,
                    roi_h,
                    roi_origin: POINT::default(),
                    roi_tex,
                    roi_srv,
                    roi_rtv,
                    edge_source_tex: None,
                    edge_source_srv: None,
                    presented_tex,
                    presented_srv,
                    cmp_cb,
                    cmp_out,
                    cmp_uav,
                    grid_mip,
                    grid_w,
                    grid_h,
                    slots,
                    next_slot: 0,
                    in_flight: VecDeque::new(),
                    last_readback: None,
                    ink_grid: InkGrid::default(),
                    pending_ink_grid: InkGrid::default(),
                    ink_dirty: false,
                    ink_settle_ms: -1e9,
                    majority_dark: false,
                    mips_dirty: false,
                    has_backdrop: false,
                    has_presented: false,
                    comparison_pending: false,
                    last_params: GlassParams::default(),
                    last_src_version: 0,
                    last_src_pos: (i32::MIN, i32::MIN, -1),
                },
            );
            Ok(id)
        }
    }

    pub fn destroy_surface(&mut self, id: u32) {
        self.surfaces.remove(&id);
    }

    pub unsafe fn resize_surface(
        &mut self,
        id: u32,
        sis_unknown_ptr: *mut c_void,
        width: u32,
        height: u32,
    ) -> Result<(), String> {
        let w = width.clamp(2, 4096);
        let h = height.clamp(2, 4096);
        let new_sis_raw = unsafe { Self::bind_sis_native(&self.device, sis_unknown_ptr)? };

        let Some(s) = self.surfaces.get_mut(&id) else {
            unsafe {
                let raw = new_sis_raw as *mut RawSurfaceImageSourceNative;
                let _ = ((*(*raw).vtbl).release)(raw as *mut c_void);
            }
            return Err("unknown surface".to_string());
        };

        unsafe {
            if s.sis_native_raw != 0 {
                let old_raw = s.sis_native_raw as *mut RawSurfaceImageSourceNative;
                let _ = ((*(*old_raw).vtbl).release)(old_raw as *mut c_void);
            }
            s.sis_native_raw = new_sis_raw;

            if s.w != w || s.h != h {
                let (
                    roi_w,
                    roi_h,
                    roi_tex,
                    roi_srv,
                    roi_rtv,
                    presented_tex,
                    presented_srv,
                    cmp_cb,
                    cmp_out,
                    cmp_uav,
                    grid_mip,
                    grid_w,
                    grid_h,
                    slots,
                ) = Self::build_size_dependent_resources(&self.device, &self.context, w, h, s.aligned_backdrop)?;
                s.w = w;
                s.h = h;
                s.roi_w = roi_w;
                s.roi_h = roi_h;
                s.roi_tex = roi_tex;
                s.roi_srv = roi_srv;
                s.roi_rtv = roi_rtv;
                s.edge_source_tex = None;
                s.edge_source_srv = None;
                s.presented_tex = presented_tex;
                s.presented_srv = presented_srv;
                s.cmp_cb = cmp_cb;
                s.cmp_out = cmp_out;
                s.cmp_uav = cmp_uav;
                s.grid_mip = grid_mip;
                s.grid_w = grid_w;
                s.grid_h = grid_h;
                s.slots = slots;
                s.in_flight.clear();
            }
            s.has_presented = false;
            s.has_backdrop = false;
            s.comparison_pending = false;
            s.mips_dirty = false;
            s.last_src_version = 0;
        }
        Ok(())
    }

    unsafe fn extend_backdrop_edges(
        device: &ID3D11Device,
        context: &ID3D11DeviceContext,
        vs: &ID3D11VertexShader,
        edge_ps: &ID3D11PixelShader,
        edge_cb: &ID3D11Buffer,
        scissor_rs: &ID3D11RasterizerState,
        s: &mut GlassSurfaceSlot,
        frame: &ID3D11Texture2D,
        src_desc: &D3D11_TEXTURE2D_DESC,
        x0: i32,
        y0: i32,
    ) {
        unsafe {
            if s.edge_source_tex.is_none() {
                let td = D3D11_TEXTURE2D_DESC {
                    Width: s.roi_w,
                    Height: s.roi_h,
                    MipLevels: 1,
                    ArraySize: 1,
                    Format: src_desc.Format,
                    SampleDesc: DXGI_SAMPLE_DESC { Count: 1, Quality: 0 },
                    Usage: D3D11_USAGE_DEFAULT,
                    BindFlags: D3D11_BIND_SHADER_RESOURCE.0 as u32,
                    CPUAccessFlags: 0,
                    MiscFlags: 0,
                };
                let mut tex = None;
                if device.CreateTexture2D(&td, None, Some(&mut tex)).is_ok() {
                    if let Some(t) = tex {
                        let mut srv = None;
                        if device.CreateShaderResourceView(&t, None, Some(&mut srv)).is_ok() {
                            s.edge_source_tex = Some(t);
                            s.edge_source_srv = srv;
                        }
                    }
                }
            }
            let (Some(edge_tex), Some(edge_srv)) = (&s.edge_source_tex, &s.edge_source_srv) else {
                return;
            };

            let sw = src_desc.Width as i32;
            let sh = src_desc.Height as i32;
            let rw = s.roi_w as i32;
            let rh = s.roi_h as i32;
            let l = x0.clamp(0, (sw - 1).max(0));
            let t = y0.clamp(0, (sh - 1).max(0));
            let r = (x0 + rw).clamp(1, sw.max(1));
            let b = (y0 + rh).clamp(1, sh.max(1));
            let width = (r - l).max(1);
            let height = (b - t).max(1);

            let copy_strip = |dx: u32, dy: u32, left: i32, top: i32, right: i32, bottom: i32| {
                if right > left && bottom > top {
                    let bx = D3D11_BOX {
                        left: left as u32,
                        top: top as u32,
                        front: 0,
                        right: right as u32,
                        bottom: bottom as u32,
                        back: 1,
                    };
                    context.CopySubresourceRegion(edge_tex, 0, dx, dy, 0, frame, 0, Some(&bx));
                }
            };
            if y0 < 0 {
                copy_strip(0, 0, l, t, r, t + 1);
            }
            if y0 + rh > sh {
                copy_strip(0, (height - 1) as u32, l, b - 1, r, b);
            }
            if x0 < 0 {
                copy_strip(0, 0, l, t, l + 1, b);
            }
            if x0 + rw > sw {
                copy_strip((width - 1) as u32, 0, r - 1, t, r, b);
            }

            let params: [i32; 4] = [x0 - l, y0 - t, width, height];
            context.UpdateSubresource(edge_cb, 0, None, params.as_ptr() as *const c_void, 0, 0);
            context.PSSetConstantBuffers(0, Some(&[Some(edge_cb.clone())]));
            context.OMSetRenderTargets(Some(&[Some(s.roi_rtv.clone())]), None);
            context.OMSetBlendState(None, None, 0xFFFF_FFFF);
            let vp = D3D11_VIEWPORT {
                TopLeftX: 0.0,
                TopLeftY: 0.0,
                Width: rw as f32,
                Height: rh as f32,
                MinDepth: 0.0,
                MaxDepth: 1.0,
            };
            context.RSSetViewports(Some(&[vp]));
            context.RSSetState(scissor_rs);
            context.IASetInputLayout(None);
            context.IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
            context.VSSetShader(vs, None);
            context.PSSetShader(edge_ps, None);
            context.PSSetShaderResources(0, Some(&[Some(edge_srv.clone())]));

            let draw_strip = |left: i32, top: i32, right: i32, bottom: i32| {
                if right > left && bottom > top {
                    let rc = RECT { left, top, right, bottom };
                    context.RSSetScissorRects(Some(&[rc]));
                    context.Draw(3, 0);
                }
            };
            let top = (-y0).clamp(0, rh);
            let bottom = (sh - y0).clamp(0, rh);
            draw_strip(0, 0, rw, top);
            draw_strip(0, bottom, rw, rh);
            draw_strip(0, top, (-x0).clamp(0, rw), bottom);
            draw_strip((sw - x0).clamp(0, rw), top, rw, bottom);

            context.PSSetShaderResources(0, Some(&[None]));
            context.OMSetRenderTargets(None, None);
            context.RSSetState(None);
        }
    }

    unsafe fn queue_comparison(
        context: &ID3D11DeviceContext,
        compare_cs: &ID3D11ComputeShader,
        s: &mut GlassSurfaceSlot,
    ) {
        unsafe {
            if !s.comparison_pending || s.in_flight.len() >= K_SLOTS {
                return;
            }
            s.comparison_pending = false;
            if s.mips_dirty {
                context.GenerateMips(&s.roi_srv);
                s.mips_dirty = false;
            }

            if s.has_presented {
                let zero = [0u32; 4];
                context.ClearUnorderedAccessViewUint(&s.cmp_uav, &zero);
                context.CSSetShader(compare_cs, None);
                context.CSSetShaderResources(
                    0,
                    Some(&[Some(s.roi_srv.clone()), Some(s.presented_srv.clone())]),
                );
                context.CSSetUnorderedAccessViews(0, 1, Some(&Some(s.cmp_uav.clone())), None);
                context.CSSetConstantBuffers(0, Some(&[Some(s.cmp_cb.clone())]));
                context.Dispatch(
                    (s.roi_w + K_COMPARE_GROUP - 1) / K_COMPARE_GROUP,
                    (s.roi_h + K_COMPARE_GROUP - 1) / K_COMPARE_GROUP,
                    1,
                );
                context.CSSetShaderResources(0, Some(&[None, None]));
                context.CSSetUnorderedAccessViews(0, 1, Some(&None), None);
            }

            let slot = s.next_slot;
            s.next_slot = (s.next_slot + 1) % K_SLOTS;
            s.slots[slot].origin = s.roi_origin;
            if s.has_presented {
                context.CopyResource(&s.slots[slot].counters, &s.cmp_out);
            }
            context.CopySubresourceRegion(
                &s.slots[slot].grid,
                0,
                0,
                0,
                0,
                &s.roi_tex,
                s.grid_mip,
                None,
            );
            s.in_flight.push_back(slot);
        }
    }

    unsafe fn poll_readback(
        context: &ID3D11DeviceContext,
        s: &mut GlassSurfaceSlot,
    ) -> Option<ReadbackData> {
        unsafe {
            let mut merged: Option<ReadbackData> = None;
            while let Some(&slot) = s.in_flight.front() {
                let mut changed = true;
                if s.has_presented {
                    let mut m_cnt = D3D11_MAPPED_SUBRESOURCE::default();
                    let hr = context.Map(
                        &s.slots[slot].counters,
                        0,
                        D3D11_MAP_READ,
                        D3D11_MAP_FLAG_DO_NOT_WAIT.0 as u32,
                        Some(&mut m_cnt),
                    );
                    if hr.is_err() {
                        break;
                    }
                    changed = *(m_cnt.pData as *const u32) != 0;
                    context.Unmap(&s.slots[slot].counters, 0);
                }

                let mut m_grid = D3D11_MAPPED_SUBRESOURCE::default();
                let hr_g = context.Map(
                    &s.slots[slot].grid,
                    0,
                    D3D11_MAP_READ,
                    D3D11_MAP_FLAG_DO_NOT_WAIT.0 as u32,
                    Some(&mut m_grid),
                );
                if hr_g.is_err() {
                    break;
                }

                let gw = s.grid_w;
                let gh = s.grid_h;
                let mut luma = vec![0.0f32; gw * gh];
                let base = m_grid.pData as *const u8;
                let pitch = m_grid.RowPitch as usize;
                for y in 0..gh {
                    let row = base.add(y * pitch);
                    for x in 0..gw {
                        let px = row.add(x * 4);
                        let b = *px as f32;
                        let g = *px.add(1) as f32;
                        let r = *px.add(2) as f32;
                        luma[y * gw + x] = (0.0722 * b + 0.7152 * g + 0.2126 * r) / 255.0;
                    }
                }
                context.Unmap(&s.slots[slot].grid, 0);
                s.in_flight.pop_front();

                let prev_changed = merged.as_ref().map(|m| m.changed).unwrap_or(false);
                merged = Some(ReadbackData {
                    changed: changed || prev_changed,
                    grid_w: gw,
                    grid_h: gh,
                    cell_x: (s.roi_w as f32) / (gw as f32),
                    cell_y: (s.roi_h as f32) / (gh as f32),
                    origin: s.slots[slot].origin,
                    luma,
                });
            }
            merged
        }
    }

    fn update_surface_ink_grid(
        s: &mut GlassSurfaceSlot,
        rb: &ReadbackData,
        req: &GlassRenderRequest,
        now_ms: f64,
    ) {
        let scale = req.comp_scale_x.max(1.0);
        let cell = (20.0 * scale).max(8.0);
        let gw = ((s.w as f32 / cell).ceil() as usize).max(1);
        let gh = ((s.h as f32 / cell).ceil() as usize).max(1);
        let cell_x = (s.w as f32) / (gw as f32);
        let cell_y = (s.h as f32) / (gh as f32);
        let pad_x = rb.origin.x as f32;
        let pad_y = rb.origin.y as f32;

        let same_size = s.pending_ink_grid.w == gw && s.pending_ink_grid.h == gh;
        let mut next_dark = vec![0u8; gw * gh];
        let mut next_luma = vec![0.0f32; gw * gh];
        let mut dark_cells = 0usize;

        for y in 0..gh {
            for x in 0..gw {
                let idx = y * gw + x;
                let was = if same_size {
                    s.pending_ink_grid.dark[idx] != 0
                } else {
                    s.majority_dark
                };
                let x0 = (x as f32) * cell_x + pad_x;
                let y0 = (y as f32) * cell_y + pad_y;
                let raw_luma = rb.region_luma(x0, y0, x0 + cell_x, y0 + cell_y);
                let g_luma = compute_glass_luma(
                    raw_luma,
                    req.highlight,
                    req.tint_mix,
                    [req.tint_r, req.tint_g, req.tint_b],
                );
                let mut is_dark = was;
                if !was && g_luma > K_DARK_INK_ABOVE {
                    is_dark = true;
                } else if was && g_luma < K_LIGHT_INK_BELOW {
                    is_dark = false;
                }
                next_dark[idx] = if is_dark { 1 } else { 0 };
                next_luma[idx] = g_luma;
                if is_dark {
                    dark_cells += 1;
                }
            }
        }

        let dark_changed = !same_size || s.pending_ink_grid.dark != next_dark;
        s.pending_ink_grid = InkGrid {
            w: gw,
            h: gh,
            cell_x,
            cell_y,
            dark: next_dark,
            luma: next_luma,
        };
        s.majority_dark = dark_cells * 2 >= gw * gh;

        if dark_changed {
            s.ink_dirty = true;
            if rb.changed {
                s.ink_settle_ms = now_ms;
            }
        } else {
            // Keep smooth luma fresh even within hysteresis band
            s.ink_grid.luma.clone_from(&s.pending_ink_grid.luma);
        }

        // First measurement publishes immediately; later desktop transitions debounce 250 ms
        if s.ink_grid.w == 0 || (s.ink_dirty && (now_ms - s.ink_settle_ms >= K_DESKTOP_SETTLE_MS || req.backdrop_kind != 2)) {
            s.ink_grid = s.pending_ink_grid.clone();
            s.ink_dirty = false;
        }
    }

    pub fn render_surface(&mut self, id: u32, req: &GlassRenderRequest) -> i32 {
        let now = self.now_ms();

        // 1. Resolve source backdrop texture + relative origin + version
        let (src_tex, rel_x, rel_y, src_ver) = match req.backdrop_kind {
            2 => {
                let sw = self.surfaces.get(&id).map(|s| s.w as i32).unwrap_or(320);
                let sh = self.surfaces.get(&id).map(|s| s.h as i32).unwrap_or(80);
                let screen_rc = RECT {
                    left: req.src_x,
                    top: req.src_y,
                    right: req.src_x + sw,
                    bottom: req.src_y + sh,
                };
                let Some((tex, mon_bounds, ver, _)) = self.acquire_desktop_monitor_texture(screen_rc) else {
                    return 0;
                };
                (tex, req.src_x - mon_bounds.left, req.src_y - mon_bounds.top, ver)
            }
            1 => {
                let Some((tex, ver)) = self.ensure_scene_texture(true) else {
                    return 0;
                };
                (tex, req.src_x, req.src_y, ver)
            }
            _ => {
                let Some((tex, ver)) = self.ensure_scene_texture(false) else {
                    return 0;
                };
                (tex, req.src_x, req.src_y, ver)
            }
        };

        let Some(s) = self.surfaces.get_mut(&id) else {
            return -1;
        };

        unsafe {
            if s.sis_native_raw == 0 {
                return -1;
            }

            // 2. Copy padded & 64-px grid-aligned ROI when backdrop version or position changed
            let pos_key = (rel_x, rel_y, req.backdrop_kind);
            let need_roi_copy = !s.has_backdrop || s.last_src_version != src_ver || s.last_src_pos != pos_key;
            let mut backdrop_changed = !s.has_presented || s.last_src_pos != pos_key;

            if need_roi_copy {
                let mut fd = zeroed();
                src_tex.GetDesc(&mut fd);
                if fd.Width > 0 && fd.Height > 0 {
                    let mut x0 = rel_x - K_PAD;
                    let mut y0 = rel_y - K_PAD;
                    if s.aligned_backdrop {
                        x0 = ((x0 as f64 / 64.0).floor() as i32) * 64;
                        y0 = ((y0 as f64 / 64.0).floor() as i32) * 64;
                    }
                    s.roi_origin = POINT {
                        x: rel_x - x0,
                        y: rel_y - y0,
                    };
                    let x1 = x0 + s.roi_w as i32;
                    let y1 = y0 + s.roi_h as i32;
                    let cx0 = x0.max(0);
                    let cy0 = y0.max(0);
                    let cx1 = x1.min(fd.Width as i32);
                    let cy1 = y1.min(fd.Height as i32);
                    if cx1 > cx0 && cy1 > cy0 {
                        let bx = D3D11_BOX {
                            left: cx0 as u32,
                            top: cy0 as u32,
                            front: 0,
                            right: cx1 as u32,
                            bottom: cy1 as u32,
                            back: 1,
                        };
                        self.context.CopySubresourceRegion(
                            &s.roi_tex,
                            0,
                            (cx0 - x0) as u32,
                            (cy0 - y0) as u32,
                            0,
                            &src_tex,
                            0,
                            Some(&bx),
                        );
                    }
                    if x0 < 0 || y0 < 0 || x1 > fd.Width as i32 || y1 > fd.Height as i32 {
                        Self::extend_backdrop_edges(
                            &self.device,
                            &self.context,
                            &self.vs,
                            &self.edge_ps,
                            &self.edge_cb,
                            &self.scissor_rs,
                            s,
                            &src_tex,
                            &fd,
                            x0,
                            y0,
                        );
                    }
                    s.mips_dirty = true;
                    s.has_backdrop = true;
                    s.comparison_pending = true;
                    s.last_src_version = src_ver;
                    s.last_src_pos = pos_key;
                    Self::queue_comparison(&self.context, &self.compare_cs, s);
                }
            }

            if let Some(rb) = Self::poll_readback(&self.context, s) {
                backdrop_changed |= rb.changed;
                Self::update_surface_ink_grid(s, &rb, req, now);
                s.last_readback = Some(rb);
            } else if let Some(rb) = s.last_readback.clone() {
                Self::update_surface_ink_grid(s, &rb, req, now);
            }
            Self::queue_comparison(&self.context, &self.compare_cs, s);

            if !s.has_backdrop {
                return 0;
            }

            // 3. Assemble exact 528-byte GlassParams
            let mut gp = GlassParams::default();
            gp.size = [s.w as f32, s.h as f32];
            gp.roi_origin = [s.roi_origin.x as f32, s.roi_origin.y as f32];
            gp.roi_size = [s.roi_w as f32, s.roi_h as f32];
            gp.radius = req.radius_px.max(0.0);
            gp.edge = req.edge_px.max(1.0);
            gp.refract = req.refract_px.max(0.0);
            gp.dispersion = req.dispersion.clamp(0.0, 1.5);
            let blur = req.blur.clamp(0.0, 1.2);
            gp.blur_lod = 1.0 + 4.5 * blur;
            gp.blur_mix = (blur * 4.0).min(1.0);
            gp.tint_mix = req.tint_mix.clamp(0.0, 1.0);
            gp.tint = [req.tint_r, req.tint_g, req.tint_b, 1.0];
            gp.highlight = req.highlight.clamp(0.0, 2.0);
            gp.shadow = req.shadow.clamp(0.0, 1.0);
            gp.inset = req.inset_px.max(0.0);
            gp.fade = req.fade.clamp(0.0, 1.0);
            gp.rotate = req.rotate_rad;
            if req.shape_r > req.shape_l && req.shape_b > req.shape_t {
                gp.shape = [req.shape_l, req.shape_t, req.shape_r, req.shape_b];
            } else {
                gp.shape = [
                    gp.inset,
                    gp.inset,
                    (s.w as f32 - gp.inset).max(gp.inset + 1.0),
                    (s.h as f32 - gp.inset).max(gp.inset + 1.0),
                ];
            }
            gp.ripple = [req.ripple_x, req.ripple_y, req.ripple_r, req.ripple_a];
            gp.wave = [req.wave_x, req.wave_w, req.wave_h, req.wave_y];
            gp.pad1 = req.flow_phase;
            gp.pad2 = [
                if req.vel_x.is_finite() { req.vel_x.clamp(-1.0, 1.0) } else { 0.0 },
                if req.vel_y.is_finite() { req.vel_y.clamp(-1.0, 1.0) } else { 0.0 },
            ];
            let pc = req.part_count.clamp(0, 4) as usize;
            gp.part_count = pc as f32;
            gp.melt = req.melt_px;
            gp.part_mix = req.part_mix;
            for i in 0..pc {
                gp.part_rect[i] = req.part_rects[i];
                gp.part_radii[i] = req.part_radii[i];
            }

            // 4. Zero-idle GPU suppression: skip shading & BeginDraw if neither backdrop nor params changed!
            let params_same = s.has_presented && gp == s.last_params;
            if !backdrop_changed && !need_roi_copy && params_same {
                return 0;
            }

            if s.mips_dirty {
                self.context.GenerateMips(&s.roi_srv);
                s.mips_dirty = false;
            }

            let update_rc = RECT {
                left: 0,
                top: 0,
                right: s.w as i32,
                bottom: s.h as i32,
            };
            let raw_sis = s.sis_native_raw as *mut RawSurfaceImageSourceNative;
            let mut dxgi_surf_raw: *mut c_void = null_mut();
            let mut atlas_offset = POINT::default();
            let mut bd_hr = ((*(*raw_sis).vtbl).begin_draw)(
                raw_sis as *mut c_void,
                update_rc,
                &mut dxgi_surf_raw,
                &mut atlas_offset,
            );
            if bd_hr == E_SURFACE_CONTENTS_LOST {
                if let Ok(dxgi_dev) = self.device.cast::<IDXGIDevice>() {
                    let _ = ((*(*raw_sis).vtbl).set_device)(raw_sis as *mut c_void, dxgi_dev.as_raw());
                    bd_hr = ((*(*raw_sis).vtbl).begin_draw)(
                        raw_sis as *mut c_void,
                        update_rc,
                        &mut dxgi_surf_raw,
                        &mut atlas_offset,
                    );
                }
            }
            if bd_hr < 0 || dxgi_surf_raw.is_null() {
                return if bd_hr == E_SURFACE_CONTENTS_LOST { -10 } else { 0 };
            }

            let mut drew_ok = false;
            {
                let dxgi_surf = IDXGISurface::from_raw(dxgi_surf_raw);
                if let Ok(atlas_tex) = dxgi_surf.cast::<ID3D11Texture2D>() {
                    let mut rtv_opt: Option<ID3D11RenderTargetView> = None;
                    if self
                        .device
                        .CreateRenderTargetView(&atlas_tex, None, Some(&mut rtv_opt))
                        .is_ok()
                    {
                        if let Some(atlas_rtv) = rtv_opt {
                            // CRITICAL: SurfaceImageSource shares a WinUI texture atlas at `atlas_offset`!
                            // NEVER call ClearRenderTargetView (that would wipe sibling surfaces in the atlas).
                            // Instead, bind opaque BlendState(None) and scissor to [offset..offset+size] so
                            // atrium_glass.hlsl writes premultiplied (0,0,0,0), shadow, and glass directly!
                            self.context.OMSetRenderTargets(Some(&[Some(atlas_rtv)]), None);
                            self.context.OMSetBlendState(None, None, 0xFFFF_FFFF);
                            let vp = D3D11_VIEWPORT {
                                TopLeftX: atlas_offset.x as f32,
                                TopLeftY: atlas_offset.y as f32,
                                Width: s.w as f32,
                                Height: s.h as f32,
                                MinDepth: 0.0,
                                MaxDepth: 1.0,
                            };
                            self.context.RSSetViewports(Some(&[vp]));
                            self.context.RSSetState(&self.scissor_rs);
                            let atlas_sc = RECT {
                                left: atlas_offset.x,
                                top: atlas_offset.y,
                                right: atlas_offset.x + s.w as i32,
                                bottom: atlas_offset.y + s.h as i32,
                            };
                            self.context.RSSetScissorRects(Some(&[atlas_sc]));
                            self.context.IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
                            self.context.IASetInputLayout(None);
                            self.context.VSSetShader(&self.vs, None);
                            let basic = gp.part_count < 0.5
                                && gp.tail[2] <= 0.0
                                && gp.wave[2] <= 0.0
                                && gp.pad2[0].abs() < 1e-4
                                && gp.pad2[1].abs() < 1e-4;
                            self.context
                                .PSSetShader(if basic { &self.glass_basic_ps } else { &self.glass_ps }, None);
                            self.context.PSSetConstantBuffers(0, Some(&[Some(self.glass_cb.clone())]));
                            self.context.PSSetShaderResources(0, Some(&[Some(s.roi_srv.clone())]));
                            self.context.PSSetSamplers(0, Some(&[Some(self.linear_sampler.clone())]));
                            self.context.UpdateSubresource(
                                &self.glass_cb,
                                0,
                                None,
                                &gp as *const _ as *const c_void,
                                0,
                                0,
                            );
                            self.context.Draw(3, 0);

                            self.context.RSSetState(None);
                            self.context.PSSetShaderResources(0, Some(&[None]));
                            self.context.OMSetRenderTargets(None, None);
                            drew_ok = true;
                        }
                    }
                }
            }

            let ed_hr = ((*(*raw_sis).vtbl).end_draw)(raw_sis as *mut c_void);
            let _ = shape_scissor_rect;
            if drew_ok && ed_hr >= 0 {
                s.has_presented = true;
                s.last_params = gp;
                self.context.CopySubresourceRegion(
                    &s.presented_tex,
                    0,
                    0,
                    0,
                    0,
                    &s.roi_tex,
                    0,
                    None,
                );
                return 1;
            }
            if ed_hr == E_SURFACE_CONTENTS_LOST {
                return -10;
            }
            0
        }
    }

    pub fn query_ink(&self, id: u32, x0: f32, y0: f32, x1: f32, y1: f32, out_luma: &mut f32) -> i32 {
        let Some(s) = self.surfaces.get(&id) else {
            *out_luma = 0.25;
            return 0;
        };
        let (dark, lum) = s.ink_grid.query_rect(x0, y0, x1, y1);
        *out_luma = lum;
        if dark { 1 } else { 0 }
    }

    /// Headless GPU verification helper for unit tests (`cargo test`).
    pub fn render_offscreen_test(&mut self, w: u32, h: u32) -> Result<(Vec<u8>, bool), String> {
        unsafe {
            let Some((scene_tex, _)) = self.ensure_scene_texture(false) else {
                return Err("ensure_scene_texture failed".to_string());
            };
            let (roi_w, roi_h, roi_tex, roi_srv, _roi_rtv, _, _, _, _, _, _, _, _, _) =
                Self::build_size_dependent_resources(&self.device, &self.context, w, h, true)?;

            let bx = D3D11_BOX {
                left: 0,
                top: 0,
                front: 0,
                right: roi_w.min(self.scene.win_w),
                bottom: roi_h.min(self.scene.win_h),
                back: 1,
            };
            self.context
                .CopySubresourceRegion(&roi_tex, 0, 0, 0, 0, &scene_tex, 0, Some(&bx));
            self.context.GenerateMips(&roi_srv);

            let out_td = D3D11_TEXTURE2D_DESC {
                Width: w,
                Height: h,
                MipLevels: 1,
                ArraySize: 1,
                Format: DXGI_FORMAT_B8G8R8A8_UNORM,
                SampleDesc: DXGI_SAMPLE_DESC { Count: 1, Quality: 0 },
                Usage: D3D11_USAGE_DEFAULT,
                BindFlags: D3D11_BIND_RENDER_TARGET.0 as u32,
                CPUAccessFlags: 0,
                MiscFlags: 0,
            };
            let mut out_tex = None;
            self.device.CreateTexture2D(&out_td, None, Some(&mut out_tex)).map_err(|e| e.to_string())?;
            let out_tex = out_tex.unwrap();
            let mut rtv = None;
            self.device.CreateRenderTargetView(&out_tex, None, Some(&mut rtv)).map_err(|e| e.to_string())?;
            let rtv = rtv.unwrap();

            let mut gp = GlassParams::default();
            gp.size = [w as f32, h as f32];
            gp.roi_origin = [64.0, 64.0];
            gp.roi_size = [roi_w as f32, roi_h as f32];
            gp.inset = 14.0;
            gp.radius = 24.0;
            gp.shape = [14.0, 14.0, (w as f32) - 14.0, (h as f32) - 14.0];

            let clear = [0.0f32; 4];
            self.context.ClearRenderTargetView(&rtv, &clear);
            self.context.OMSetRenderTargets(Some(&[Some(rtv)]), None);
            self.context.OMSetBlendState(&self.premul_blend, None, 0xFFFF_FFFF);
            let vp = D3D11_VIEWPORT {
                TopLeftX: 0.0,
                TopLeftY: 0.0,
                Width: w as f32,
                Height: h as f32,
                MinDepth: 0.0,
                MaxDepth: 1.0,
            };
            self.context.RSSetViewports(Some(&[vp]));
            self.context.IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
            self.context.VSSetShader(&self.vs, None);
            self.context.PSSetShader(&self.glass_ps, None);
            self.context.PSSetConstantBuffers(0, Some(&[Some(self.glass_cb.clone())]));
            self.context.PSSetShaderResources(0, Some(&[Some(roi_srv)]));
            self.context.PSSetSamplers(0, Some(&[Some(self.linear_sampler.clone())]));
            self.context.UpdateSubresource(
                &self.glass_cb,
                0,
                None,
                &gp as *const _ as *const c_void,
                0,
                0,
            );
            self.context.Draw(3, 0);
            self.context.OMSetRenderTargets(None, None);

            let stg_td = D3D11_TEXTURE2D_DESC {
                Usage: D3D11_USAGE_STAGING,
                BindFlags: 0,
                CPUAccessFlags: D3D11_CPU_ACCESS_READ.0 as u32,
                ..out_td
            };
            let mut stg = None;
            self.device.CreateTexture2D(&stg_td, None, Some(&mut stg)).map_err(|e| e.to_string())?;
            let stg = stg.unwrap();
            self.context.CopyResource(&stg, &out_tex);
            let mut mapped = D3D11_MAPPED_SUBRESOURCE::default();
            self.context
                .Map(&stg, 0, D3D11_MAP_READ, 0, Some(&mut mapped))
                .map_err(|e| e.to_string())?;
            let mut pixels = vec![0u8; (w * h * 4) as usize];
            for y in 0..h as usize {
                let src_row = (mapped.pData as *const u8).add(y * mapped.RowPitch as usize);
                let dst_row = &mut pixels[y * (w as usize) * 4..(y + 1) * (w as usize) * 4];
                dst_row.copy_from_slice(std::slice::from_raw_parts(src_row, (w as usize) * 4));
            }
            self.context.Unmap(&stg, 0);
            let center_alpha = pixels[((h as usize / 2) * (w as usize) + (w as usize / 2)) * 4 + 3];
            Ok((pixels, center_alpha == 255))
        }
    }
}

pub fn ensure_engine_initialized() -> i32 {
    let Ok(mut guard) = engine_lock().lock() else { return -1 };
    if guard.is_some() {
        return 0;
    }
    match AtriumGlassEngine::new() {
        Ok(eng) => {
            if let Some(rt) = crate::l0::get_runtime() {
                rt.logger.info("L2::AtriumGlass", "Initialized D3D11 + HLSL Atrium Liquid Glass engine");
            }
            *guard = Some(eng);
            0
        }
        Err(err) => {
            if let Some(rt) = crate::l0::get_runtime() {
                rt.logger.error("L2::AtriumGlass", &err);
            }
            -2
        }
    }
}

pub fn notify_artwork_rgba(rgba: &[u8], w: u32, h: u32) {
    let _ = ensure_engine_initialized();
    if let Ok(mut guard) = engine_lock().lock() {
        if let Some(eng) = guard.as_mut() {
            eng.update_artwork_rgba(rgba, w, h);
        }
    }
}

pub fn notify_stage_bgra(bgra: &[u8], w: u32, h: u32) {
    if let Ok(mut guard) = engine_lock().lock() {
        if let Some(eng) = guard.as_mut() {
            eng.update_stage_bgra(bgra, w, h);
        }
    }
}

// ---- C FFI Exports for Spinora WinUI 3 (`NativeCore.cs`) ----

#[unsafe(no_mangle)]
pub extern "C" fn spinora_glass_init() -> i32 {
    ensure_engine_initialized()
}

/// Configure Atrium's `WCA_EXCLUDED_FROM_DDA = 24` self-exclusion on a popup/island HWND.
/// `mode == 1`: Exclude from DXGI Desktop Duplication while staying VISIBLE to screenshots & OBS (`returns 2`),
/// or fall back to `WDA_EXCLUDEFROMCAPTURE` (`returns 1`) if DDA is unavailable on that display.
/// `mode == 0`: Clear exclusion (`WDA_NONE`, `returns 0`).
#[unsafe(no_mangle)]
pub extern "C" fn spinora_glass_set_capture_exclusion(hwnd_val: isize, mode: i32) -> i32 {
    if hwnd_val == 0 {
        return -1;
    }
    let _ = ensure_engine_initialized();
    let hwnd = HWND(hwnd_val as *mut c_void);
    unsafe {
        if mode <= 0 {
            let mut off: i32 = 0;
            if let Some(set_wca) = get_set_window_composition_attribute() {
                let mut d = WindowCompositionAttribData {
                    attrib: WCA_EXCLUDED_FROM_DDA,
                    pv_data: &mut off as *mut _ as *mut c_void,
                    cb_data: size_of::<i32>(),
                };
                let _ = set_wca(hwnd, &mut d);
            }
            let _ = SetWindowDisplayAffinity(hwnd, WDA_NONE);
            return 0;
        }

        let mut wca_ok = false;
        let mut on: i32 = 1;
        if let Some(set_wca) = get_set_window_composition_attribute() {
            let mut d = WindowCompositionAttribData {
                attrib: WCA_EXCLUDED_FROM_DDA,
                pv_data: &mut on as *mut _ as *mut c_void,
                cb_data: size_of::<i32>(),
            };
            wca_ok = set_wca(hwnd, &mut d).as_bool();
        }

        let dda_ok = engine_lock()
            .lock()
            .ok()
            .and_then(|g| g.as_ref().map(|e| e.can_use_dda_on_monitor(hwnd)))
            .unwrap_or(false);

        if wca_ok && dda_ok {
            let _ = SetWindowDisplayAffinity(hwnd, WDA_NONE);
            2
        } else {
            let _ = SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE);
            1
        }
    }
}

/// # Safety
/// `sis_unknown_ptr` must be a valid `IUnknown*` of a WinUI 3 `SurfaceImageSource`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn spinora_glass_create_surface(
    sis_unknown_ptr: *mut c_void,
    width: u32,
    height: u32,
    aligned_backdrop: bool,
) -> u32 {
    if ensure_engine_initialized() != 0 {
        return 0;
    }
    let Ok(mut guard) = engine_lock().lock() else { return 0 };
    let Some(eng) = guard.as_mut() else { return 0 };
    match unsafe { eng.create_surface(sis_unknown_ptr, width, height, aligned_backdrop) } {
        Ok(id) => id,
        Err(err) => {
            if let Some(rt) = crate::l0::get_runtime() {
                rt.logger.error("L2::AtriumGlass", &err);
            }
            0
        }
    }
}

/// # Safety
/// `sis_unknown_ptr` must be a valid `IUnknown*` of a newly sized WinUI 3 `SurfaceImageSource`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn spinora_glass_resize_surface(
    surface_id: u32,
    sis_unknown_ptr: *mut c_void,
    width: u32,
    height: u32,
) -> i32 {
    let Ok(mut guard) = engine_lock().lock() else { return -1 };
    let Some(eng) = guard.as_mut() else { return -2 };
    if unsafe { eng.resize_surface(surface_id, sis_unknown_ptr, width, height) }.is_ok() {
        0
    } else {
        -3
    }
}

#[unsafe(no_mangle)]
pub extern "C" fn spinora_glass_destroy_surface(surface_id: u32) {
    if let Ok(mut guard) = engine_lock().lock() {
        if let Some(eng) = guard.as_mut() {
            eng.destroy_surface(surface_id);
        }
    }
}

/// # Safety
/// `req_ptr` must point to a valid `GlassRenderRequest`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn spinora_glass_render_surface(
    surface_id: u32,
    req_ptr: *const GlassRenderRequest,
) -> i32 {
    if surface_id == 0 || req_ptr.is_null() {
        return -1;
    }
    let req = unsafe { &*req_ptr };
    let Ok(mut guard) = engine_lock().lock() else { return -2 };
    let Some(eng) = guard.as_mut() else { return -3 };
    eng.render_surface(surface_id, req)
}

/// Query Atrium's `20 DIP` spatial `InkGrid` under `(x0, y0, x1, y1)` in surface physical pixels.
/// Returns `1` for Dark Ink (`#111317`), `0` for Light Ink (`#FFFFFF`), and writes `out_luma`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn spinora_glass_query_ink(
    surface_id: u32,
    x0: f32,
    y0: f32,
    x1: f32,
    y1: f32,
    out_luma_ptr: *mut f32,
) -> i32 {
    let mut lum = 0.25f32;
    let rc = if let Ok(guard) = engine_lock().lock() {
        if let Some(eng) = guard.as_ref() {
            eng.query_ink(surface_id, x0, y0, x1, y1, &mut lum)
        } else {
            0
        }
    } else {
        0
    };
    if !out_luma_ptr.is_null() {
        unsafe {
            *out_luma_ptr = lum;
        }
    }
    rc
}

#[unsafe(no_mangle)]
pub extern "C" fn spinora_glass_update_scene_state(
    win_w: u32,
    win_h: u32,
    mode: u32,
    stage_visible: bool,
    stage_x: f32,
    stage_y: f32,
    stage_w: f32,
    stage_h: f32,
    stop1_rgba: u32,
    stop2_rgba: u32,
    stop3_rgba: u32,
    orb1_rgba: u32,
    orb2_rgba: u32,
) {
    let _ = ensure_engine_initialized();
    let unpack = |c: u32| -> [f32; 4] {
        [
            ((c >> 16) & 0xFF) as f32 / 255.0,
            ((c >> 8) & 0xFF) as f32 / 255.0,
            (c & 0xFF) as f32 / 255.0,
            ((c >> 24) & 0xFF) as f32 / 255.0,
        ]
    };
    if let Ok(mut guard) = engine_lock().lock() {
        if let Some(eng) = guard.as_mut() {
            eng.update_scene_state(
                win_w,
                win_h,
                mode,
                stage_visible,
                [stage_x, stage_y, stage_w, stage_h],
                unpack(stop1_rgba),
                unpack(stop2_rgba),
                unpack(stop3_rgba),
                unpack(orb1_rgba),
                unpack(orb2_rgba),
            );
        }
    }
}

/// # Safety
/// `bgra_ptr` must point to `width * height * 4` readable BGRA8 bytes.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn spinora_glass_upload_unified_cover_bgra(
    bgra_ptr: *const u8,
    width: u32,
    height: u32,
) {
    if bgra_ptr.is_null() || width == 0 || height == 0 {
        return;
    }
    let _ = ensure_engine_initialized();
    let slice = unsafe { std::slice::from_raw_parts(bgra_ptr, (width as usize) * (height as usize) * 4) };
    if let Ok(mut guard) = engine_lock().lock() {
        if let Some(eng) = guard.as_mut() {
            eng.update_unified_cover_bgra(slice, width, height);
        }
    }
}

/// # Safety
/// If `bgra_ptr` is non-null, it must point to `width * height * 4` readable BGRA8 bytes.
/// Pass `null` or `alpha <= 0` to clear the live motion video layer.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn spinora_glass_upload_motion_video_bgra(
    bgra_ptr: *const u8,
    width: u32,
    height: u32,
    width_frac: f32,
    aspect: f32,
    alpha: f32,
) {
    let _ = ensure_engine_initialized();
    let opt = if bgra_ptr.is_null() || width == 0 || height == 0 || alpha <= 0.001 {
        None
    } else {
        Some(unsafe { std::slice::from_raw_parts(bgra_ptr, (width as usize) * (height as usize) * 4) })
    };
    if let Ok(mut guard) = engine_lock().lock() {
        if let Some(eng) = guard.as_mut() {
            eng.update_motion_video_bgra(opt, width, height, width_frac, aspect, alpha);
        }
    }
}

/// # Safety
/// `bgra_ptr` must point to `width * height * 4` readable BGRA8 bytes.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn spinora_glass_upload_ambient_backdrop_bgra(
    bgra_ptr: *const u8,
    width: u32,
    height: u32,
) {
    if bgra_ptr.is_null() || width == 0 || height == 0 {
        return;
    }
    let _ = ensure_engine_initialized();
    let slice = unsafe { std::slice::from_raw_parts(bgra_ptr, (width as usize) * (height as usize) * 4) };
    if let Ok(mut guard) = engine_lock().lock() {
        if let Some(eng) = guard.as_mut() {
            eng.update_ambient_backdrop_bgra(slice, width, height);
        }
    }
}

/// # Safety
/// If `bgra_ptr` is non-null, it must point to `width * height * 4` readable BGRA8 bytes.
/// Pass `null` or `width = 0` to clear the modal/popover snapshot.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn spinora_glass_upload_overlay_snapshot_bgra(
    bgra_ptr: *const u8,
    x: f32,
    y: f32,
    width: u32,
    height: u32,
) {
    let _ = ensure_engine_initialized();
    let opt = if bgra_ptr.is_null() || width == 0 || height == 0 {
        None
    } else {
        Some(unsafe { std::slice::from_raw_parts(bgra_ptr, (width as usize) * (height as usize) * 4) })
    };
    if let Ok(mut guard) = engine_lock().lock() {
        if let Some(eng) = guard.as_mut() {
            eng.update_overlay_snapshot_bgra(opt, x, y, width, height);
        }
    }
}

#[allow(dead_code)]
fn _keep_cstr_import(_p: *const i8) -> Option<String> {
    if _p.is_null() {
        None
    } else {
        Some(unsafe { CStr::from_ptr(_p) }.to_string_lossy().into_owned())
    }
}

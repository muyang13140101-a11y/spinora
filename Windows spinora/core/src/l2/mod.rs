pub mod atrium_glass;
pub mod gpu;
pub mod pbr_stage;
pub mod scheduler;
pub mod video;

use std::ffi::{CString, c_char, c_void};
use std::sync::{Mutex, OnceLock};

pub struct L2Runtime {
    pub gpu: gpu::GpuContext,
    pub scheduler: scheduler::FrameScheduler,
    pub test_stage: Option<pbr_stage::PbrTestStage>,
}

static L2_STATE: OnceLock<Mutex<Option<L2Runtime>>> = OnceLock::new();

pub(crate) fn l2_lock() -> &'static Mutex<Option<L2Runtime>> {
    L2_STATE.get_or_init(|| Mutex::new(None))
}

#[unsafe(no_mangle)]
pub extern "C" fn spinora_l2_init_dx12() -> i32 {
    let Ok(mut guard) = l2_lock().lock() else { return -1 };
    if guard.is_some() {
        return 0;
    }
    match gpu::GpuContext::new_dx12() {
        Ok(ctx) => {
            if let Some(rt) = crate::l0::get_runtime() {
                rt.logger.info(
                    "L2::GPU",
                    &format!("Initialized {} on {}", ctx.backend_name, ctx.adapter_name),
                );
            }
            *guard = Some(L2Runtime {
                gpu: ctx,
                scheduler: scheduler::FrameScheduler::new(),
                test_stage: None,
            });
            0
        }
        Err(err) => {
            if let Some(rt) = crate::l0::get_runtime() {
                rt.logger.error("L2::GPU", &err);
            }
            -2
        }
    }
}

#[unsafe(no_mangle)]
pub extern "C" fn spinora_l2_get_adapter_name() -> *mut c_char {
    let name = l2_lock()
        .lock()
        .ok()
        .and_then(|g| g.as_ref().map(|r| format!("{} ({})", r.gpu.adapter_name, r.gpu.backend_name)))
        .unwrap_or_else(|| "uninitialized".to_string());
    CString::new(name)
        .unwrap_or_else(|_| CString::new("").unwrap())
        .into_raw()
}

/// # Safety
/// `panel_native_ptr` must be a valid `ISwapChainPanelNative` COM pointer from WinUI 3 `SwapChainPanel`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn spinora_l2_attach_swap_chain_panel(
    panel_native_ptr: *mut c_void,
    width: u32,
    height: u32,
) -> i32 {
    let Ok(mut guard) = l2_lock().lock() else { return -1 };
    let Some(l2) = guard.as_mut() else { return -2 };
    match unsafe { l2.gpu.attach_swap_chain_panel(panel_native_ptr, width, height) } {
        Ok(()) => {
            let fmt = l2.gpu.surface_config.as_ref().map(|c| c.format).unwrap_or(wgpu::TextureFormat::Bgra8Unorm);
            l2.test_stage = Some(pbr_stage::PbrTestStage::new(
                &l2.gpu,
                fmt,
                width.max(1),
                height.max(1),
            ));
            0
        }
        Err(err) => {
            if let Some(rt) = crate::l0::get_runtime() {
                rt.logger.error("L2::GPU", &err);
            }
            -3
        }
    }
}

#[unsafe(no_mangle)]
pub extern "C" fn spinora_l2_resize(width: u32, height: u32) -> i32 {
    let Ok(mut guard) = l2_lock().lock() else { return -1 };
    let Some(l2) = guard.as_mut() else { return -2 };
    l2.gpu.resize_surface(width, height);
    l2.scheduler.notify_interaction();
    0
}

#[unsafe(no_mangle)]
pub extern "C" fn spinora_l2_set_power_state(
    is_playing: bool,
    is_minimized: bool,
    active_animations: u32,
) {
    if let Ok(mut guard) = l2_lock().lock() {
        if let Some(l2) = guard.as_mut() {
            l2.scheduler.set_state(is_playing, is_minimized, active_animations);
        }
    }
}

/// Returns:
/// 1 = Frame rendered and presented
/// 0 = Skipped by 0-FPS idle power saver
/// <0 = Error / no attached surface
#[unsafe(no_mangle)]
pub extern "C" fn spinora_l2_render_frame(dt_secs: f32) -> i32 {
    let Ok(mut guard) = l2_lock().lock() else { return -1 };
    let Some(l2) = guard.as_mut() else { return -2 };

    if !l2.scheduler.should_render() {
        return 0;
    }
    let (Some(surface), Some(cfg), Some(stage)) = (
        l2.gpu.surface.as_ref(),
        l2.gpu.surface_config.as_ref(),
        l2.test_stage.as_mut(),
    ) else {
        return -3;
    };

    let frame = match surface.get_current_texture() {
        Ok(f) => f,
        Err(wgpu::SurfaceError::Lost | wgpu::SurfaceError::Outdated) => {
            surface.configure(&l2.gpu.device, cfg);
            return 0;
        }
        Err(_) => return -4,
    };

    let view = frame.texture.create_view(&Default::default());
    stage.render_to_view(&l2.gpu, &view, cfg.width, cfg.height, dt_secs);
    frame.present();
    1
}

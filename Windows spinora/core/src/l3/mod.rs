pub mod cassette_geometry;
pub mod cd_ceremony_and_handson;
pub mod cd_geometry;
pub mod cd_textures;
pub mod geometry;
pub mod gramophone_geometry;
pub mod palette;
pub mod scene;
pub mod spring;
pub mod vinyl_geometry;

use crate::l2::l2_lock;
use scene::{CarrierMode, L3Scene};
use std::ffi::{CStr, CString, c_char};
use std::sync::{Mutex, OnceLock};

static L3_STATE: OnceLock<Mutex<Option<L3Scene>>> = OnceLock::new();

fn l3_lock() -> &'static Mutex<Option<L3Scene>> {
    L3_STATE.get_or_init(|| Mutex::new(None))
}

#[unsafe(no_mangle)]
pub extern "C" fn spinora_l3_init_scene(width: u32, height: u32) -> i32 {
    let Ok(l2_guard) = l2_lock().lock() else { return -1 };
    let Some(l2) = l2_guard.as_ref() else { return -2 };
    let Ok(mut l3_guard) = l3_lock().lock() else { return -3 };
    let fmt = l2.gpu.surface_config.as_ref().map(|c| c.format).unwrap_or(wgpu::TextureFormat::Bgra8Unorm);
    *l3_guard = Some(L3Scene::new(&l2.gpu, fmt, width, height));
    0
}

#[unsafe(no_mangle)]
pub extern "C" fn spinora_l3_set_carrier(mode: u32) -> i32 {
    if let Ok(mut l2_guard) = l2_lock().lock() {
        if let Some(l2) = l2_guard.as_mut() {
            l2.scheduler.notify_interaction();
        }
    }
    let Ok(mut guard) = l3_lock().lock() else { return -1 };
    let Some(s) = guard.as_mut() else { return -2 };
    let next_mode = CarrierMode::from_u32(mode);
    if s.mode != next_mode {
        s.mode = next_mode;
        match next_mode {
            CarrierMode::Phonograph => {
                s.rot_x.target = 0.30;
                s.rot_y.target = -0.44;
                s.zoom.target = 6.20;
            }
            CarrierMode::Vinyl => {
                s.rot_x.target = 0.52;
                s.rot_y.target = -0.34;
                s.zoom.target = 6.20;
                s.vinyl_cover_open.target = 1.0;
            }
            CarrierMode::Cassette => {
                s.rot_x.target = 0.0;
                s.rot_y.target = 0.0;
                s.zoom.target = 6.20;
                s.cassette_open.target = 0.0;
            }
            _ => {
                s.rot_x.target = 0.08;
                s.rot_y.target = -0.18;
                s.zoom.target = 6.20;
            }
        }
    }
    0
}

#[unsafe(no_mangle)]
pub extern "C" fn spinora_l3_set_playing(is_playing: bool) {
    if let Ok(mut guard) = l3_lock().lock() {
        if let Some(s) = guard.as_mut() {
            s.is_playing = is_playing;
        }
    }
}

#[unsafe(no_mangle)]
pub extern "C" fn spinora_l3_pointer_drag(dx: f32, dy: f32) {
    if let Ok(mut guard) = l3_lock().lock() {
        if let Some(s) = guard.as_mut() {
            s.rot_y.target += dx * 0.008;
            s.rot_x.target = (s.rot_x.target + dy * 0.008).clamp(-1.1, 1.1);
            s.pointer_xy = [(dx * 0.02).clamp(-1.0, 1.0), (dy * 0.02).clamp(-1.0, 1.0)];
        }
    }
}

#[unsafe(no_mangle)]
pub extern "C" fn spinora_l3_pointer_wheel(delta: f32) {
    if let Ok(mut guard) = l3_lock().lock() {
        if let Some(s) = guard.as_mut() {
            s.zoom.target = (s.zoom.target - delta * 0.0038).clamp(2.8, 16.5);
        }
    }
}

#[unsafe(no_mangle)]
pub extern "C" fn spinora_l3_set_stage_viewport(ndc_x: f32, ndc_y: f32, stage_scale: f32) {
    if let Ok(mut guard) = l3_lock().lock() {
        if let Some(s) = guard.as_mut() {
            s.stage_ndc_offset = [ndc_x.clamp(-0.85, 0.85), ndc_y.clamp(-0.85, 0.85)];
            s.stage_scale = stage_scale.clamp(0.12, 1.25);
        }
    }
    if let Ok(mut l2_guard) = l2_lock().lock() {
        if let Some(l2) = l2_guard.as_mut() {
            l2.scheduler.notify_interaction();
        }
    }
}

#[unsafe(no_mangle)]
pub extern "C" fn spinora_l3_set_card_layout(
    card_world_x: f32,
    card_world_y: f32,
    card_world_w: f32,
    clear_world_h: f32,
) {
    if let Ok(mut guard) = l3_lock().lock() {
        if let Some(s) = guard.as_mut() {
            s.card_world_pos = [card_world_x.clamp(-1.5, 1.5), card_world_y.clamp(-1.5, 1.5)];
            s.card_world_size = [card_world_w.clamp(0.6, 4.2), clear_world_h.clamp(0.6, 4.2)];
        }
    }
    if let Ok(mut l2_guard) = l2_lock().lock() {
        if let Some(l2) = l2_guard.as_mut() {
            l2.scheduler.notify_interaction();
        }
    }
}

#[unsafe(no_mangle)]
pub extern "C" fn spinora_l3_toggle_open() {
    if let Ok(mut guard) = l3_lock().lock() {
        if let Some(s) = guard.as_mut() {
            s.lid_open.target = if s.lid_open.target > 0.5 { 0.0 } else { 1.0 };
            s.vinyl_cover_open.target = if s.vinyl_cover_open.target > 0.5 { 0.0 } else { 1.0 };
            s.cassette_open.target = if s.cassette_open.target > 0.5 { 0.0 } else { 1.0 };
            s.cd_ctrl.hands_lid_target = Some(if s.cd_ctrl.lid_hinge_angle > -0.6 {
                -100.0f32.to_radians()
            } else {
                0.0
            });
        }
    }
}

#[unsafe(no_mangle)]
pub extern "C" fn spinora_l3_reset_view() {
    if let Ok(mut guard) = l3_lock().lock() {
        if let Some(s) = guard.as_mut() {
            match s.mode {
                CarrierMode::Phonograph => {
                    s.rot_x.target = 0.36;
                    s.rot_y.target = -0.46;
                    s.zoom.target = 6.20;
                }
                CarrierMode::Vinyl => {
                    s.rot_x.target = 0.56;
                    s.rot_y.target = -0.34;
                    s.zoom.target = 6.00;
                    s.vinyl_cover_open.target = 1.0;
                }
                CarrierMode::Cassette => {
                    s.rot_x.target = 0.0;
                    s.rot_y.target = 0.0;
                    s.zoom.target = 6.20;
                    s.cassette_open.target = 0.0;
                }
                _ => {
                    s.rot_x.target = 0.08;
                    s.rot_y.target = -0.18;
                    s.zoom.target = 6.20;
                }
            }
            s.lid_open.target = 0.0;
            s.cd_ctrl.reset_all_parts_to_pristine();
        }
    }
}

#[unsafe(no_mangle)]
pub extern "C" fn spinora_l3_pointer_event(
    event_kind: i32,
    pointer_id: u32,
    norm_x: f32,
    norm_y: f32,
    pixel_dx: f32,
    pixel_dy: f32,
    button_flags: i32,
) -> i32 {
    let mut rc = 0;
    if let Ok(mut guard) = l3_lock().lock() {
        if let Some(s) = guard.as_mut() {
            rc = s.handle_stage_pointer_event(
                event_kind,
                pointer_id,
                norm_x,
                norm_y,
                pixel_dx,
                pixel_dy,
                button_flags,
            );
        }
    }
    if let Ok(mut l2_guard) = l2_lock().lock() {
        if let Some(l2) = l2_guard.as_mut() {
            l2.scheduler.notify_interaction();
        }
    }
    rc
}

/// # Safety
/// All non-null pointers must be valid NUL-terminated UTF-8 strings.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn spinora_l3_update_cd_back_inlay(
    title_ptr: *const c_char,
    artist_ptr: *const c_char,
    album_ptr: *const c_char,
    line1_ptr: *const c_char,
    line2_ptr: *const c_char,
) {
    let to_str = |p: *const c_char| -> String {
        if p.is_null() {
            String::new()
        } else {
            unsafe { CStr::from_ptr(p) }.to_string_lossy().into_owned()
        }
    };
    let title = to_str(title_ptr);
    let artist = to_str(artist_ptr);
    let album = to_str(album_ptr);
    let line1 = to_str(line1_ptr);
    let line2 = to_str(line2_ptr);

    let Ok(l2_guard) = l2_lock().lock() else { return };
    let Some(l2) = l2_guard.as_ref() else { return };
    let Ok(mut l3_guard) = l3_lock().lock() else { return };
    let Some(s) = l3_guard.as_mut() else { return };
    s.update_cd_inlay_metadata(&l2.gpu, &title, &artist, &album, &line1, &line2);
}

/// # Safety
/// `text_ptr` must be a valid NUL-terminated UTF-8 string if non-null.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn spinora_l3_set_laser_engraving(text_ptr: *const c_char) {
    let text = if text_ptr.is_null() {
        String::new()
    } else {
        unsafe { CStr::from_ptr(text_ptr) }.to_string_lossy().into_owned()
    };
    let Ok(l2_guard) = l2_lock().lock() else { return };
    let Some(l2) = l2_guard.as_ref() else { return };
    let Ok(mut l3_guard) = l3_lock().lock() else { return };
    let Some(s) = l3_guard.as_mut() else { return };
    s.set_laser_engraving(&l2.gpu, &text);
}

/// # Safety
/// `track_key_ptr` must be a valid NUL-terminated UTF-8 string if non-null.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn spinora_l3_trigger_disc_swap_ceremony(track_key_ptr: *const c_char) {
    let key = if track_key_ptr.is_null() {
        String::new()
    } else {
        unsafe { CStr::from_ptr(track_key_ptr) }.to_string_lossy().into_owned()
    };
    if let Ok(mut guard) = l3_lock().lock() {
        if let Some(s) = guard.as_mut() {
            s.cd_ctrl.trigger_track_change_ceremony(key);
        }
    }
    if let Ok(mut l2_guard) = l2_lock().lock() {
        if let Some(l2) = l2_guard.as_mut() {
            l2.scheduler.notify_interaction();
        }
    }
}

/// # Safety
/// `rgba_ptr` must point to at least `width * height * 4` readable bytes.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn spinora_l3_set_artwork_rgba(
    rgba_ptr: *const u8,
    width: u32,
    height: u32,
) -> *mut c_char {
    if rgba_ptr.is_null() || width == 0 || height == 0 {
        return CString::new("{}").unwrap().into_raw();
    }
    let len = (width as usize) * (height as usize) * 4;
    let slice = unsafe { std::slice::from_raw_parts(rgba_ptr, len) };

    let Ok(l2_guard) = l2_lock().lock() else {
        return CString::new("{}").unwrap().into_raw();
    };
    let Some(l2) = l2_guard.as_ref() else {
        return CString::new("{}").unwrap().into_raw();
    };
    let Ok(mut l3_guard) = l3_lock().lock() else {
        return CString::new("{}").unwrap().into_raw();
    };
    let Some(s) = l3_guard.as_mut() else {
        return CString::new("{}").unwrap().into_raw();
    };

    s.set_artwork_rgba(&l2.gpu, slice, width, height);
    let json = serde_json::to_string(&s.palette).unwrap_or_else(|_| "{}".to_string());
    drop(l3_guard);
    drop(l2_guard);
    crate::l2::atrium_glass::notify_artwork_rgba(slice, width, height);
    CString::new(json).unwrap_or_else(|_| CString::new("{}").unwrap()).into_raw()
}

/// # Safety
/// `rgba_ptr` must point to at least `width * height * 4` readable RGBA8 bytes.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn spinora_l3_set_cassette_back_rgba(
    rgba_ptr: *const u8,
    width: u32,
    height: u32,
) {
    if rgba_ptr.is_null() || width == 0 || height == 0 {
        return;
    }
    let len = (width as usize) * (height as usize) * 4;
    let slice = unsafe { std::slice::from_raw_parts(rgba_ptr, len) };

    let Ok(l2_guard) = l2_lock().lock() else { return };
    let Some(l2) = l2_guard.as_ref() else { return };
    let Ok(mut l3_guard) = l3_lock().lock() else { return };
    let Some(s) = l3_guard.as_mut() else { return };

    s.set_cassette_back_rgba(&l2.gpu, slice, width, height);
    drop(l3_guard);
    drop(l2_guard);
    if let Ok(mut l2_mut) = l2_lock().lock() {
        if let Some(l2m) = l2_mut.as_mut() {
            l2m.scheduler.notify_interaction();
        }
    }
}

#[unsafe(no_mangle)]
pub extern "C" fn spinora_l3_get_palette_json() -> *mut c_char {
    let json = l3_lock()
        .lock()
        .ok()
        .and_then(|g| g.as_ref().map(|s| serde_json::to_string(&s.palette).unwrap_or_else(|_| "{}".to_string())))
        .unwrap_or_else(|| "{}".to_string());
    CString::new(json).unwrap_or_else(|_| CString::new("{}").unwrap()).into_raw()
}

/// Render the 3D carrier stage with transparent background directly into a caller-provided
/// BGRA8 buffer (`width * height * 4` bytes) for XAML `WriteableBitmap` composition.
/// Eliminating `<SwapChainPanel>` allows `LiquidGlassWinUI.LiquidGlassBrush` (`CreateBackdropBrush`)
/// to refract the entire XAML visual tree without any black swapchain occlusion.
/// Returns: 1 = rendered, 0 = skipped by 0-FPS power saver, <0 = error.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn spinora_l3_render_stage_bgra(
    width: u32,
    height: u32,
    dt_secs: f32,
    out_bgra_ptr: *mut u8,
) -> i32 {
    if out_bgra_ptr.is_null() || width == 0 || height == 0 {
        return -1;
    }
    let Ok(mut l2_guard) = l2_lock().lock() else { return -2 };
    let Some(l2) = l2_guard.as_mut() else { return -3 };
    let Ok(mut l3_guard) = l3_lock().lock() else { return -4 };
    let Some(s) = l3_guard.as_mut() else { return -5 };

    if s.has_active_animations() {
        l2.scheduler.notify_interaction();
    }
    if !l2.scheduler.should_render() {
        return 0;
    }

    let byte_len = (width as usize) * (height as usize) * 4;
    let out_slice = unsafe { std::slice::from_raw_parts_mut(out_bgra_ptr, byte_len) };
    let ok = l2.gpu.render_and_readback_persistent(width, height, out_slice, |view| {
        s.render_with_backdrop(&l2.gpu, view, width, height, dt_secs, false);
    });
    if ok {
        drop(l3_guard);
        drop(l2_guard);
        crate::l2::atrium_glass::notify_stage_bgra(out_slice, width, height);
        1
    } else {
        -6
    }
}

#[unsafe(no_mangle)]
pub extern "C" fn spinora_l3_render_frame(dt_secs: f32) -> i32 {
    let Ok(mut l2_guard) = l2_lock().lock() else { return -1 };
    let Some(l2) = l2_guard.as_mut() else { return -2 };
    let Ok(mut l3_guard) = l3_lock().lock() else { return -3 };
    let Some(s) = l3_guard.as_mut() else { return -4 };

    if s.has_active_animations() {
        l2.scheduler.notify_interaction();
    }
    if !l2.scheduler.should_render() {
        return 0;
    }
    let (Some(surface), Some(cfg)) = (l2.gpu.surface.as_ref(), l2.gpu.surface_config.as_ref()) else {
        return -5;
    };
    let frame = match surface.get_current_texture() {
        Ok(f) => f,
        Err(wgpu::SurfaceError::Lost | wgpu::SurfaceError::Outdated) => {
            surface.configure(&l2.gpu.device, cfg);
            return 0;
        }
        Err(_) => return -6,
    };
    let view = frame.texture.create_view(&Default::default());
    s.render_with_backdrop(&l2.gpu, &view, cfg.width, cfg.height, dt_secs, false);
    frame.present();
    1
}

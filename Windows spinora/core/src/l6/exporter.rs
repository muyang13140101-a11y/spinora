use crate::l2::gpu::GpuContext;
use crate::l3::scene::L3Scene;
use std::path::Path;

/// Render the current L3 scene offscreen at high resolution (e.g., 3840x2160 4K) and encode to PNG.
pub fn export_scene_png(
    gpu: &GpuContext,
    scene: &mut L3Scene,
    width: u32,
    height: u32,
    output_path: &Path,
) -> Result<(), String> {
    let w = width.max(64);
    let h = height.max(64);
    let fmt = wgpu::TextureFormat::Rgba8UnormSrgb;
    let tex = gpu.create_offscreen_texture(w, h, fmt);
    let view = tex.create_view(&Default::default());

    // Temporarily render with a fresh matching-format pipeline if needed, or reuse scene's BGRA pipeline:
    // Since GpuContext offscreen supports Bgra8UnormSrgb matching L3Scene's pipeline format, render BGRA8 and swizzle B<->R.
    let bgra_fmt = wgpu::TextureFormat::Bgra8UnormSrgb;
    let bgra_tex = gpu.create_offscreen_texture(w, h, bgra_fmt);
    let bgra_view = bgra_tex.create_view(&Default::default());
    let _ = (tex, view);

    scene.render(gpu, &bgra_view, w, h, 0.0);
    let mut pixels = gpu.readback_texture(&bgra_tex, w, h);
    for px in pixels.chunks_exact_mut(4) {
        px.swap(0, 2); // BGRA -> RGBA
    }

    if let Some(parent) = output_path.parent() {
        std::fs::create_dir_all(parent).map_err(|e| format!("create export dir: {e}"))?;
    }
    image::save_buffer_with_format(
        output_path,
        &pixels,
        w,
        h,
        image::ColorType::Rgba8,
        image::ImageFormat::Png,
    )
    .map_err(|e| format!("save png failed: {e}"))?;

    Ok(())
}

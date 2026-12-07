use std::ffi::c_void;
use std::sync::Mutex;

struct PersistentStageTarget {
    width: u32,
    height: u32,
    padded_row: u32,
    texture: wgpu::Texture,
    view: wgpu::TextureView,
    staging: wgpu::Buffer,
}

/// Core DX12-backed wgpu GPU context supporting both WinUI 3 `ISwapChainPanelNative`
/// zero-copy presentation and headless offscreen render targets for verification/export.
pub struct GpuContext {
    pub instance: wgpu::Instance,
    pub adapter: wgpu::Adapter,
    pub device: wgpu::Device,
    pub queue: wgpu::Queue,
    pub surface: Option<wgpu::Surface<'static>>,
    pub surface_config: Option<wgpu::SurfaceConfiguration>,
    pub backend_name: String,
    pub adapter_name: String,
    stage_cache: Mutex<Option<PersistentStageTarget>>,
}

impl GpuContext {
    pub fn new_dx12() -> Result<Self, String> {
        let instance = wgpu::Instance::new(&wgpu::InstanceDescriptor {
            backends: wgpu::Backends::DX12,
            ..Default::default()
        });

        let adapter = pollster::block_on(instance.request_adapter(&wgpu::RequestAdapterOptions {
            power_preference: wgpu::PowerPreference::HighPerformance,
            compatible_surface: None,
            force_fallback_adapter: false,
        }))
        .or_else(|| {
            pollster::block_on(instance.request_adapter(&wgpu::RequestAdapterOptions {
                power_preference: wgpu::PowerPreference::LowPower,
                compatible_surface: None,
                force_fallback_adapter: true,
            }))
        })
        .ok_or_else(|| "No DX12-capable GPU adapter found".to_string())?;

        let info = adapter.get_info();
        let backend_name = format!("{:?}", info.backend);
        let adapter_name = info.name.clone();

        let (device, queue) = pollster::block_on(adapter.request_device(
            &wgpu::DeviceDescriptor {
                label: Some("spinora-dx12-device"),
                required_features: wgpu::Features::empty(),
                required_limits: wgpu::Limits::default(),
                memory_hints: wgpu::MemoryHints::Performance,
            },
            None,
        ))
        .map_err(|e| format!("request_device failed: {e}"))?;

        Ok(Self {
            instance,
            adapter,
            device,
            queue,
            surface: None,
            surface_config: None,
            backend_name,
            adapter_name,
            stage_cache: Mutex::new(None),
        })
    }

    /// Bind a WinUI 3 `ISwapChainPanelNative` raw COM pointer to a `wgpu::Surface`.
    /// # Safety
    /// `panel_native_ptr` must be a valid `ISwapChainPanelNative` COM pointer that outlives the surface.
    pub unsafe fn attach_swap_chain_panel(
        &mut self,
        panel_native_ptr: *mut c_void,
        width: u32,
        height: u32,
    ) -> Result<(), String> {
        if panel_native_ptr.is_null() {
            return Err("ISwapChainPanelNative pointer is null".to_string());
        }
        let target = wgpu::SurfaceTargetUnsafe::SwapChainPanel(panel_native_ptr);
        let surface = unsafe { self.instance.create_surface_unsafe(target) }
            .map_err(|e| format!("create_surface_unsafe(SwapChainPanel) failed: {e}"))?;

        let caps = surface.get_capabilities(&self.adapter);
        let format = caps
            .formats
            .iter()
            .copied()
            .find(|f| *f == wgpu::TextureFormat::Bgra8Unorm)
            .or_else(|| caps.formats.first().copied())
            .unwrap_or(wgpu::TextureFormat::Bgra8Unorm);

        let alpha_mode = caps
            .alpha_modes
            .iter()
            .copied()
            .find(|a| *a == wgpu::CompositeAlphaMode::PreMultiplied)
            .or_else(|| caps.alpha_modes.first().copied())
            .unwrap_or(wgpu::CompositeAlphaMode::Auto);

        let safe_w = width.max(1);
        let safe_h = height.max(1);
        let config = wgpu::SurfaceConfiguration {
            usage: wgpu::TextureUsages::RENDER_ATTACHMENT,
            format,
            width: safe_w,
            height: safe_h,
            present_mode: wgpu::PresentMode::AutoVsync,
            desired_maximum_frame_latency: 2,
            alpha_mode,
            view_formats: vec![],
        };
        surface.configure(&self.device, &config);
        self.surface = Some(surface);
        self.surface_config = Some(config);
        Ok(())
    }

    pub fn resize_surface(&mut self, width: u32, height: u32) {
        if width == 0 || height == 0 {
            return;
        }
        if let (Some(surface), Some(cfg)) = (&self.surface, &mut self.surface_config) {
            if cfg.width != width || cfg.height != height {
                cfg.width = width;
                cfg.height = height;
                surface.configure(&self.device, cfg);
            }
        }
    }

    /// Create an offscreen RGBA8/BGRA8 render target texture for headless testing or 4K export.
    pub fn create_offscreen_texture(&self, width: u32, height: u32, format: wgpu::TextureFormat) -> wgpu::Texture {
        self.device.create_texture(&wgpu::TextureDescriptor {
            label: Some("spinora-offscreen-color"),
            size: wgpu::Extent3d {
                width: width.max(1),
                height: height.max(1),
                depth_or_array_layers: 1,
            },
            mip_level_count: 1,
            sample_count: 1,
            dimension: wgpu::TextureDimension::D2,
            format,
            usage: wgpu::TextureUsages::RENDER_ATTACHMENT | wgpu::TextureUsages::COPY_SRC,
            view_formats: &[],
        })
    }

    /// Zero-allocation persistent offscreen render + readback directly into caller's BGRA8 slice.
    /// Eliminates per-frame 4MB texture/staging-buffer allocation churn that spikes Windows GPU DPC latency.
    pub fn render_and_readback_persistent<F>(&self, width: u32, height: u32, out_bgra: &mut [u8], render_fn: F) -> bool
    where
        F: FnOnce(&wgpu::TextureView),
    {
        let byte_len = (width as usize) * (height as usize) * 4;
        if width == 0 || height == 0 || out_bgra.len() < byte_len {
            return false;
        }
        let Ok(mut guard) = self.stage_cache.lock() else {
            return false;
        };
        let need_alloc = guard
            .as_ref()
            .map_or(true, |c| c.width != width || c.height != height);
        if need_alloc {
            let unpadded_row = width * 4;
            let align = wgpu::COPY_BYTES_PER_ROW_ALIGNMENT;
            let padded_row = unpadded_row.div_ceil(align) * align;
            let texture = self.create_offscreen_texture(width, height, wgpu::TextureFormat::Bgra8Unorm);
            let view = texture.create_view(&Default::default());
            let staging = self.device.create_buffer(&wgpu::BufferDescriptor {
                label: Some("spinora-persistent-readback-staging"),
                size: (padded_row * height) as u64,
                usage: wgpu::BufferUsages::COPY_DST | wgpu::BufferUsages::MAP_READ,
                mapped_at_creation: false,
            });
            *guard = Some(PersistentStageTarget {
                width,
                height,
                padded_row,
                texture,
                view,
                staging,
            });
        }
        let Some(cache) = guard.as_ref() else {
            return false;
        };

        render_fn(&cache.view);

        let mut encoder = self.device.create_command_encoder(&wgpu::CommandEncoderDescriptor {
            label: Some("spinora-persistent-readback-encoder"),
        });
        encoder.copy_texture_to_buffer(
            wgpu::TexelCopyTextureInfo {
                texture: &cache.texture,
                mip_level: 0,
                origin: wgpu::Origin3d::ZERO,
                aspect: wgpu::TextureAspect::All,
            },
            wgpu::TexelCopyBufferInfo {
                buffer: &cache.staging,
                layout: wgpu::TexelCopyBufferLayout {
                    offset: 0,
                    bytes_per_row: Some(cache.padded_row),
                    rows_per_image: Some(height),
                },
            },
            wgpu::Extent3d {
                width,
                height,
                depth_or_array_layers: 1,
            },
        );
        self.queue.submit(Some(encoder.finish()));

        let slice = cache.staging.slice(..);
        let (tx, rx) = std::sync::mpsc::channel();
        slice.map_async(wgpu::MapMode::Read, move |res| {
            let _ = tx.send(res);
        });
        self.device.poll(wgpu::Maintain::Wait);
        if rx.recv().ok().and_then(|r| r.ok()).is_none() {
            return false;
        }

        let unpadded_row = (width * 4) as usize;
        let padded_row = cache.padded_row as usize;
        let data = slice.get_mapped_range();
        if unpadded_row == padded_row {
            out_bgra[..byte_len].copy_from_slice(&data[..byte_len]);
        } else {
            for row in 0..height as usize {
                let src_start = row * padded_row;
                let dst_start = row * unpadded_row;
                out_bgra[dst_start..dst_start + unpadded_row]
                    .copy_from_slice(&data[src_start..src_start + unpadded_row]);
            }
        }
        drop(data);
        cache.staging.unmap();
        true
    }

    /// Read back an offscreen texture into CPU memory (4 bytes per pixel).
    pub fn readback_texture(&self, texture: &wgpu::Texture, width: u32, height: u32) -> Vec<u8> {
        let bytes_per_pixel = 4u32;
        let unpadded_row = width * bytes_per_pixel;
        let align = wgpu::COPY_BYTES_PER_ROW_ALIGNMENT;
        let padded_row = unpadded_row.div_ceil(align) * align;

        let staging = self.device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("spinora-readback-staging"),
            size: (padded_row * height) as u64,
            usage: wgpu::BufferUsages::COPY_DST | wgpu::BufferUsages::MAP_READ,
            mapped_at_creation: false,
        });

        let mut encoder = self.device.create_command_encoder(&wgpu::CommandEncoderDescriptor {
            label: Some("spinora-readback-encoder"),
        });
        encoder.copy_texture_to_buffer(
            wgpu::TexelCopyTextureInfo {
                texture,
                mip_level: 0,
                origin: wgpu::Origin3d::ZERO,
                aspect: wgpu::TextureAspect::All,
            },
            wgpu::TexelCopyBufferInfo {
                buffer: &staging,
                layout: wgpu::TexelCopyBufferLayout {
                    offset: 0,
                    bytes_per_row: Some(padded_row),
                    rows_per_image: Some(height),
                },
            },
            wgpu::Extent3d {
                width,
                height,
                depth_or_array_layers: 1,
            },
        );
        self.queue.submit(Some(encoder.finish()));

        let slice = staging.slice(..);
        let (tx, rx) = std::sync::mpsc::channel();
        slice.map_async(wgpu::MapMode::Read, move |res| {
            let _ = tx.send(res);
        });
        self.device.poll(wgpu::Maintain::Wait);
        let _ = rx.recv();

        let data = slice.get_mapped_range();
        let mut out = Vec::with_capacity((unpadded_row * height) as usize);
        for row in 0..height as usize {
            let start = row * padded_row as usize;
            out.extend_from_slice(&data[start..start + unpadded_row as usize]);
        }
        drop(data);
        staging.unmap();
        out
    }
}

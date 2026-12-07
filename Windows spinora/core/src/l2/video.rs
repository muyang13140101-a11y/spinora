use super::gpu::GpuContext;
use std::io::Read;
use std::os::windows::process::CommandExt;
use std::path::PathBuf;
use std::process::{Child, Command, Stdio};
use std::sync::{
    Arc, Mutex,
    atomic::{AtomicBool, Ordering},
};
use std::thread::{self, JoinHandle};
use windows::Win32::Media::MediaFoundation::{
    MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS, MF_VERSION, MFCreateAttributes,
    MFCreateSourceReaderFromURL, MFShutdown, MFStartup, MFSTARTUP_NOSOCKET,
};
use windows::Win32::System::Com::{COINIT_MULTITHREADED, CoInitializeEx};
use windows::core::HSTRING;

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum VideoBackendKind {
    /// 4B: FFmpeg demux/decode with Windows D3D11VA hardware-acceleration assist
    FfmpegD3d11va,
    /// 4B fallback: FFmpeg software decode when GPU driver rejects D3D11VA
    FfmpegSoftware,
    /// 4A assist: Native Windows Media Foundation IMFSourceReader with hardware transforms
    MediaFoundationHw,
    Stopped,
}

/// GPU texture target receiving decoded RGBA8 video frames for Dynamic Cover shaders.
pub struct GpuVideoTexture {
    pub texture: wgpu::Texture,
    pub view: wgpu::TextureView,
    pub width: u32,
    pub height: u32,
}

impl GpuVideoTexture {
    pub fn new(gpu: &GpuContext, width: u32, height: u32) -> Self {
        let w = width.max(1);
        let h = height.max(1);
        let texture = gpu.device.create_texture(&wgpu::TextureDescriptor {
            label: Some("spinora-video-frame-tex"),
            size: wgpu::Extent3d {
                width: w,
                height: h,
                depth_or_array_layers: 1,
            },
            mip_level_count: 1,
            sample_count: 1,
            dimension: wgpu::TextureDimension::D2,
            format: wgpu::TextureFormat::Rgba8UnormSrgb,
            usage: wgpu::TextureUsages::TEXTURE_BINDING | wgpu::TextureUsages::COPY_DST,
            view_formats: &[],
        });
        let view = texture.create_view(&Default::default());
        Self { texture, view, width: w, height: h }
    }

    pub fn upload_rgba8(&self, gpu: &GpuContext, rgba: &[u8]) -> Result<(), String> {
        let expected = (self.width * self.height * 4) as usize;
        if rgba.len() != expected {
            return Err(format!("RGBA frame size mismatch: got {}, expected {expected}", rgba.len()));
        }
        gpu.queue.write_texture(
            wgpu::TexelCopyTextureInfo {
                texture: &self.texture,
                mip_level: 0,
                origin: wgpu::Origin3d::ZERO,
                aspect: wgpu::TextureAspect::All,
            },
            rgba,
            wgpu::TexelCopyBufferLayout {
                offset: 0,
                bytes_per_row: Some(self.width * 4),
                rows_per_image: Some(self.height),
            },
            wgpu::Extent3d {
                width: self.width,
                height: self.height,
                depth_or_array_layers: 1,
            },
        );
        Ok(())
    }
}

/// Probe whether Windows Media Foundation hardware source reader can initialize cleanly on this machine.
pub fn probe_media_foundation_hw(sample_url: Option<&str>) -> Result<bool, String> {
    unsafe {
        let _ = CoInitializeEx(None, COINIT_MULTITHREADED);
        MFStartup(MF_VERSION, MFSTARTUP_NOSOCKET)
            .map_err(|e| format!("MFStartup failed: {e}"))?;

        let mut attrs = None;
        MFCreateAttributes(&mut attrs, 1).map_err(|e| format!("MFCreateAttributes failed: {e}"))?;
        if let Some(ref a) = attrs {
            let _ = a.SetUINT32(&MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS, 1);
        }

        let opened = if let Some(url) = sample_url {
            let hurl = HSTRING::from(url);
            MFCreateSourceReaderFromURL(&hurl, attrs.as_ref()).is_ok()
        } else {
            true
        };

        let _ = MFShutdown();
        Ok(opened)
    }
}

/// Locate FFmpeg binary next to executable, in `%APPDATA%\SpinoraNative\bin\`, or on `PATH`.
pub fn find_ffmpeg_binary() -> Option<PathBuf> {
    if let Ok(exe) = std::env::current_exe() {
        if let Some(dir) = exe.parent() {
            let local = dir.join("ffmpeg.exe");
            if local.is_file() {
                return Some(local);
            }
        }
    }
    if let Some(cfg) = dirs_next::config_dir() {
        let app_bin = cfg.join("SpinoraNative").join("bin").join("ffmpeg.exe");
        if app_bin.is_file() {
            return Some(app_bin);
        }
    }
    if let Ok(path_var) = std::env::var("PATH") {
        for dir in std::env::split_paths(&path_var) {
            let candidate = dir.join("ffmpeg.exe");
            if candidate.is_file() {
                return Some(candidate);
            }
        }
    }
    None
}

/// 4B+A Hybrid Video Stream Decoder:
/// FFmpeg leads demuxing/streaming (with `-hwaccel d3d11va` Windows hardware acceleration assist
/// and automatic software fallback), outputting paced RGBA8 frames into a lock-protected latest-frame slot.
pub struct HybridVideoDecoder {
    stop_flag: Arc<AtomicBool>,
    latest_frame: Arc<Mutex<Option<Vec<u8>>>>,
    backend: Arc<Mutex<VideoBackendKind>>,
    worker: Option<JoinHandle<()>>,
    pub width: u32,
    pub height: u32,
}

impl HybridVideoDecoder {
    pub fn start(url: &str, width: u32, height: u32) -> Result<Self, String> {
        let ffmpeg_path = find_ffmpeg_binary()
            .ok_or_else(|| "ffmpeg.exe not found (4B sidecar)".to_string())?;

        let stop_flag = Arc::new(AtomicBool::new(false));
        let latest_frame = Arc::new(Mutex::new(None));
        let backend = Arc::new(Mutex::new(VideoBackendKind::FfmpegD3d11va));

        let stop_c = stop_flag.clone();
        let frame_c = latest_frame.clone();
        let backend_c = backend.clone();
        let stream_url = url.to_string();
        let w = width.max(2);
        let h = height.max(2);

        let worker = thread::Builder::new()
            .name("spinora-l2-video".to_string())
            .spawn(move || {
                let frame_bytes = (w * h * 4) as usize;
                // Attempt 1: FFmpeg + Windows D3D11VA hardware decode assist
                if !Self::run_ffmpeg_loop(&ffmpeg_path, &stream_url, w, h, frame_bytes, true, &stop_c, &frame_c)
                    && !stop_c.load(Ordering::Relaxed)
                {
                    if let Ok(mut b) = backend_c.lock() {
                        *b = VideoBackendKind::FfmpegSoftware;
                    }
                    // Attempt 2: Automatic software fallback
                    let _ = Self::run_ffmpeg_loop(&ffmpeg_path, &stream_url, w, h, frame_bytes, false, &stop_c, &frame_c);
                }
            })
            .map_err(|e| format!("spawn video thread failed: {e}"))?;

        Ok(Self {
            stop_flag,
            latest_frame,
            backend,
            worker: Some(worker),
            width: w,
            height: h,
        })
    }

    fn spawn_ffmpeg(ffmpeg_path: &PathBuf, url: &str, w: u32, h: u32, use_d3d11va: bool) -> std::io::Result<Child> {
        let mut cmd = Command::new(ffmpeg_path);
        cmd.creation_flags(0x08000000); // CREATE_NO_WINDOW
        cmd.args(["-loglevel", "error", "-stream_loop", "-1"]);
        if use_d3d11va {
            cmd.args(["-hwaccel", "d3d11va"]);
        }
        cmd.args([
            "-i", url,
            "-vf", &format!("scale={w}:{h},format=rgba"),
            "-f", "rawvideo",
            "-pix_fmt", "rgba",
            "pipe:1",
        ])
        .stdout(Stdio::piped())
        .stderr(Stdio::null());
        cmd.spawn()
    }

    fn run_ffmpeg_loop(
        ffmpeg_path: &PathBuf,
        url: &str,
        w: u32,
        h: u32,
        frame_bytes: usize,
        use_d3d11va: bool,
        stop_flag: &AtomicBool,
        latest_frame: &Mutex<Option<Vec<u8>>>,
    ) -> bool {
        let Ok(mut child) = Self::spawn_ffmpeg(ffmpeg_path, url, w, h, use_d3d11va) else {
            return false;
        };
        let Some(mut stdout) = child.stdout.take() else {
            let _ = child.kill();
            return false;
        };

        let mut produced_any = false;
        let mut buf = vec![0u8; frame_bytes];
        while !stop_flag.load(Ordering::Relaxed) {
            match stdout.read_exact(&mut buf) {
                Ok(()) => {
                    produced_any = true;
                    if let Ok(mut slot) = latest_frame.lock() {
                        *slot = Some(buf.clone());
                    }
                }
                Err(_) => break,
            }
        }
        let _ = child.kill();
        let _ = child.wait();
        produced_any
    }

    pub fn take_latest_frame(&self) -> Option<Vec<u8>> {
        self.latest_frame.lock().ok().and_then(|mut g| g.take())
    }

    pub fn active_backend(&self) -> VideoBackendKind {
        self.backend.lock().map(|b| *b).unwrap_or(VideoBackendKind::Stopped)
    }

    pub fn stop(&mut self) {
        self.stop_flag.store(true, Ordering::Relaxed);
        if let Some(handle) = self.worker.take() {
            let _ = handle.join();
        }
        if let Ok(mut b) = self.backend.lock() {
            *b = VideoBackendKind::Stopped;
        }
    }
}

impl Drop for HybridVideoDecoder {
    fn drop(&mut self) {
        self.stop();
    }
}

pub mod l0;
pub mod l1;
pub mod l2;
pub mod l3;
pub mod l6;

#[cfg(test)]
mod l0_tests {
    use super::l0::bus::{AsyncBus, BusCommand};
    use super::l0::config::{AppConfig, ConfigStore};
    use super::l0::instance::SingleInstanceGuard;
    use super::l0::logger::RotatingLogger;
    use super::l0::paths::AppPaths;
    use std::ffi::{CStr, CString};
    use std::sync::Arc;
    use std::time::{Duration, SystemTime, UNIX_EPOCH};

    fn temp_test_dir(name: &str) -> std::path::PathBuf {
        let nanos = SystemTime::now()
            .duration_since(UNIX_EPOCH)
            .unwrap()
            .as_nanos();
        std::env::temp_dir().join(format!("spinora_l0_{name}_{nanos}"))
    }

    #[test]
    fn single_instance_mutex_blocks_duplicate() {
        let mutex_name = format!(
            "Local\\SpinoraTest_{}",
            SystemTime::now().duration_since(UNIX_EPOCH).unwrap().as_nanos()
        );
        let first = SingleInstanceGuard::acquire(&mutex_name);
        assert!(first.is_ok());
        let second = SingleInstanceGuard::acquire(&mutex_name);
        assert!(second.is_err());
        drop(first);
        let third = SingleInstanceGuard::acquire(&mutex_name);
        assert!(third.is_ok());
    }

    #[test]
    fn logger_and_atomic_config_roundtrip() {
        let dir = temp_test_dir("cfg_log");
        let paths = AppPaths::resolve(Some(dir.clone())).unwrap();
        paths.ensure_dirs().unwrap();

        let logger = RotatingLogger::new(paths.log_dir.clone(), 4096);
        logger.info("TEST", "hello l0");
        let log_content = std::fs::read_to_string(logger.log_path()).unwrap();
        assert!(log_content.contains("hello l0"));

        let store = ConfigStore::new(paths.config_file.clone());
        let mut cfg = store.load().unwrap();
        assert_eq!(cfg.auto_hide_hud_secs, 6);
        cfg.carrier_mode = "vinyl".to_string();
        store.save(&cfg).unwrap();

        let reloaded = store.load().unwrap();
        assert_eq!(reloaded, cfg);

        let _ = std::fs::remove_dir_all(&dir);
    }

    #[test]
    fn async_bus_processes_commands_non_blocking() {
        let dir = temp_test_dir("bus");
        let logger = Arc::new(RotatingLogger::new(dir.join("logs"), 4096));
        let bus = AsyncBus::start(logger);
        assert!(bus.dispatch(BusCommand::Ping("l0-ok".to_string())));
        std::thread::sleep(Duration::from_millis(30));
        let snap = bus.snapshot();
        assert!(snap.ready);
        assert_eq!(snap.seq, 1);
        assert_eq!(snap.last_command, "l0-ok");
        bus.dispatch(BusCommand::Shutdown);
        let _ = std::fs::remove_dir_all(&dir);
    }

    #[test]
    fn ffi_version_and_init_roundtrip() {
        let ver_ptr = super::l0::ffi::spinora_l0_get_version();
        let ver = unsafe { CStr::from_ptr(ver_ptr) }.to_str().unwrap().to_string();
        super::l0::ffi::spinora_l0_free_string(ver_ptr);
        assert_eq!(ver, env!("CARGO_PKG_VERSION"));

        let dir = temp_test_dir("ffi");
        let c_dir = CString::new(dir.to_str().unwrap()).unwrap();
        let rc = super::l0::ffi::spinora_l0_init(c_dir.as_ptr());
        assert!(rc == 0 || rc == 1, "unexpected init rc={rc}");

        if rc == 0 {
            let cfg_ptr = super::l0::ffi::spinora_l0_load_config_json();
            let cfg_str = unsafe { CStr::from_ptr(cfg_ptr) }.to_str().unwrap().to_string();
            super::l0::ffi::spinora_l0_free_string(cfg_ptr);
            let parsed: AppConfig = serde_json::from_str(&cfg_str).unwrap();
            assert_eq!(parsed.carrier_mode, "cd");
        }

        let _ = std::fs::remove_dir_all(&dir);
    }
}

#[cfg(test)]
mod l1_tests {
    use super::l1::lyrics::parse_lrc;
    use super::l1::smtc::{classify_app, list_sessions};
    use super::l1::t2s::to_simplified_chinese;
    use super::l1::webdav::webdav_request;
    use std::ffi::{CStr, CString};

    #[test]
    fn t2s_converts_traditional_and_preserves_latin_japanese() {
        let input = "這是一首關於音樂與夢想的歌 Hello カラオケ";
        let output = to_simplified_chinese(input);
        assert_eq!(output, "这是一首关于音乐与梦想的歌 Hello カラオケ");
    }

    #[test]
    fn lrc_parser_sorts_and_expands_multi_timestamps() {
        let raw = "[01:02.50][00:10.5]Line A\n[00:05.123]Line First\n[ti:Ignore]\n";
        let lines = parse_lrc(raw);
        assert_eq!(lines.len(), 3);
        assert_eq!(lines[0].time_ms, 5123);
        assert_eq!(lines[0].text, "Line First");
        assert_eq!(lines[1].time_ms, 10500);
        assert_eq!(lines[1].text, "Line A");
        assert_eq!(lines[2].time_ms, 62500);
        assert_eq!(lines[2].text, "Line A");
    }

    #[test]
    fn smtc_app_classification_and_session_enumeration_work() {
        assert_eq!(classify_app("Spotify.exe").0, "spotify");
        assert_eq!(classify_app("cloudmusic.exe").0, "netease");
        assert_eq!(classify_app("AppleInc.AppleMusicWin_abc!App").0, "applemusic");
        let sessions = list_sessions();
        assert!(sessions.is_array());
    }

    #[test]
    fn webdav_rejects_non_http_schemes() {
        let err = webdav_request("GET", "ftp://example.com/file", "", "", None).unwrap_err();
        assert!(err.contains("HTTP"));
    }

    #[test]
    fn l1_ffi_t2s_and_smtc_roundtrip() {
        let input = CString::new("繁體測試").unwrap();
        let out_ptr = super::l1::spinora_l1_to_simplified_chinese(input.as_ptr());
        let out = unsafe { CStr::from_ptr(out_ptr) }.to_str().unwrap().to_string();
        super::l0::ffi::spinora_l0_free_string(out_ptr);
        assert_eq!(out, "繁体测试");

        let sessions_ptr = super::l1::spinora_l1_smtc_list_sessions_json();
        let sessions_str = unsafe { CStr::from_ptr(sessions_ptr) }.to_str().unwrap().to_string();
        super::l0::ffi::spinora_l0_free_string(sessions_ptr);
        assert!(sessions_str.starts_with('['));
    }
}

#[cfg(test)]
mod l2_tests {
    use super::l2::gpu::GpuContext;
    use super::l2::pbr_stage::PbrTestStage;
    use super::l2::scheduler::{FrameScheduler, PowerMode};
    use super::l2::video::{GpuVideoTexture, probe_media_foundation_hw};

    #[test]
    fn dx12_gpu_init_and_offscreen_pbr_cube_render() {
        let gpu = GpuContext::new_dx12().expect("DX12 GPU context should initialize");
        assert_eq!(gpu.backend_name, "Dx12");

        let w = 256u32;
        let h = 256u32;
        let fmt = wgpu::TextureFormat::Bgra8UnormSrgb;
        let tex = gpu.create_offscreen_texture(w, h, fmt);
        let view = tex.create_view(&Default::default());
        let mut stage = PbrTestStage::new(&gpu, fmt, w, h);
        stage.render_to_view(&gpu, &view, w, h, 0.016);

        let pixels = gpu.readback_texture(&tex, w, h);
        assert_eq!(pixels.len(), (w * h * 4) as usize);
        let non_empty_pixels = pixels.chunks_exact(4).filter(|px| px[3] > 0).count();
        assert!(non_empty_pixels > 500, "Expected lit PBR cube pixels, got {non_empty_pixels}");
    }

    #[test]
    fn idle_power_saver_drops_to_zero_fps() {
        let mut sched = FrameScheduler::new();
        sched.set_state(true, false, 0);
        assert_eq!(sched.current_mode(), PowerMode::Active);
        assert!(sched.should_render());

        sched.set_state(true, true, 0);
        assert_eq!(sched.current_mode(), PowerMode::Suspended);
        assert!(!sched.should_render());

        sched.set_state(false, false, 1);
        assert_eq!(sched.current_mode(), PowerMode::Active);
        assert!(sched.should_render());

        let (rendered, skipped) = sched.stats();
        assert_eq!(rendered, 2);
        assert_eq!(skipped, 1);
    }

    #[test]
    fn video_texture_upload_and_mf_hw_probe() {
        let gpu = GpuContext::new_dx12().expect("DX12 GPU context should initialize");
        let vtex = GpuVideoTexture::new(&gpu, 64, 64);
        let dummy_frame = vec![128u8; 64 * 64 * 4];
        vtex.upload_rgba8(&gpu, &dummy_frame).unwrap();

        let mf_ok = probe_media_foundation_hw(None).expect("MF HW probe should not error");
        assert!(mf_ok);
    }

    #[test]
    fn atrium_glass_d3d11_shader_compile_and_offscreen_render() {
        let mut eng = super::l2::atrium_glass::AtriumGlassEngine::new()
            .expect("Atrium D3D11 + HLSL engine should compile all shaders and init");
        let (pixels, center_opaque) = eng
            .render_offscreen_test(320, 140)
            .expect("Atrium offscreen glass render should succeed");
        assert_eq!(pixels.len(), 320 * 140 * 4);
        assert!(center_opaque, "Center of Atrium Liquid Glass card should have full coverage");
        let corner_outside_alpha = pixels[3]; // (0,0) in outer shadow inset corner -> transparent/faded
        assert!(corner_outside_alpha < 32, "Outer corner outside G3 + shadow should be transparent, got {corner_outside_alpha}");
    }
}

#[cfg(test)]
mod l3_tests {
    use super::l2::gpu::GpuContext;
    use super::l3::palette::extract_palette_from_rgba;
    use super::l3::scene::{CarrierMode, L3Scene};
    use super::l3::spring::DampedSpring;

    #[test]
    fn palette_extracts_distinct_vinyl_plinth_and_hex() {
        let mut rgba = vec![0u8; 32 * 32 * 4];
        for y in 0..32u32 {
            for x in 0..32u32 {
                let idx = ((y * 32 + x) * 4) as usize;
                rgba[idx] = (60 + x * 5) as u8;
                rgba[idx + 1] = (40 + y * 4) as u8;
                rgba[idx + 2] = 200;
                rgba[idx + 3] = 255;
            }
        }
        let pal = extract_palette_from_rgba(&rgba, 32, 32);
        assert!(pal.primary_hex.starts_with('#') && pal.primary_hex.len() == 7);
        assert!(pal.vinyl_plinth_hex.starts_with('#') && pal.vinyl_plinth_hex.len() == 7);
        assert_ne!(pal.primary_hex, pal.vinyl_plinth_hex);
    }

    #[test]
    fn damped_spring_converges_smoothly() {
        let mut s = DampedSpring::new(0.0, 220.0, 24.0);
        s.target = 1.0;
        for _ in 0..180 {
            s.step(1.0 / 60.0);
        }
        assert!((s.value - 1.0).abs() < 0.01);
    }

    #[test]
    fn l3_all_five_modes_render_offscreen_on_dx12() {
        let gpu = GpuContext::new_dx12().expect("DX12 GPU context should initialize");
        let w = 256u32;
        let h = 256u32;
        let fmt = wgpu::TextureFormat::Bgra8UnormSrgb;
        let tex = gpu.create_offscreen_texture(w, h, fmt);
        let view = tex.create_view(&Default::default());

        let mut scene = L3Scene::new(&gpu, fmt, w, h);
        let mut art = vec![0u8; 64 * 64 * 4];
        for px in art.chunks_exact_mut(4) {
            px[0] = 210;
            px[1] = 110;
            px[2] = 230;
            px[3] = 255;
        }
        scene.set_artwork_rgba(&gpu, &art, 64, 64);
        scene.is_playing = true;
        scene.lid_open.value = 0.6;

        for mode in [
            CarrierMode::Cd,
            CarrierMode::Vinyl,
            CarrierMode::Phonograph,
            CarrierMode::Cassette,
            CarrierMode::DynamicCover,
        ] {
            scene.mode = mode;
            scene.render(&gpu, &view, w, h, 0.016);
            let pixels = gpu.readback_texture(&tex, w, h);
            let non_empty = pixels.chunks_exact(4).filter(|p| p[3] > 0).count();
            assert!(non_empty > 1000, "Mode {mode:?} rendered too few pixels: {non_empty}");
        }
    }
}

#[cfg(test)]
mod l6_tests {
    use super::l2::gpu::GpuContext;
    use super::l3::scene::{CarrierMode, L3Scene};
    use super::l6::exporter::export_scene_png;
    use super::l6::gifts::{EchoPayload, lookup_gift, send_echo};
    use std::time::{SystemTime, UNIX_EPOCH};

    #[test]
    fn gift_validation_rejects_empty_inputs() {
        assert!(lookup_gift("   ").is_err());
        let err = send_echo(&EchoPayload {
            gift_id: "1".to_string(),
            message: "  ".to_string(),
            reply_email: String::new(),
        })
        .unwrap_err();
        assert!(err.contains("不能为空"));
    }

    #[test]
    fn offscreen_png_exporter_writes_valid_png_on_dx12() {
        let gpu = GpuContext::new_dx12().expect("DX12 GPU context should initialize");
        let mut scene = L3Scene::new(&gpu, wgpu::TextureFormat::Bgra8UnormSrgb, 512, 288);
        scene.mode = CarrierMode::DynamicCover;

        let nanos = SystemTime::now().duration_since(UNIX_EPOCH).unwrap().as_nanos();
        let out_path = std::env::temp_dir().join(format!("spinora_l6_export_{nanos}.png"));
        export_scene_png(&gpu, &mut scene, 512, 288, &out_path).unwrap();

        let bytes = std::fs::read(&out_path).unwrap();
        assert!(bytes.starts_with(&[0x89, b'P', b'N', b'G']));
        assert!(bytes.len() > 1024);
        let _ = std::fs::remove_file(&out_path);
    }
}

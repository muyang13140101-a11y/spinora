use serde::{Deserialize, Serialize};
use std::fs;
use std::path::PathBuf;
use std::sync::Mutex;

#[derive(Debug, Clone, Serialize, Deserialize, PartialEq)]
#[serde(default)]
pub struct AppConfig {
    pub carrier_mode: String,
    pub language: String,
    pub auto_hide_hud_secs: u32,
    pub dynamic_cover_mode: String,
    pub motion_cover_source: String,
    pub motion_cover_expand_tall: bool,
    pub cover_cache_dir: String,
    pub island_enabled: bool,
    pub island_glass_mode: String,
    pub convert_t2s: bool,
    pub lyric_font: String,
    pub lyric_font_latin: String,
    pub lyric_color: String,
    pub lyric_scroll_anim: String,
    pub lyric_active_anim: String,
    pub lyric_show_translation: bool,
    pub lyric_show_pronunciation: bool,
    pub lyric_pron_english: bool,
    pub lyric_pron_mandarin: bool,
    pub lyric_pron_cantonese: bool,
    pub lyric_auto_machine_translate: bool,
    pub webdav_url: String,

    // Atrium Liquid Glass Material Settings (1:1 with atrium-desktop BarSettings)
    pub glass_preset: String,
    pub glass_transparency: f64,
    pub glass_blur: f64,
    pub glass_refraction: f64,
    pub glass_edge: f64,
    pub glass_dispersion: f64,
    pub glass_highlight: f64,
    pub glass_shadow: f64,
    pub glass_tint: String,
    pub glass_tint_strength: f64,
    pub glass_follow_cover_tint: bool,
    pub glass_text_color: String,

    // Independent Desktop Dynamic Island Liquid Glass Settings
    pub island_glass_preset: String,
    pub island_glass_transparency: f64,
    pub island_glass_blur: f64,
    pub island_glass_refraction: f64,
    pub island_glass_edge: f64,
    pub island_glass_dispersion: f64,
    pub island_glass_highlight: f64,
    pub island_glass_shadow: f64,
    pub island_glass_tint: String,
    pub island_glass_tint_strength: f64,
    pub island_glass_follow_cover_tint: bool,
    pub island_glass_text_color: String,

    // Independent PlayerCard Liquid Glass Settings
    pub card_glass_preset: String,
    pub card_glass_transparency: f64,
    pub card_glass_blur: f64,
    pub card_glass_refraction: f64,
    pub card_glass_edge: f64,
    pub card_glass_dispersion: f64,
    pub card_glass_highlight: f64,
    pub card_glass_shadow: f64,
    pub card_glass_tint: String,
    pub card_glass_tint_strength: f64,
    pub card_glass_follow_cover_tint: bool,
    pub card_glass_text_color: String,

    // Playback Progress Slider Custom Thumb Settings
    pub slider_thumb_style: String,
    pub slider_thumb_custom_path: String,
}

impl Default for AppConfig {
    fn default() -> Self {
        Self {
            carrier_mode: "cd".to_string(),
            language: "zh-CN".to_string(),
            auto_hide_hud_secs: 6,
            dynamic_cover_mode: "auto_official_first".to_string(),
            motion_cover_source: "auto".to_string(),
            motion_cover_expand_tall: false,
            cover_cache_dir: String::new(),
            island_enabled: true,
            island_glass_mode: "dxgi_refract".to_string(),
            convert_t2s: true,
            lyric_font: "Microsoft YaHei UI".to_string(),
            lyric_font_latin: "Segoe UI Variable Display".to_string(),
            lyric_color: "auto".to_string(),
            lyric_scroll_anim: "spring".to_string(),
            lyric_active_anim: "pop".to_string(),
            lyric_show_translation: true,
            lyric_show_pronunciation: true,
            lyric_pron_english: false,
            lyric_pron_mandarin: false,
            lyric_pron_cantonese: false,
            lyric_auto_machine_translate: true,
            webdav_url: String::new(),
            glass_preset: "liquid".to_string(),
            glass_transparency: 0.95,
            glass_blur: 0.50,
            glass_refraction: 30.0,
            glass_edge: 24.0,
            glass_dispersion: 0.30,
            glass_highlight: 0.80,
            glass_shadow: 0.30,
            glass_tint: "#FFFFFF".to_string(),
            glass_tint_strength: 0.22,
            glass_follow_cover_tint: false,
            glass_text_color: "auto".to_string(),
            island_glass_preset: "liquid".to_string(),
            island_glass_transparency: 0.95,
            island_glass_blur: 0.50,
            island_glass_refraction: 30.0,
            island_glass_edge: 24.0,
            island_glass_dispersion: 0.30,
            island_glass_highlight: 0.80,
            island_glass_shadow: 0.30,
            island_glass_tint: "#FFFFFF".to_string(),
            island_glass_tint_strength: 0.22,
            island_glass_follow_cover_tint: false,
            island_glass_text_color: "auto".to_string(),
            card_glass_preset: "liquid".to_string(),
            card_glass_transparency: 0.94,
            card_glass_blur: 0.46,
            card_glass_refraction: 32.0,
            card_glass_edge: 26.0,
            card_glass_dispersion: 0.32,
            card_glass_highlight: 0.84,
            card_glass_shadow: 0.34,
            card_glass_tint: "#FFFFFF".to_string(),
            card_glass_tint_strength: 0.22,
            card_glass_follow_cover_tint: false,
            card_glass_text_color: "auto".to_string(),
            slider_thumb_style: "note_single".to_string(),
            slider_thumb_custom_path: String::new(),
        }
    }
}

pub struct ConfigStore {
    path: PathBuf,
    lock: Mutex<()>,
}

impl ConfigStore {
    pub fn new(path: PathBuf) -> Self {
        Self {
            path,
            lock: Mutex::new(()),
        }
    }

    pub fn load(&self) -> Result<AppConfig, String> {
        let _guard = self.lock.lock().map_err(|_| "Config lock poisoned".to_string())?;
        if !self.path.exists() {
            return Ok(AppConfig::default());
        }
        let raw = fs::read_to_string(&self.path).map_err(|e| format!("read config: {e}"))?;
        serde_json::from_str::<AppConfig>(&raw).map_err(|e| format!("parse config: {e}"))
    }

    pub fn save(&self, cfg: &AppConfig) -> Result<(), String> {
        let _guard = self.lock.lock().map_err(|_| "Config lock poisoned".to_string())?;
        if let Some(parent) = self.path.parent() {
            fs::create_dir_all(parent).map_err(|e| format!("create config dir: {e}"))?;
        }
        let json = serde_json::to_string_pretty(cfg).map_err(|e| format!("serialize config: {e}"))?;
        let tmp_path = self.path.with_extension("json.tmp");
        fs::write(&tmp_path, json).map_err(|e| format!("write temp config: {e}"))?;
        if self.path.exists() {
            let _ = fs::remove_file(&self.path);
        }
        fs::rename(&tmp_path, &self.path).map_err(|e| format!("rename config: {e}"))?;
        Ok(())
    }
}

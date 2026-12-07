use std::fs;
use std::path::PathBuf;

#[derive(Debug, Clone)]
pub struct AppPaths {
    pub root_dir: PathBuf,
    pub log_dir: PathBuf,
    pub cache_dir: PathBuf,
    pub config_file: PathBuf,
}

impl AppPaths {
    pub fn resolve(override_root: Option<PathBuf>) -> Result<Self, String> {
        let root_dir = match override_root {
            Some(dir) => dir,
            None => {
                let base = dirs_next::config_dir()
                    .ok_or_else(|| "Unable to resolve %APPDATA% directory".to_string())?;
                base.join("SpinoraNative")
            }
        };

        Ok(Self {
            log_dir: root_dir.join("logs"),
            cache_dir: root_dir.join("cache"),
            config_file: root_dir.join("config.json"),
            root_dir,
        })
    }

    pub fn ensure_dirs(&self) -> Result<(), String> {
        fs::create_dir_all(&self.root_dir).map_err(|e| format!("create root_dir: {e}"))?;
        fs::create_dir_all(&self.log_dir).map_err(|e| format!("create log_dir: {e}"))?;
        fs::create_dir_all(&self.cache_dir).map_err(|e| format!("create cache_dir: {e}"))?;
        Ok(())
    }
}

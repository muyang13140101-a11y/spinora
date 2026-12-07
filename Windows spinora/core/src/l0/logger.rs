use std::fs::{self, OpenOptions};
use std::io::Write;
use std::path::PathBuf;
use std::sync::Mutex;
use std::time::{SystemTime, UNIX_EPOCH};

pub struct RotatingLogger {
    log_dir: PathBuf,
    max_bytes: u64,
    lock: Mutex<()>,
}

impl RotatingLogger {
    pub fn new(log_dir: PathBuf, max_bytes: u64) -> Self {
        Self {
            log_dir,
            max_bytes,
            lock: Mutex::new(()),
        }
    }

    pub fn log_path(&self) -> PathBuf {
        self.log_dir.join("diagnostics.log")
    }

    pub fn info(&self, source: &str, message: &str) {
        self.write("INFO", source, message);
    }

    pub fn warn(&self, source: &str, message: &str) {
        self.write("WARN", source, message);
    }

    pub fn error(&self, source: &str, message: &str) {
        self.write("ERROR", source, message);
    }

    pub fn write(&self, level: &str, source: &str, message: &str) {
        let Ok(_guard) = self.lock.lock() else { return };
        let _ = fs::create_dir_all(&self.log_dir);
        let path = self.log_path();
        if let Ok(meta) = fs::metadata(&path) {
            if meta.len() >= self.max_bytes {
                let rotated = self.log_dir.join("diagnostics.log.1");
                let _ = fs::remove_file(&rotated);
                let _ = fs::rename(&path, rotated);
            }
        }
        let secs = SystemTime::now()
            .duration_since(UNIX_EPOCH)
            .map(|d| d.as_secs())
            .unwrap_or(0);
        if let Ok(mut file) = OpenOptions::new().create(true).append(true).open(&path) {
            let _ = writeln!(
                file,
                "[epoch:{}][v{}][{}][{}] {}",
                secs,
                env!("CARGO_PKG_VERSION"),
                level,
                source,
                message
            );
        }
    }
}

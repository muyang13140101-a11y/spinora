pub mod bus;
pub mod config;
pub mod ffi;
pub mod instance;
pub mod logger;
pub mod paths;

use std::sync::{Arc, OnceLock};

pub struct CoreRuntime {
    pub paths: paths::AppPaths,
    pub logger: Arc<logger::RotatingLogger>,
    pub config: Arc<config::ConfigStore>,
    pub bus: Arc<bus::AsyncBus>,
    _instance_guard: instance::SingleInstanceGuard,
}

static RUNTIME: OnceLock<Arc<CoreRuntime>> = OnceLock::new();

#[derive(Debug)]
pub enum InitError {
    AlreadyRunning,
    Io(String),
}

impl std::fmt::Display for InitError {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        match self {
            InitError::AlreadyRunning => write!(f, "Another Spinora Native instance is already running"),
            InitError::Io(msg) => write!(f, "L0 initialization I/O error: {msg}"),
        }
    }
}

impl std::error::Error for InitError {}

/// Initialize the L0 OS & runtime kernel. Safe to call once per process.
pub fn init_runtime(app_dir_override: Option<std::path::PathBuf>) -> Result<Arc<CoreRuntime>, InitError> {
    if let Some(rt) = RUNTIME.get() {
        return Ok(rt.clone());
    }

    let guard = instance::SingleInstanceGuard::acquire("Local\\SpinoraNative_v4_Mutex")
        .map_err(|_| InitError::AlreadyRunning)?;

    let app_paths = paths::AppPaths::resolve(app_dir_override)
        .map_err(InitError::Io)?;
    app_paths.ensure_dirs().map_err(InitError::Io)?;

    let logger = Arc::new(logger::RotatingLogger::new(app_paths.log_dir.clone(), 2 * 1024 * 1024));
    logger.info("L0", &format!("Spinora Core L0 initialized (v{})", env!("CARGO_PKG_VERSION")));

    let config = Arc::new(config::ConfigStore::new(app_paths.config_file.clone()));
    let bus = Arc::new(bus::AsyncBus::start(logger.clone()));

    let rt = Arc::new(CoreRuntime {
        paths: app_paths,
        logger,
        config,
        bus,
        _instance_guard: guard,
    });

    let _ = RUNTIME.set(rt.clone());
    Ok(rt)
}

pub fn get_runtime() -> Option<Arc<CoreRuntime>> {
    RUNTIME.get().cloned()
}

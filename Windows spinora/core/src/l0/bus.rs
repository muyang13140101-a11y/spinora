use super::logger::RotatingLogger;
use serde::Serialize;
use std::sync::mpsc::{self, SyncSender};
use std::sync::{Arc, RwLock};
use std::thread::{self, JoinHandle};

#[derive(Debug, Clone, Serialize)]
pub struct RuntimeSnapshot {
    pub seq: u64,
    pub last_command: String,
    pub ready: bool,
}

#[derive(Debug)]
pub enum BusCommand {
    Ping(String),
    Shutdown,
}

/// Non-blocking async command bus for background workers -> snapshot reads from UI/render threads.
pub struct AsyncBus {
    tx: SyncSender<BusCommand>,
    snapshot: Arc<RwLock<RuntimeSnapshot>>,
    _worker: Option<JoinHandle<()>>,
}

impl AsyncBus {
    pub fn start(logger: Arc<RotatingLogger>) -> Self {
        let (tx, rx) = mpsc::sync_channel::<BusCommand>(256);
        let snapshot = Arc::new(RwLock::new(RuntimeSnapshot {
            seq: 0,
            last_command: "init".to_string(),
            ready: true,
        }));
        let snap_clone = snapshot.clone();

        let worker = thread::Builder::new()
            .name("spinora-l0-bus".to_string())
            .spawn(move || {
                while let Ok(cmd) = rx.recv() {
                    match cmd {
                        BusCommand::Ping(tag) => {
                            if let Ok(mut s) = snap_clone.write() {
                                s.seq += 1;
                                s.last_command = tag;
                            }
                        }
                        BusCommand::Shutdown => {
                            logger.info("L0::Bus", "AsyncBus worker shutting down");
                            break;
                        }
                    }
                }
            })
            .ok();

        Self {
            tx,
            snapshot,
            _worker: worker,
        }
    }

    pub fn dispatch(&self, cmd: BusCommand) -> bool {
        self.tx.try_send(cmd).is_ok()
    }

    pub fn snapshot(&self) -> RuntimeSnapshot {
        self.snapshot
            .read()
            .map(|s| s.clone())
            .unwrap_or(RuntimeSnapshot {
                seq: 0,
                last_command: "unavailable".to_string(),
                ready: false,
            })
    }
}

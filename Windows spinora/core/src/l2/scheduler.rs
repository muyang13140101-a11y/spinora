use std::time::{Duration, Instant};

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum PowerMode {
    /// Window minimized or hidden to tray -> 0 FPS
    Suspended,
    /// Paused and no active spring/drag animation -> 0 FPS
    Idle,
    /// Playing audio/video or active spring/drag animation -> full VSync FPS
    Active,
}

/// Smart frame rate scheduler (Idle Power Saver) to keep GPU/CPU at ~0% when idle or minimized.
pub struct FrameScheduler {
    is_playing: bool,
    is_minimized: bool,
    active_animations: u32,
    last_interaction: Instant,
    cooldown: Duration,
    last_render: Option<Instant>,
    rendered_frames: u64,
    skipped_frames: u64,
}

impl FrameScheduler {
    pub fn new() -> Self {
        Self {
            is_playing: false,
            is_minimized: false,
            active_animations: 0,
            last_interaction: Instant::now(),
            cooldown: Duration::from_millis(450),
            last_render: None,
            rendered_frames: 0,
            skipped_frames: 0,
        }
    }

    pub fn set_state(&mut self, is_playing: bool, is_minimized: bool, active_animations: u32) {
        self.is_playing = is_playing;
        self.is_minimized = is_minimized;
        self.active_animations = active_animations;
    }

    pub fn notify_interaction(&mut self) {
        self.last_interaction = Instant::now();
    }

    pub fn current_mode(&self) -> PowerMode {
        if self.is_minimized {
            return PowerMode::Suspended;
        }
        if self.is_playing
            || self.active_animations > 0
            || self.last_interaction.elapsed() < self.cooldown
        {
            return PowerMode::Active;
        }
        PowerMode::Idle
    }

    /// Returns `true` if a GPU frame should be submitted right now.
    pub fn should_render(&mut self) -> bool {
        match self.current_mode() {
            PowerMode::Suspended | PowerMode::Idle => {
                self.skipped_frames += 1;
                false
            }
            PowerMode::Active => {
                self.last_render = Some(Instant::now());
                self.rendered_frames += 1;
                true
            }
        }
    }

    pub fn stats(&self) -> (u64, u64) {
        (self.rendered_frames, self.skipped_frames)
    }
}

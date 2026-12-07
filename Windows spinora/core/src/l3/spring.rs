/// Critically/under-damped spring physics integrator using clamped `dt`.
#[derive(Debug, Clone, Copy)]
pub struct DampedSpring {
    pub value: f32,
    pub target: f32,
    pub velocity: f32,
    pub stiffness: f32,
    pub damping: f32,
}

impl DampedSpring {
    pub fn new(initial: f32, stiffness: f32, damping: f32) -> Self {
        Self {
            value: initial,
            target: initial,
            velocity: 0.0,
            stiffness,
            damping,
        }
    }

    pub fn step(&mut self, dt_secs: f32) -> bool {
        let dt = dt_secs.clamp(0.0, 0.05);
        if dt <= 0.0 {
            return self.is_active();
        }
        let disp = self.value - self.target;
        let force = -self.stiffness * disp - self.damping * self.velocity;
        self.velocity += force * dt;
        self.value += self.velocity * dt;

        if disp.abs() < 0.0005 && self.velocity.abs() < 0.0005 {
            self.value = self.target;
            self.velocity = 0.0;
            false
        } else {
            true
        }
    }

    pub fn is_active(&self) -> bool {
        (self.value - self.target).abs() >= 0.0005 || self.velocity.abs() >= 0.0005
    }
}

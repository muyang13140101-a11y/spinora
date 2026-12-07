use super::cd_geometry::{CASE_DEPTH, CASE_GROUP_SCALE, CASE_HEIGHT, CASE_WIDTH, DISC_R3_OUTER, LID_HINGE_PIVOT};
use glam::{EulerRot, Mat4, Quat, Vec2, Vec3, Vec4};
use std::f32::consts::{PI, TAU};

#[derive(Clone, Debug)]
pub struct PartTween {
    pub target: TweenTarget,
    pub start_pos: Vec3,
    pub end_pos: Vec3,
    pub start_quat: Quat,
    pub end_quat: Quat,
    pub duration: f32,
    pub elapsed: f32,
    pub reattach_on_complete: bool,
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum TweenTarget {
    CaseGroup,
    DiscPositioner,
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum HandsOnHitType {
    Lid,  // Front PMMA acrylic lid hinge assembly
    Disc, // 6-layer holographic CD disc
    Case, // Jewel case body
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum DragMode {
    LidHinge,      // Left-drag on lid: screen-space tangent hinge rotation (0°..112°)
    RotateInPlace, // Left-drag on case/disc: rotate around own 3D geometric center
    MoveInSpace,   // Right-drag or Shift+Left-drag: 3D spatial detachment & translation
}

#[derive(Clone, Debug)]
pub struct HandsOnDragState {
    pub mode: DragMode,
    pub hit_type: HandsOnHitType,
    pub pointer_id: u32,
    pub down_norm: Vec2,
    pub last_norm: Vec2,
    pub started: bool,
    pub lid_local_hit: Vec3,
    pub drag_plane_normal: Vec3,
    pub drag_plane_point: Vec3,
    pub drag_world_offset: Vec3,
}

pub struct CdStageController {
    // --- Play & 5-Stage Ceremony State (`src/cdModel.js` lines 76-98 & 3466-3564) ---
    pub is_playing: bool,
    pub play_ceremony_progress: f32,  // 0.0 (closed in case) -> 1.0 (ejected & spinning)
    pub target_angular_velocity: f32, // 25 RPM = (25 * 2π) / 60 ≈ 2.61799 rad/s
    pub current_angular_velocity: f32,
    pub disc_spin_angle_z: f32,

    // --- Track-Change Disc-Swap Ceremony (`changeDiscWithCeremony`, lines 3083-3123) ---
    pub is_swapping_disc: bool,
    pub pending_swap_track_id: Option<String>,
    pub cover_crossfade_alpha: f32,

    // --- Audio-Reactive Multi-Band Envelope (`uBassPulse`, lines 3447-3464) ---
    pub elapsed_time: f32,
    pub bass_pulse: f32,

    // --- Node Spatial Transforms ---
    pub case_group_pos: Vec3,
    pub case_group_quat: Quat,
    pub lid_hinge_angle: f32, // 0.0 (closed) .. -112° (-1.9547 rad)
    pub hands_lid_target: Option<f32>,
    pub disc_pos: Vec3,
    pub disc_quat: Quat,
    pub disc_out_of_case: bool,

    // --- Hands-On Tween Queue & Active Drag ---
    pub tweens: Vec<PartTween>,
    pub active_drag: Option<HandsOnDragState>,
}

impl Default for CdStageController {
    fn default() -> Self {
        Self {
            is_playing: false,
            play_ceremony_progress: 0.0,
            target_angular_velocity: (25.0 * TAU) / 60.0,
            current_angular_velocity: 0.0,
            disc_spin_angle_z: 0.0,
            is_swapping_disc: false,
            pending_swap_track_id: None,
            cover_crossfade_alpha: 1.0,
            elapsed_time: 0.0,
            bass_pulse: 0.0,
            case_group_pos: Vec3::ZERO,
            case_group_quat: Quat::IDENTITY,
            lid_hinge_angle: 0.0,
            hands_lid_target: None,
            disc_pos: Vec3::new(0.0, 0.0, -0.045),
            disc_quat: Quat::IDENTITY,
            disc_out_of_case: false,
            tweens: Vec::new(),
            active_drag: None,
        }
    }
}

impl CdStageController {
    pub fn has_active_animations(&self) -> bool {
        self.is_playing
            || self.is_swapping_disc
            || self.current_angular_velocity > 0.001
            || (self.play_ceremony_progress > 0.001 && self.play_ceremony_progress < 0.999)
            || self.cover_crossfade_alpha < 0.999
            || self.hands_lid_target.is_some()
            || !self.tweens.is_empty()
            || self.active_drag.is_some()
    }

    pub fn trigger_track_change_ceremony(&mut self, new_track_id: String) {
        if self.play_ceremony_progress > 0.08 {
            self.is_swapping_disc = true;
            self.pending_swap_track_id = Some(new_track_id);
        } else {
            self.is_swapping_disc = false;
            self.pending_swap_track_id = None;
            self.cover_crossfade_alpha = 0.0;
        }
    }

    pub fn step(&mut self, dt: f32) -> Option<String> {
        let dt = dt.clamp(0.0005, 0.05);
        self.elapsed_time += dt;
        let mut ready_to_apply_new_cover: Option<String> = None;

        // 1. Multi-band audio pulse envelope driving uBassPulse (`cdModel.js` lines 3447-3464)
        if self.is_playing {
            let ms = self.elapsed_time * 1000.0;
            let bpm_cycle = (ms % 460.0) / 460.0;
            let sub_cycle = (ms % 920.0) / 920.0;
            let kick = (-bpm_cycle * 6.5).exp().powf(1.4);
            let sub_bass = (sub_cycle * PI).sin() * 0.35;
            let target_pulse = (kick * 0.78 + sub_bass).min(1.0);
            self.bass_pulse += (target_pulse - self.bass_pulse) * 0.22;
        } else {
            self.bass_pulse *= 0.88;
        }

        // 2. Seamless cover crossfade transition
        if self.cover_crossfade_alpha < 1.0 {
            self.cover_crossfade_alpha = (self.cover_crossfade_alpha + dt / 0.26).min(1.0);
        }

        // 3. Hands-On EaseOutCubic Tween Queue (`updateUniversalHandsOn`, lines 4266-4282)
        for i in (0..self.tweens.len()).rev() {
            self.tweens[i].elapsed += dt;
            let progress = (self.tweens[i].elapsed / self.tweens[i].duration).min(1.0);
            let ease = 1.0 - (1.0 - progress).powi(3);

            let pos = self.tweens[i].start_pos.lerp(self.tweens[i].end_pos, ease);
            let quat = self.tweens[i].start_quat.slerp(self.tweens[i].end_quat, ease);

            match self.tweens[i].target {
                TweenTarget::CaseGroup => {
                    self.case_group_pos = pos;
                    self.case_group_quat = quat;
                }
                TweenTarget::DiscPositioner => {
                    self.disc_pos = pos;
                    self.disc_quat = quat;
                }
            }

            if progress >= 1.0 {
                if self.tweens[i].reattach_on_complete {
                    self.disc_out_of_case = false;
                }
                self.tweens.remove(i);
            }
        }

        // 4. Manual Lid Hinge Damping Interpolation (when user clicked or dragged the lid)
        let is_dragging_lid = matches!(
            self.active_drag.as_ref().map(|d| d.mode),
            Some(DragMode::LidHinge)
        );
        if !is_dragging_lid {
            if let Some(target_lid) = self.hands_lid_target {
                self.lid_hinge_angle += (target_lid - self.lid_hinge_angle) * (1.0 - (-dt * 9.0).exp());
                if (self.lid_hinge_angle - target_lid).abs() < 0.002 {
                    self.lid_hinge_angle = target_lid;
                    self.hands_lid_target = None;
                }
            }
        }

        // 5. 5-Stage Play/Pause Ceremony & Track-Swap State Machine (`cdModel.js` lines 3466-3545)
        if !self.disc_out_of_case && self.tweens.is_empty() && self.active_drag.is_none() {
            let should_open = self.is_playing && !self.is_swapping_disc;
            let ceremony_target = if should_open { 1.0 } else { 0.0 };
            let ceremony_speed = if self.is_swapping_disc { 2.0 } else { 0.95 };

            if self.play_ceremony_progress < ceremony_target {
                self.play_ceremony_progress = (self.play_ceremony_progress + dt * ceremony_speed).min(1.0);
            } else if self.play_ceremony_progress > ceremony_target {
                self.play_ceremony_progress = (self.play_ceremony_progress - dt * ceremony_speed).max(0.0);
            }

            if self.is_swapping_disc && self.play_ceremony_progress <= 0.02 {
                self.is_swapping_disc = false;
                self.cover_crossfade_alpha = 0.0;
                ready_to_apply_new_cover = self.pending_swap_track_id.take();
            }

            let p = self.play_ceremony_progress;

            // A. Acrylic Lid Hinge Angle (0..0.42 opens wide to -84°, 0.42..1.0 settles back to -76°)
            if self.hands_lid_target.is_none() && (self.is_playing || self.play_ceremony_progress > 0.001) {
                let open_lid_wide_angle = -84.0f32.to_radians();
                let open_lid_play_angle = -76.0f32.to_radians();
                self.lid_hinge_angle = if p <= 0.42 {
                    let t = p / 0.42;
                    let ease = 0.5 - 0.5 * (t * PI).cos();
                    ease * open_lid_wide_angle
                } else {
                    let t = (p - 0.42) / 0.58;
                    let ease = 0.5 - 0.5 * (t * PI).cos();
                    open_lid_wide_angle + (open_lid_play_angle - open_lid_wide_angle) * ease
                };
            }

            // B. Axial Z Unclip (-0.045 -> +0.50 -> +0.24)
            let base_z = -0.045f32;
            let clear_z = 0.50f32;
            let final_z = 0.24f32;
            let current_z = if p < 0.15 {
                base_z
            } else if p <= 0.62 {
                let t = (p - 0.15) / 0.47;
                let ease = 0.5 - 0.5 * (t * PI).cos();
                base_z + (clear_z - base_z) * ease
            } else {
                let t = (p - 0.62) / 0.38;
                let ease = 0.5 - 0.5 * (t * PI).cos();
                clear_z + (final_z - clear_z) * ease
            };

            // C. Horizontal X Slide-Out (P > 0.28 -> +1.40)
            let final_x = 1.40f32;
            let current_x = if p > 0.28 {
                let t = (p - 0.28) / 0.72;
                let ease = 0.5 - 0.5 * (t * PI).cos();
                final_x * ease
            } else {
                0.0
            };

            // D. Dynamic Pitch/Yaw Presentation Tilt
            let tilt_phase = (((p - 0.15) / 0.75).clamp(0.0, 1.0) * PI).sin();
            let current_rot_y = -0.14 * tilt_phase;
            let current_rot_x = -0.04 * tilt_phase;

            self.disc_pos = Vec3::new(current_x, 0.0, current_z);
            self.disc_quat = Quat::from_euler(EulerRot::YXZ, current_rot_y, current_rot_x, 0.0);

            // E. Dynamic Center-of-Mass Counter-Shift (`caseGroup.position.x = -currentX * 0.38`)
            self.case_group_pos.x = -current_x * 0.38;
        }

        // 6. 25 RPM Constant Cruise Spin (`cdModel.js` lines 3547-3563)
        let should_spin = self.is_playing
            && !self.is_swapping_disc
            && (self.play_ceremony_progress > 0.32 || self.disc_out_of_case);
        if should_spin {
            self.current_angular_velocity +=
                (self.target_angular_velocity - self.current_angular_velocity) * (1.0 - (1.0 - 0.06f32).powf(dt * 60.0));
        } else {
            self.current_angular_velocity *= 0.92f32.powf(dt * 60.0);
            if self.current_angular_velocity < 0.001 {
                self.current_angular_velocity = 0.0;
            }
        }
        self.disc_spin_angle_z = (self.disc_spin_angle_z - self.current_angular_velocity * dt) % TAU;

        ready_to_apply_new_cover
    }

    // =========================================================================
    // Hierarchical World Matrices for CaseBody, LidHinge, DiscAssembly, Shadow
    // =========================================================================
    pub fn compute_node_matrices(&self, stage_root: Mat4) -> (Mat4, Mat4, Mat4, Mat4) {
        let case_mat = stage_root
            * Mat4::from_translation(self.case_group_pos)
            * Mat4::from_quat(self.case_group_quat)
            * Mat4::from_scale(Vec3::splat(CASE_GROUP_SCALE));

        let hinge_pivot = Vec3::from(LID_HINGE_PIVOT);
        let lid_mat = case_mat
            * Mat4::from_translation(hinge_pivot)
            * Mat4::from_rotation_y(self.lid_hinge_angle);

        let disc_parent = if self.disc_out_of_case {
            stage_root * Mat4::from_scale(Vec3::splat(CASE_GROUP_SCALE))
        } else {
            case_mat
        };
        let disc_mat = disc_parent
            * Mat4::from_translation(self.disc_pos)
            * Mat4::from_quat(self.disc_quat)
            * Mat4::from_rotation_z(self.disc_spin_angle_z);

        let shadow_mat = stage_root * Mat4::from_scale(Vec3::splat(CASE_GROUP_SCALE));
        (case_mat, lid_mat, disc_mat, shadow_mat)
    }

    // =========================================================================
    // Raycasting & Universal Hands-On Disassembly Interaction (`setupUniversalHandsOn`)
    // =========================================================================
    pub fn pick_cd_part(
        &self,
        norm_x: f32,
        norm_y: f32,
        vp_inv: Mat4,
        cam_pos: Vec3,
        stage_root: Mat4,
    ) -> Option<(HandsOnHitType, Vec3)> {
        let ndc_x = norm_x * 2.0 - 1.0;
        let ndc_y = 1.0 - norm_y * 2.0;
        let far_h = vp_inv * Vec4::new(ndc_x, ndc_y, 1.0, 1.0);
        let far_pt = far_h. truncate() / far_h.w.max(1e-6);
        let ray_dir = (far_pt - cam_pos).normalize();

        let (case_mat, lid_mat, disc_mat, _) = self.compute_node_matrices(stage_root);

        let mut best_hit: Option<(f32, HandsOnHitType, Vec3)> = None;

        // 1. Test 6-Layer CD Disc (oriented circle radius = DISC_R3_OUTER)
        if let Some((t, pt)) = intersect_local_disc(
            cam_pos,
            ray_dir,
            disc_mat,
            DISC_R3_OUTER,
        ) {
            best_hit = Some((t, HandsOnHitType::Disc, pt));
        }

        // 2. Test Front Lid Assembly (local box [0..CASE_WIDTH, -CASE_HEIGHT/2..CASE_HEIGHT/2, -0.08..0.02])
        if let Some((t, pt)) = intersect_local_aabb(
            cam_pos,
            ray_dir,
            lid_mat,
            Vec3::new(0.0, -CASE_HEIGHT * 0.5, -0.08),
            Vec3::new(CASE_WIDTH, CASE_HEIGHT * 0.5, 0.02),
        ) {
            if best_hit.map_or(true, |(best_t, _, _)| t < best_t) {
                best_hit = Some((t, HandsOnHitType::Lid, pt));
            }
        }

        // 3. Test Jewel Case Body (local box [-CASE_WIDTH/2..CASE_WIDTH/2, -CASE_HEIGHT/2..CASE_HEIGHT/2, -CASE_DEPTH/2..CASE_DEPTH/2])
        if let Some((t, pt)) = intersect_local_aabb(
            cam_pos,
            ray_dir,
            case_mat,
            Vec3::new(-CASE_WIDTH * 0.5, -CASE_HEIGHT * 0.5, -CASE_DEPTH * 0.5),
            Vec3::new(CASE_WIDTH * 0.5, CASE_HEIGHT * 0.5, CASE_DEPTH * 0.5),
        ) {
            if best_hit.map_or(true, |(best_t, _, _)| t < best_t) {
                best_hit = Some((t, HandsOnHitType::Case, pt));
            }
        }

        best_hit.map(|(_, kind, pt)| (kind, pt))
    }

    /// Handle pointer press/move/release/double-click on the 3D CD stage.
    /// `event_kind`: 0 = Pressed, 1 = Moved, 2 = Released, 3 = DoubleClicked
    /// `button_flags`: bit 0 = Left, bit 1 = Right, bit 2 = Shift
    /// Returns: 0 = unhandled (let orbit camera rotate), 1 = handled by Hands-On part
    pub fn handle_pointer_event(
        &mut self,
        event_kind: i32,
        pointer_id: u32,
        norm_x: f32,
        norm_y: f32,
        pixel_dx: f32,
        pixel_dy: f32,
        button_flags: i32,
        vp: Mat4,
        cam_pos: Vec3,
        stage_root: Mat4,
    ) -> i32 {
        let vp_inv = vp.inverse();

        match event_kind {
            0 => {
                // PointerPressed
                let Some((hit_type, hit_world_pt)) = self.pick_cd_part(norm_x, norm_y, vp_inv, cam_pos, stage_root) else {
                    return 0;
                };

                let is_translate_intent = (button_flags & 2) != 0 || (button_flags & 4) != 0;
                let mode = if is_translate_intent {
                    DragMode::MoveInSpace
                } else if hit_type == HandsOnHitType::Lid {
                    DragMode::LidHinge
                } else {
                    DragMode::RotateInPlace
                };

                let (_, lid_mat, _, _) = self.compute_node_matrices(stage_root);
                let lid_local = lid_mat.inverse().transform_point3(hit_world_pt);

                self.active_drag = Some(HandsOnDragState {
                    mode,
                    hit_type,
                    pointer_id,
                    down_norm: Vec2::new(norm_x, norm_y),
                    last_norm: Vec2::new(norm_x, norm_y),
                    started: false,
                    lid_local_hit: lid_local,
                    drag_plane_normal: (-cam_pos).normalize_or_zero(),
                    drag_plane_point: hit_world_pt,
                    drag_world_offset: Vec3::ZERO,
                });
                1
            }
            1 => {
                // PointerMoved
                let Some(mut drag) = self.active_drag.take() else {
                    return 0;
                };
                if drag.pointer_id != pointer_id {
                    self.active_drag = Some(drag);
                    return 0;
                }

                drag.last_norm = Vec2::new(norm_x, norm_y);
                if !drag.started {
                    if (drag.last_norm - drag.down_norm).length() < 0.008 && pixel_dx.hypot(pixel_dy) < 4.0 {
                        self.active_drag = Some(drag);
                        return 1;
                    }
                    drag.started = true;

                    if drag.mode == DragMode::MoveInSpace {
                        if drag.hit_type == HandsOnHitType::Disc && !self.disc_out_of_case {
                            self.disc_out_of_case = true;
                        }
                        let obj_pos = match drag.hit_type {
                            HandsOnHitType::Disc => self.disc_pos,
                            _ => self.case_group_pos,
                        };
                        drag.drag_plane_point = obj_pos;
                        if let Some(ray_pt) = intersect_ray_plane(
                            norm_x,
                            norm_y,
                            vp_inv,
                            cam_pos,
                            drag.drag_plane_normal,
                            drag.drag_plane_point,
                        ) {
                            drag.drag_world_offset = obj_pos - ray_pt;
                        }
                    }
                }

                match drag.mode {
                    DragMode::RotateInPlace => {
                        let target = if drag.hit_type == HandsOnHitType::Disc {
                            TweenTarget::DiscPositioner
                        } else {
                            TweenTarget::CaseGroup
                        };
                        self.rotate_part_in_place(target, pixel_dx, pixel_dy);
                    }
                    DragMode::MoveInSpace => {
                        if let Some(ray_pt) = intersect_ray_plane(
                            norm_x,
                            norm_y,
                            vp_inv,
                            cam_pos,
                            drag.drag_plane_normal,
                            drag.drag_plane_point,
                        ) {
                            let new_pos = ray_pt + drag.drag_world_offset;
                            if drag.hit_type == HandsOnHitType::Disc {
                                self.disc_pos = new_pos;
                            } else {
                                self.case_group_pos = new_pos;
                            }
                        }
                    }
                    DragMode::LidHinge => {
                        let max_lid_open = 112.0f32.to_radians();
                        self.lid_hinge_angle = (self.lid_hinge_angle + pixel_dx * 0.011).clamp(-max_lid_open, 0.0);
                        self.hands_lid_target = None;
                    }
                }

                self.active_drag = Some(drag);
                1
            }
            2 => {
                // PointerReleased
                let Some(drag) = self.active_drag.take() else {
                    return 0;
                };
                if !drag.started {
                    // Clean Click on a part: trigger mechanical toggle (`cdModel.js` lines 4137-4145)
                    match drag.hit_type {
                        HandsOnHitType::Lid => {
                            self.hands_lid_target = Some(if self.lid_hinge_angle > -0.6 {
                                -100.0f32.to_radians()
                            } else {
                                0.0
                            });
                        }
                        HandsOnHitType::Disc => {
                            if self.disc_out_of_case {
                                self.snap_disc_home();
                            } else {
                                self.take_disc_out_of_case();
                            }
                        }
                        HandsOnHitType::Case => {
                            self.hands_lid_target = Some(if self.lid_hinge_angle > -0.6 {
                                -100.0f32.to_radians()
                            } else {
                                0.0
                            });
                        }
                    }
                } else if drag.mode == DragMode::MoveInSpace && drag.hit_type == HandsOnHitType::Disc && self.disc_out_of_case {
                    // Magnetic snap home when released near the jewel case (`cdModel.js` lines 4196-4200)
                    let rel = self.disc_pos - self.case_group_pos;
                    if rel.x.abs() < 1.4 && rel.y.abs() < 1.4 && rel.z.abs() < 1.8 {
                        self.snap_disc_home();
                    }
                } else if drag.mode == DragMode::LidHinge && self.lid_hinge_angle > -0.14 {
                    self.hands_lid_target = Some(0.0);
                }
                1
            }
            3 => {
                // DoubleClicked (`dblclick`, lines 4230-4247)
                if let Some((hit_type, _)) = self.pick_cd_part(norm_x, norm_y, vp_inv, cam_pos, stage_root) {
                    match hit_type {
                        HandsOnHitType::Disc => self.snap_disc_home(),
                        _ => {
                            self.tweens.retain(|t| t.target != TweenTarget::CaseGroup);
                            self.tweens.push(PartTween {
                                target: TweenTarget::CaseGroup,
                                start_pos: self.case_group_pos,
                                end_pos: Vec3::ZERO,
                                start_quat: self.case_group_quat,
                                end_quat: Quat::IDENTITY,
                                duration: 0.42,
                                elapsed: 0.0,
                                reattach_on_complete: false,
                            });
                        }
                    }
                } else {
                    self.reset_all_parts_to_pristine();
                }
                1
            }
            _ => 0,
        }
    }

    pub fn rotate_part_in_place(&mut self, target: TweenTarget, dx: f32, dy: f32) {
        let rot_speed = 0.0095f32;
        let q_yaw = Quat::from_axis_angle(Vec3::Y, dx * rot_speed);
        let q_pitch = Quat::from_axis_angle(Vec3::X, dy * rot_speed);
        let dq = (q_yaw * q_pitch).normalize();

        match target {
            TweenTarget::CaseGroup => {
                self.case_group_quat = (dq * self.case_group_quat).normalize();
            }
            TweenTarget::DiscPositioner => {
                self.disc_quat = (dq * self.disc_quat).normalize();
            }
        }
    }

    pub fn take_disc_out_of_case(&mut self) {
        if self.lid_hinge_angle > -1.1 {
            self.hands_lid_target = Some(-100.0f32.to_radians());
        }
        self.disc_out_of_case = true;
        let target_pos = if self.is_playing {
            Vec3::new(1.35, 0.0, 0.19)
        } else {
            Vec3::new(1.48, 0.10, 0.45)
        };
        self.tweens.retain(|t| t.target != TweenTarget::DiscPositioner);
        self.tweens.push(PartTween {
            target: TweenTarget::DiscPositioner,
            start_pos: self.disc_pos,
            end_pos: target_pos,
            start_quat: self.disc_quat,
            end_quat: Quat::from_euler(EulerRot::YXZ, -0.18, 0.08, 0.0),
            duration: 0.44,
            elapsed: 0.0,
            reattach_on_complete: false,
        });
    }

    pub fn snap_disc_home(&mut self) {
        let target_pos = if self.is_playing {
            Vec3::new(1.35, 0.0, 0.19)
        } else {
            Vec3::new(0.0, 0.0, -0.045)
        };
        self.tweens.retain(|t| t.target != TweenTarget::DiscPositioner);
        self.tweens.push(PartTween {
            target: TweenTarget::DiscPositioner,
            start_pos: self.disc_pos,
            end_pos: target_pos,
            start_quat: self.disc_quat,
            end_quat: Quat::IDENTITY,
            duration: 0.42,
            elapsed: 0.0,
            reattach_on_complete: true,
        });
    }

    pub fn reset_all_parts_to_pristine(&mut self) {
        self.active_drag = None;
        self.snap_disc_home();
        self.hands_lid_target = Some(if self.is_playing {
            -76.0f32.to_radians()
        } else {
            0.0
        });
        let home_x = if self.is_playing { -1.40 * 0.38 } else { 0.0 };
        self.tweens.retain(|t| t.target != TweenTarget::CaseGroup);
        self.tweens.push(PartTween {
            target: TweenTarget::CaseGroup,
            start_pos: self.case_group_pos,
            end_pos: Vec3::new(home_x, 0.0, 0.0),
            start_quat: self.case_group_quat,
            end_quat: Quat::IDENTITY,
            duration: 0.42,
            elapsed: 0.0,
            reattach_on_complete: false,
        });
    }
}

fn intersect_local_disc(
    ray_origin: Vec3,
    ray_dir: Vec3,
    model_mat: Mat4,
    outer_radius: f32,
) -> Option<(f32, Vec3)> {
    let inv = model_mat.inverse();
    let local_o = inv.transform_point3(ray_origin);
    let local_d = inv.transform_vector3(ray_dir);
    if local_d.z.abs() < 1e-6 {
        return None;
    }
    let t = -local_o.z / local_d.z;
    if t <= 0.05 {
        return None;
    }
    let hit_local = local_o + local_d * t;
    let r2 = hit_local.x * hit_local.x + hit_local.y * hit_local.y;
    if r2 <= outer_radius * outer_radius {
        let world_pt = model_mat.transform_point3(hit_local);
        let world_t = (world_pt - ray_origin).length();
        Some((world_t, world_pt))
    } else {
        None
    }
}

fn intersect_local_aabb(
    ray_origin: Vec3,
    ray_dir: Vec3,
    model_mat: Mat4,
    min_b: Vec3,
    max_b: Vec3,
) -> Option<(f32, Vec3)> {
    let inv = model_mat.inverse();
    let local_o = inv.transform_point3(ray_origin);
    let local_d = inv.transform_vector3(ray_dir);

    let mut t_min = 0.05f32;
    let mut t_max = f32::MAX;

    for axis in 0..3 {
        let o = local_o[axis];
        let d = local_d[axis];
        let b0 = min_b[axis];
        let b1 = max_b[axis];
        if d.abs() < 1e-6 {
            if o < b0 || o > b1 {
                return None;
            }
        } else {
            let mut t1 = (b0 - o) / d;
            let mut t2 = (b1 - o) / d;
            if t1 > t2 {
                std::mem::swap(&mut t1, &mut t2);
            }
            t_min = t_min.max(t1);
            t_max = t_max.min(t2);
            if t_min > t_max {
                return None;
            }
        }
    }

    let hit_local = local_o + local_d * t_min;
    let world_pt = model_mat.transform_point3(hit_local);
    let world_t = (world_pt - ray_origin).length();
    Some((world_t, world_pt))
}

fn intersect_ray_plane(
    norm_x: f32,
    norm_y: f32,
    vp_inv: Mat4,
    cam_pos: Vec3,
    plane_normal: Vec3,
    plane_pt: Vec3,
) -> Option<Vec3> {
    let ndc_x = norm_x * 2.0 - 1.0;
    let ndc_y = 1.0 - norm_y * 2.0;
    let far_h = vp_inv * Vec4::new(ndc_x, ndc_y, 1.0, 1.0);
    let far_pt = far_h.truncate() / far_h.w.max(1e-6);
    let ray_dir = (far_pt - cam_pos).normalize();

    let denom = plane_normal.dot(ray_dir);
    if denom.abs() < 1e-5 {
        return None;
    }
    let t = (plane_pt - cam_pos).dot(plane_normal) / denom;
    if t > 0.0 {
        Some(cam_pos + ray_dir * t)
    } else {
        None
    }
}

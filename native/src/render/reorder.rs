//! The drag row is a paint-only permutation. Neither hit testing nor the
//! scanner sees a new order until the mouse is released successfully.
use super::Tile;

#[derive(Clone, Copy, Default)]
struct Shift {
    slots: f32,
    speed: f32,
}

#[derive(Default)]
pub struct Feedback {
    pub held: Option<usize>,
    pub gap: Option<usize>,
    active: bool,
    shifts: Vec<Shift>,
    dim: f32,
}
impl Feedback {
    pub fn set(
        &mut self,
        active: bool,
        held: Option<usize>,
        gap: Option<usize>,
        count: usize,
    ) -> bool {
        let changed = (self.active, self.held, self.gap) != (active, held, gap);
        self.active = active;
        self.held = held;
        self.gap = gap;
        if gap.is_some() && self.shifts.len() != count {
            self.shifts = vec![Shift::default(); count];
        }
        changed
    }
    // Preserve partially completed slides across the actual remove/insert.
    // Slot geometry and hover weights remain attached to the row.
    pub fn commit(&mut self, from: usize, to: usize) {
        if from != to && self.shifts.len() > from.max(to) {
            self.shifts.remove(from);
            self.shifts.insert(to, Shift::default());
            if from < to {
                for s in &mut self.shifts[from..to] {
                    s.slots += 1.;
                }
            } else {
                for s in &mut self.shifts[to + 1..=from] {
                    s.slots -= 1.;
                }
            }
        }
    }
    pub fn reset_slots(&mut self) {
        self.shifts.clear();
        self.gap = None;
        self.held = None;
    }
    pub fn step(&mut self, dt: f32) -> bool {
        let dim = if self.active { 1. } else { 0. };
        let mut moving = false;
        if self.dim != dim {
            self.dim += (dim - self.dim) * (1. - (-32. * dt).exp());
            if (self.dim - dim).abs() < 0.01 {
                self.dim = dim;
            }
            moving = true;
        }
        if self.shifts.is_empty() {
            return moving;
        }
        let fall = (-40. * dt).exp();
        let mut shifting = false;
        for (i, s) in self.shifts.iter_mut().enumerate() {
            let target = match self.held.zip(self.gap) {
                Some((from, to)) if from < i && i <= to => -1.,
                Some((from, to)) if to <= i && i < from => 1.,
                _ => 0.,
            };
            if s.slots == target && s.speed == 0. {
                continue;
            }
            let diff = s.slots - target;
            let vel = s.speed + 40. * diff;
            s.slots = target + (diff + vel * dt) * fall;
            s.speed = (s.speed - 40. * vel * dt) * fall;
            if (s.slots - target).abs() < 0.0005 && s.speed.abs() < 0.025 {
                s.slots = target;
                s.speed = 0.;
            }
            shifting = true;
        }
        if !shifting && self.gap.is_none() {
            self.shifts.clear();
        }
        moving || shifting
    }
    pub fn light(&self) -> u16 {
        256 - (self.dim * 85.).round() as u16
    }
    pub fn pose(&self, tiles: &[Tile], i: usize) -> [f32; 3] {
        let t = &tiles[i];
        let mut p = [t.x, t.y, t.size];
        if let Some(s) = self.shifts.get(i).filter(|s| s.slots != 0.) {
            let j = if s.slots > 0. {
                i + 1
            } else {
                i.saturating_sub(1)
            };
            if let Some(b) = tiles.get(j) {
                let weight = s.slots.abs().min(1.);
                for (a, v) in p.iter_mut().zip([b.x, b.y, b.size]) {
                    *a += (v - *a) * weight;
                }
            }
        }
        p
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn reverse_drag_and_release_keep_flying_neighbours_continuous() {
        let tiles: Vec<_> = (0..7)
            .map(|i| Tile {
                key: i.to_string(),
                x: (50 * i) as f32,
                size: 40. + i as f32,
                ..Default::default()
            })
            .collect();
        let mut f = Feedback::default();
        f.set(true, Some(2), Some(5), tiles.len());
        f.step(0.02);
        let x = f.pose(&tiles, 3)[0];
        assert!(x > 100. && x < 150.);
        assert_eq!(f.pose(&tiles, 6)[0], 300.);
        f.set(true, Some(2), Some(1), tiles.len());
        assert_eq!(f.pose(&tiles, 3)[0], x);
        for _ in 0..40 {
            f.step(0.01);
        }
        assert_eq!(f.pose(&tiles, 1)[0], 100.);
        assert_eq!(f.pose(&tiles, 3)[0], 150.);
        assert_eq!(tiles[2].key, "2");
        assert_eq!(f.light(), 171);
        f.set(true, Some(2), Some(5), tiles.len());
        f.step(0.03);
        let before = f.pose(&tiles, 4);
        f.commit(2, 5);
        f.set(false, None, None, tiles.len());
        assert_eq!(f.pose(&tiles, 3), before);
        for _ in 0..40 {
            f.step(0.01);
        }
        assert_eq!(f.pose(&tiles, 3)[0], 150.);
        assert_eq!(f.light(), 256);
        assert!(f.shifts.is_empty());
    }
    #[test]
    fn cancellation_returns_to_original_slots() {
        let tiles: Vec<_> = (0..6)
            .map(|i| Tile {
                x: i as f32,
                ..Default::default()
            })
            .collect();
        let mut f = Feedback::default();
        f.set(true, Some(4), Some(1), tiles.len());
        for _ in 0..60 {
            f.step(1. / 144.);
        }
        assert_eq!(f.pose(&tiles, 2)[0], 3.);
        f.set(false, None, None, tiles.len());
        for _ in 0..60 {
            f.step(1. / 144.);
        }
        for i in 0..tiles.len() {
            assert_eq!(f.pose(&tiles, i)[0], i as f32);
        }
        assert_eq!(f.light(), 256);
    }
}

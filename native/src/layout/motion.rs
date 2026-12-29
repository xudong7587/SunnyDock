//! Reflow is a temporary offset from the live spring layout. Hit testing,
//! previews and window activation only ever see the current set of apps.
use super::{Layout, Tile};

const EXIT: f32 = 0.60;
const RETURN: f32 = 0.32;

// Match the original 600 ms removal: accelerate through 63%, brake over
// the last 25%. The row closes at the same rate as the icon descends.
fn ease(t: f32) -> f32 {
    const A: f32 = 0.63;
    const D: f32 = 0.25;
    const SPEED: f32 = 2. / (2. - A - D);
    if t < A {
        SPEED * t * t / (2. * A)
    } else if t > 1. - D {
        1. - SPEED * (1. - t).powi(2) / (2. * D)
    } else {
        SPEED * (t - A * 0.5)
    }
}

#[derive(Clone, Copy)]
struct Pose {
    x: f32,
    y: f32,
    size: f32,
}
impl Pose {
    fn at(t: &Tile, dx: i32, dy: i32) -> Self {
        Self {
            x: t.x + dx as f32,
            y: t.y + dy as f32,
            size: t.size,
        }
    }
}

#[derive(Clone)]
struct Departure {
    // Absolute starting position survives a second resize mid-flight.
    origin: Pose,
    travel: f32,
    age: f32,
}
impl Departure {
    fn draw(&self, item: &mut (Tile, f32), x: i32, y: i32) {
        let t = (self.age / EXIT).min(1.);
        let p = ease(t);
        let from = self.origin;
        let shrink = from.size * 0.88 * p;
        item.0.size = from.size - shrink;
        item.0.x = from.x - x as f32 + shrink * 0.5;
        item.0.y = from.y - y as f32 + shrink * 0.5 + self.travel * p;
        let fade = ((t - 0.625) / 0.375).max(0.);
        item.1 = 1. - fade * fade * (3. - 2. * fade);
    }
}

#[derive(Clone)]
pub(super) struct Transition {
    target: [i32; 4],
    elapsed: f32,
    duration: f32,
    offsets: Vec<Pose>,
    departures: Vec<Departure>,
    pub(super) board: [f32; 4],
    divider: f32,
}
impl Transition {
    pub(super) fn shift(&self, i: usize) -> f32 {
        self.offsets[i].x + self.offsets[i].size * 0.5
    }
    pub(super) fn center_shift(&self) -> f32 {
        self.board[0] + self.board[2] * 0.5
    }
    pub(super) fn apply(
        &self,
        board: &mut [f32; 4],
        divider: &mut Option<f32>,
        tiles: &mut [Tile],
        f: f32,
    ) {
        for (v, delta) in board.iter_mut().zip(self.board) {
            *v += delta * f;
        }
        if let Some(x) = divider {
            *x += self.divider * f;
        }
        for (tile, d) in tiles.iter_mut().zip(&self.offsets) {
            tile.x += d.x * f;
            tile.y += d.y * f;
            tile.size += d.size * f;
        }
    }
}

impl Layout {
    fn bounds(&self) -> [i32; 4] {
        [self.x, self.y, self.w, self.h]
    }
    pub(super) fn target_bounds(&self) -> [i32; 4] {
        self.motion.as_ref().map_or(self.bounds(), |m| m.target)
    }
    pub fn inherit(&mut self, old: &Self, mouse: Option<i32>, animate: bool) -> bool {
        if self.tiles.len() == old.tiles.len()
            && self
                .tiles
                .iter()
                .zip(&old.tiles)
                .all(|(a, b)| a.key == b.key)
        {
            // Focus, window count, artwork or quota updates do not restart
            // an exit. A pinned app simply loses its running indicator.
            self.weights.clone_from(&old.weights);
            if animate
                && old.motion.is_some()
                && self.bounds() == old.target_bounds()
                && self.pitch == old.pitch
                && self.icon == old.icon
                && self.height == old.height
            {
                self.motion.clone_from(&old.motion);
                self.exits.clone_from(&old.exits);
                [self.x, self.y, self.w, self.h] = old.bounds();
            }
            return self.step(mouse, 0.);
        }
        if !animate {
            return self.step(mouse, 1.);
        }
        let missing = |t: &Tile| !self.tiles.iter().any(|v| v.key == t.key);
        let mut departures = Vec::new();
        for t in old.tiles.iter().filter(|t| missing(t)) {
            let mut icon = t.clone();
            icon.running = false;
            icon.active = false;
            self.exits.push((icon, 1.));
            departures.push(Departure {
                origin: Pose::at(t, old.x, old.y),
                travel: old.board[3] * 0.60,
                age: 0.,
            });
        }
        if departures.is_empty() && old.motion.is_none() {
            return self.step(mouse, 1.);
        }
        let mut duration = if departures.is_empty() { RETURN } else { EXIT };
        if let Some(flow) = &old.motion {
            for (item, flight) in old.exits.iter().zip(&flow.departures) {
                if missing(&item.0) {
                    duration = duration.max(EXIT - flight.age);
                    self.exits.push(item.clone());
                    departures.push(flight.clone());
                }
            }
        }
        // Transfer hover position and velocity by identity, never by index.
        let dx = old.x - self.x;
        let dy = old.y - self.y;
        let mut offsets = Vec::with_capacity(self.tiles.len());
        for (i, t) in self.tiles.iter().enumerate() {
            let from = if let Some(j) = old.tiles.iter().position(|a| a.key == t.key) {
                self.weights[i] = old.weights[j];
                Pose::at(&old.tiles[j], dx, dy)
            } else if let Some((icon, _)) = old.exits.iter().find(|(a, _)| a.key == t.key) {
                // The application returned before its departure finished.
                Pose::at(icon, dx, dy)
            } else {
                Pose {
                    x: t.x + t.size * 0.34,
                    y: t.y + t.size * 0.70,
                    size: t.size * 0.32,
                }
            };
            offsets.push(from);
        }
        // A crowded row may grow several times larger after a batch close.
        // In that case measure offsets from the new resting layout. Blend
        // in its magnification with the resize so releasing the mouse can
        // never subtract a large hover delta from a still-small icon.
        if old.board[3] == self.board[3] {
            self.step(mouse, 0.);
        }
        for (from, t) in offsets.iter_mut().zip(&self.tiles) {
            from.x -= t.x;
            from.y -= t.y;
            from.size -= t.size;
        }
        let target = self.bounds();
        self.motion = Some(Transition {
            target,
            elapsed: 0.,
            duration,
            offsets,
            departures,
            board: [
                old.board[0] + dx as f32 - self.board[0],
                old.board[1] + dy as f32 - self.board[1],
                old.board[2] - self.board[2],
                old.board[3] - self.board[3],
            ],
            divider: old
                .prefs
                .divider
                .zip(self.prefs.divider)
                .map_or(0., |(a, b)| a + dx as f32 - b),
        });
        // One shared viewport covers the old and new row. Shrink once
        // when the last frame settles, never resize the DIB on every tick.
        self.x = self.x.min(old.x);
        self.y = self.y.min(old.y);
        self.w = (target[0] + target[2]).max(old.x + old.w) - self.x;
        self.h = (target[1] + target[3]).max(old.y + old.h) - self.y;
        self.step(mouse, 0.)
    }

    pub(super) fn advance(&mut self, dt: f32) -> f32 {
        let Some(flow) = &mut self.motion else {
            return 0.;
        };
        flow.elapsed += dt;
        if flow.elapsed >= flow.duration {
            [self.x, self.y, self.w, self.h] = flow.target;
            self.motion = None;
            self.exits = Vec::new();
            return 0.;
        }
        let mut i = 0;
        while i < flow.departures.len() {
            let flight = &mut flow.departures[i];
            flight.age += dt;
            if flight.age >= EXIT {
                flow.departures.swap_remove(i);
                self.exits.swap_remove(i);
            } else {
                flight.draw(&mut self.exits[i], self.x, self.y);
                i += 1;
            }
        }
        let t = flow.elapsed / flow.duration;
        if flow.duration == EXIT {
            1. - ease(t)
        } else {
            (1. - t).powi(3)
        }
    }
}

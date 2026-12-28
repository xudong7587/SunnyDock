//! Read only narrow colour bands outside the plate and never block a frame.
//! Skip a moving Dock. Discard a stale answer on resize or monitor change.
use super::*;
use backdrop::Edges;

#[derive(Clone, Copy, Debug, PartialEq)]
struct Area {
    handle: usize,
    x: i32,
    y: i32,
    w: i32,
    h: i32,
    gap: i32,
}
impl Area {
    fn of(v: &View) -> Option<Self> {
        if v.hidden || v.moving || v.hover.is_some() {
            return None;
        }
        let [left, top, width, height] = v.layout.board;
        let x = v.layout.x + left.round() as i32;
        let y = v.layout.y + top.round() as i32;
        let w = width.round() as i32;
        let h = height.round() as i32;
        let gap = v.s.t + v.s.h - y - h;
        if x < v.s.l || y < v.s.t + 5 || x + w > v.s.l + v.s.w || gap < 0 {
            return None;
        }
        Some(Self {
            handle: v.h as usize,
            x,
            y,
            w,
            h,
            gap,
        })
    }
}
type Answer = (Area, Option<Edges>, Duration);
pub struct Sampler {
    tx: mpsc::SyncSender<Vec<Area>>,
    rx: mpsc::Receiver<Vec<Answer>>,
    pending: bool,
    due: Instant,
    failures: u8,
}
impl Sampler {
    pub fn new() -> Self {
        let (tx, requests) = mpsc::sync_channel::<Vec<Area>>(1);
        let (send, rx) = mpsc::channel();
        let _ = std::thread::Builder::new()
            .name("dock-edges".into())
            .spawn(move || {
                while let Ok(areas) = requests.recv() {
                    let result = areas
                        .into_iter()
                        .map(|a| {
                            let now = Instant::now();
                            let data = backdrop::sample(a.x, a.y, a.w, a.h, a.gap);
                            (a, data, now.elapsed())
                        })
                        .collect();
                    if send.send(result).is_err() {
                        break;
                    }
                }
            });
        Self {
            tx,
            rx,
            pending: false,
            due: Instant::now() + Duration::from_millis(190),
            failures: 0,
        }
    }
    pub fn update(&mut self, views: &mut [View], now: Instant) {
        if self.pending {
            let Ok(answers) = self.rx.try_recv() else {
                return;
            };
            self.pending = false;
            let mut slow = false;
            let mut changed = false;
            for (area, sample, elapsed) in answers {
                let discard = elapsed >= Duration::from_millis(16) || sample.is_none();
                slow |= discard;
                if let Some(v) = views.iter_mut().find(|v| Area::of(v) == Some(area)) {
                    if v.r.set_edges(if discard { None } else { sample }) {
                        v.dirty = true;
                        changed = true;
                    }
                }
            }
            self.failures = if slow {
                self.failures.saturating_add(1)
            } else {
                0
            };
            self.due = now
                + Duration::from_millis(match self.failures {
                    0 if changed => 480,
                    0 => 1350,
                    1 => 5000,
                    _ => 30000,
                });
        }
        if now >= self.due {
            let areas: Vec<_> = views.iter().filter_map(Area::of).collect();
            self.due = now + Duration::from_millis(350);
            if !areas.is_empty() {
                self.pending = self.tx.try_send(areas).is_ok();
            }
        }
    }
}

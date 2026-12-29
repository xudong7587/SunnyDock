use super::*;

const DRAG: *const u16 = windows_sys::w!("SunnyDock.Tray.Drag.1");
const PREVIEW: *const u16 = windows_sys::w!("SunnyDock.Tray.Preview.1");
const REQUEST: *const u16 = windows_sys::w!("SunnyDock.Tray.Move.1");

fn id(key: &str) -> u32 {
    key.bytes()
        .fold(2166136261, |h, b| (h ^ b as u32).wrapping_mul(16777619))
}

pub fn unpack(position: LPARAM) -> POINT {
    POINT {
        x: position as i32,
        y: (position >> 32) as i32,
    }
}

pub fn slot(views: &[View], p: POINT) -> isize {
    views
        .iter()
        .filter(|v| !v.hidden)
        .find_map(|v| v.layout.tray_slot(p))
        .map_or(-1, |(i, _)| i as isize)
}

pub fn beyond(v: &View, from: POINT, p: POINT) -> bool {
    let threshold = (5. * v.s.dpi).round() as u32;
    p.x.abs_diff(from.x) >= threshold || p.y.abs_diff(from.y) >= threshold
}

pub fn app_target(
    views: &[View],
    p: POINT,
    previous: Option<(usize, usize)>,
) -> Option<(usize, usize)> {
    views
        .iter()
        .enumerate()
        .filter(|(_, v)| !v.hidden)
        .find_map(|(n, v)| {
            let old = previous
                .filter(|(view, _)| *view == n)
                .map(|(_, slot)| slot);
            v.layout.app_slot(p, old).map(|i| (n, i))
        })
}

// One short, damped pickup cue. Always measure from the grab point, never
// feed the cue back into the pointer coordinates used for drop decisions.
fn pickup(age: f32, dpi: f32) -> i32 {
    let t = (age / 0.16).clamp(0., 1.);
    (2.6 * dpi * (1. - t) * (t * std::f32::consts::TAU * 1.5).sin()).round() as i32
}

// A non-activating Dock can receive captured messages only over its own
// surface. Track a tray press across the gap and over the WPF popup too.
pub unsafe fn primary_down() -> bool {
    let key = if GetSystemMetrics(SM_SWAPBUTTON) != 0 {
        VK_RBUTTON
    } else {
        VK_LBUTTON
    };
    GetAsyncKeyState(key as i32) < 0
}

pub fn marker(v: &mut View, p: POINT, inbound: bool, outbound: bool) {
    let l = &v.layout;
    let show = inbound || (outbound && !l.hit(p).is_some_and(|i| l.tiles[i].key == "up"));
    let marker = if show {
        l.tray_slot(p).map(|(_, x)| x)
    } else {
        None
    };
    if v.r.tray_marker != marker {
        v.r.tray_marker = marker;
        v.dirty = true;
    }
}

// Composited once on drag start. Moving the visual neither takes focus nor
// obscures hit-testing of the Explorer popup or the Dock on another screen.
pub struct Drag {
    source: HWND,
    image: HWND,
    pub tray: bool,
    pub target: Option<(usize, usize)>,
    offset: POINT,
    last: Option<(i32, i32, bool)>,
    began: Instant,
    cue: f32,
}
impl Drag {
    pub unsafe fn new(v: &View, i: usize, down: POINT, p: POINT, now: Instant) -> Self {
        let t = &v.layout.tiles[i];
        let mut animate: BOOL = 1;
        SystemParametersInfoW(
            SPI_GETCLIENTAREAANIMATION,
            0,
            (&mut animate as *mut BOOL).cast(),
            0,
        );
        let mut drag = Self {
            source: v.h,
            image: null_mut(),
            tray: t.key.starts_with("tray:"),
            target: None,
            offset: POINT { x: 0, y: 0 },
            last: None,
            began: now,
            cue: if animate != 0 { v.s.dpi } else { 0. },
        };
        if drag.tray {
            SetPropW(v.h, PREVIEW, id(&t.key) as usize as HANDLE);
            SetPropW(v.h, DRAG, 1usize as HANDLE);
        }
        if let Some((side, pixels)) = v.r.drag_sprite(&t.key, t.size) {
            let Some(surface) = Surface::new(side, side) else {
                return drag;
            };
            let pad = (side as f32 - t.size) * 0.5;
            drag.offset = POINT {
                x: v.layout.x + (t.x - pad).round() as i32 - down.x,
                y: v.layout.y + (t.y - pad).round() as i32 - down.y,
            };
            let h = CreateWindowExW(
                WS_EX_LAYERED
                    | WS_EX_TRANSPARENT
                    | WS_EX_TOOLWINDOW
                    | WS_EX_NOACTIVATE
                    | WS_EX_TOPMOST,
                windows_sys::w!("STATIC"),
                null(),
                WS_POPUP,
                0,
                0,
                side,
                side,
                null_mut(),
                null_mut(),
                GetModuleHandleW(null()),
                null(),
            );
            if !h.is_null() {
                if surface.submit(h, p.x + drag.offset.x, p.y + drag.offset.y, &pixels) {
                    drag.image = h;
                } else {
                    DestroyWindow(h);
                }
            }
        }
        drag
    }
    pub fn visible(&self) -> bool {
        !self.image.is_null()
    }
    pub unsafe fn track(&mut self, p: POINT, now: Instant, popup: bool) {
        if !self.image.is_null() {
            let x = p.x
                + self.offset.x
                + pickup(now.duration_since(self.began).as_secs_f32(), self.cue);
            let y = p.y + self.offset.y;
            let pos = (x, y, popup);
            if self.last == Some(pos) {
                return;
            }
            let raise = self.last.is_none_or(|(_, _, prev)| popup && !prev);
            self.last = Some(pos);
            SetWindowPos(
                self.image,
                HWND_TOPMOST,
                x,
                y,
                0,
                0,
                SWP_NOSIZE | SWP_NOACTIVATE | if raise { SWP_SHOWWINDOW } else { SWP_NOZORDER },
            );
        }
    }
}
impl Drop for Drag {
    fn drop(&mut self) {
        unsafe {
            if self.tray {
                RemovePropW(self.source, DRAG);
                RemovePropW(self.source, PREVIEW);
            }
            if !self.image.is_null() {
                DestroyWindow(self.image);
            }
        }
    }
}

pub unsafe fn returning(views: &[View], panels: &Panels, p: POINT) -> bool {
    let on_popup = panels
        .flyouts
        .tray_popup()
        .is_some_and(|r| p.x >= r.left && p.x < r.right && p.y >= r.top && p.y < r.bottom);
    let on_button = views.iter().any(|v| {
        !v.hidden
            && v.layout
                .hit(p)
                .is_some_and(|i| v.layout.tiles[i].key == "up")
    });
    on_popup || on_button
}
pub unsafe fn request(views: &[View], panels: &mut Panels, key: &str, p: POINT) -> bool {
    let index = if returning(views, panels, p) {
        -1
    } else {
        let n = slot(views, p);
        if n < 0 {
            return false;
        }
        n
    };
    let h = views[0].h;
    let id = id(key);
    let tag = ((id as usize) << 32) | (index + 2) as usize;
    if SetPropW(h, REQUEST, tag as HANDLE) == 0 {
        return false;
    }
    if panels.flyouts.move_tray(&panels.start, id, index, p) {
        return true;
    }
    clear(h);
    false
}
pub unsafe fn clear(h: HWND) {
    RemovePropW(h, REQUEST);
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn pickup_returns_to_exact_grab_point() {
        assert_eq!(pickup(0., 1.25), 0);
        assert!(pickup(0.025, 1.25) > 0);
        assert!(pickup(0.08, 1.25) < 0);
        for t in [0.16, 0.25, 2.] {
            assert_eq!(pickup(t, 2.), 0);
        }
        assert_eq!(pickup(0.025, 0.), 0);
    }
    #[test]
    #[ignore = "uses an isolated off-screen layered window"]
    fn drag_rehearsal_only_commits_at_release() {
        unsafe {
            assert!(register() || GetLastError() == ERROR_CLASS_ALREADY_EXISTS);
            let root = env::temp_dir().join(format!("SunnyDock-Reorder-{}", std::process::id()));
            fs::create_dir(&root).unwrap();
            let mut m = Model::new(
                &root,
                initial_config(&root),
                (1..=5)
                    .map(|i| App {
                        key: format!("app{i}"),
                        label: i.to_string(),
                        pinned: i % 2 == 1,
                        ..Default::default()
                    })
                    .collect(),
            );
            let screen = Screen {
                device: "test".into(),
                l: -20000,
                t: -20000,
                w: 1600,
                h: 900,
                dpi: 1.25,
                primary: true,
            };
            let mut v = View::new(screen, &m).unwrap();
            v.hidden = false;
            assert!(v.draw(false));
            let mut views = [v];
            let v = &mut views[0];
            let down = POINT {
                x: v.layout.center(2) - 17,
                y: v.layout.top() + 24,
            };
            let now = Instant::now();
            let mut d = Drag::new(v, 2, down, down, now);
            assert!(d.visible() && !d.tray);
            assert!(GetPropW(v.h, DRAG).is_null() && GetPropW(v.h, PREVIEW).is_null());
            let mut rect: RECT = zeroed();
            d.track(down, now, false);
            assert_ne!(GetWindowRect(d.image, &mut rect), 0);
            let origin = (rect.left, rect.top);
            let split = v.layout.prefs.divider;
            let start = v.layout.center(0);
            for to in [3, 5, 1, 4] {
                let p = POINT {
                    x: v.layout.center(to),
                    y: down.y + 3,
                };
                d.track(p, now + Duration::from_millis(300), false);
                assert_ne!(GetWindowRect(d.image, &mut rect), 0);
                assert_eq!(
                    (rect.left - origin.0, rect.top - origin.1),
                    (p.x - down.x, 3)
                );
                assert_eq!(v.layout.app_slot(p, None), Some(to));
                v.r.drag.set(true, Some(2), Some(to), v.layout.tiles.len());
                for _ in 0..22 {
                    v.r.drag.step(1. / 60.);
                }
                assert!(v.draw(false));
                assert_eq!(v.layout.prefs.divider, split);
                assert_eq!(v.layout.center(0), start);
                assert_eq!(v.layout.tiles[2].key, "app2");
                assert_eq!(m.apps[1].key, "app2");
                assert!(!root.join("glass.json").exists());
            }
            let h = d.image;
            drop(d);
            assert_eq!(IsWindow(h), 0);
            assert!(commit_app(&mut m, &mut views, 2, 4, &root));
            let v = &mut views[0];
            v.r.drag.set(false, None, None, v.layout.tiles.len());
            for _ in 0..30 {
                v.r.drag.step(1. / 60.);
            }
            assert_eq!(v.r.drag.light(), 256);
            assert_eq!(m.apps[3].key, "app2");
            assert_eq!(v.layout.tiles[4].key, "app2");
            assert_eq!(v.layout.prefs.divider, split);
            assert_eq!(
                json(root.join("glass.json")).unwrap()["order"],
                serde_json::json!(["app1", "app3", "app4", "app2", "app5"])
            );
            assert!(v.draw(false));
            fs::remove_file(root.join("glass.json")).unwrap();
            fs::remove_dir(root).unwrap();
        }
    }
    #[test]
    fn wire_format_matches_wpf() {
        let p = unpack(((-928i64 << 32) | (-2251i32 as u32 as i64)) as isize);
        assert_eq!((p.x, p.y), (-2251, -928));
        assert_eq!(id("tray:player:7"), 3735129547);
    }
}

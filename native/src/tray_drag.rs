use super::*;

const DRAG: *const u16 = windows_sys::w!("SunnyDock.Tray.Drag.1");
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

pub fn beyond(v: &View, index: usize, from: POINT, p: POINT) -> bool {
    let threshold = (5. * v.s.dpi).round() as u32;
    v.layout.tiles[index].key.starts_with("tray:")
        && (p.x.abs_diff(from.x) >= threshold || p.y.abs_diff(from.y) >= threshold)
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
    radius: i32,
}
impl Drag {
    pub unsafe fn new(v: &View, i: usize, p: POINT) -> Self {
        let t = &v.layout.tiles[i];
        let side = (t.size * 1.05).round().clamp(24., 200.) as i32;
        let mut drag = Self {
            source: v.h,
            image: null_mut(),
            radius: side / 2,
        };
        SetPropW(v.h, DRAG, 1usize as HANDLE);
        if let (Some(pixels), Some(surface)) = (
            v.r.tray_sprite(&t.key, side as u32),
            Surface::new(side, side),
        ) {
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
                if surface.submit(h, p.x - drag.radius, p.y - drag.radius, &pixels) {
                    drag.image = h;
                    drag.track(p);
                } else {
                    DestroyWindow(h);
                }
            }
        }
        drag
    }
    pub unsafe fn track(&self, p: POINT) {
        if !self.image.is_null() {
            SetWindowPos(
                self.image,
                HWND_TOPMOST,
                p.x - self.radius,
                p.y - self.radius,
                0,
                0,
                SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW,
            );
        }
    }
}
impl Drop for Drag {
    fn drop(&mut self) {
        unsafe {
            RemovePropW(self.source, DRAG);
            if !self.image.is_null() {
                DestroyWindow(self.image);
            }
        }
    }
}

pub unsafe fn request(views: &[View], panels: &mut Panels, key: &str, p: POINT) -> bool {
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
    let index = if on_popup || on_button {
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
    if panels.flyouts.move_tray(&panels.start, id, index) {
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
    fn wire_format_matches_wpf() {
        let p = unpack(((-928i64 << 32) | (-2251i32 as u32 as i64)) as isize);
        assert_eq!((p.x, p.y), (-2251, -928));
        assert_eq!(id("tray:player:7"), 3735129547);
    }
}

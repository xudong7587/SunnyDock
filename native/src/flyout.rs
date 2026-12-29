//! Input timing belongs to the dock, popup lifetime to the WPF host.
//! The host watches its own bounds once the pointer leaves the source tile.
use super::*;
const DELAY: Duration = Duration::from_secs(1);
const MESSAGE: u32 = WM_APP + 0x500;
#[derive(Copy, Clone, PartialEq, Eq, Debug)]
struct Target {
    view: usize,
    kind: u32,
}
#[derive(Copy, Clone)]
struct Anchor {
    target: Target,
    x: i32,
    y: i32,
}
impl Anchor {
    fn at(v: &View, i: usize, kind: u32) -> Self {
        let l = &v.layout;
        Self {
            target: Target {
                view: v.h as usize,
                kind,
            },
            x: l.center(i),
            y: l.top().min(l.y + l.tiles[i].y.floor() as i32),
        }
    }
    fn hit(v: &View, p: POINT) -> Option<Self> {
        if v.hidden {
            return None;
        }
        let i = v.layout.hit(p)?;
        let kind = match v.layout.tiles[i].key.as_str() {
            "control" => 1,
            "up" => 2,
            "cw" => 3,
            _ => return None,
        };
        Some(Self::at(v, i, kind))
    }
}

#[derive(Default)]
struct Dwell {
    over: Option<Target>,
    deadline: Option<Instant>,
}
impl Dwell {
    fn enter(&mut self, next: Option<Target>, now: Instant) -> bool {
        if next == self.over {
            return false;
        }
        self.over = next;
        self.deadline = next.map(|_| now + DELAY);
        true
    }
    fn click(&mut self, target: Target) {
        self.over = Some(target);
        // A second click closes the panel. Don't immediately re-open it.
        self.deadline = None;
    }
    fn due(&mut self, now: Instant) -> bool {
        if !self.deadline.is_some_and(|t| now >= t) {
            return false;
        }
        self.deadline = None;
        true
    }
}
#[derive(Default)]
pub struct Flyouts {
    port: usize,
    dwell: Dwell,
    auto: Option<Target>,
    pending: Option<(Anchor, Instant)>,
}
impl Flyouts {
    unsafe fn connect(&mut self, host: &menu::Menu) -> bool {
        let Some(pid) = host.pid() else {
            self.port = 0;
            return false;
        };
        let mut owner = 0;
        if self.port != 0
            && GetWindowThreadProcessId(self.port as HWND, &mut owner) != 0
            && owner == pid
        {
            return true;
        }
        self.port = 0;
        let h = FindWindowExW(
            HWND_MESSAGE,
            null_mut(),
            null(),
            wide(&format!("SunnyDock.Native.Panels.{pid}")).as_ptr(),
        );
        if h.is_null() || GetWindowThreadProcessId(h, &mut owner) == 0 || owner != pid {
            return false;
        }
        self.port = h as usize;
        self.send(9, None)
    }
    unsafe fn send(&self, op: u32, anchor: Option<Anchor>) -> bool {
        let (x, y) = anchor.map_or((0, 0), |a| (a.x, a.y));
        self.port != 0 && PostMessageW(self.port as HWND, MESSAGE + op, x as usize, y as isize) != 0
    }
    pub unsafe fn tray_drag(&self) -> usize {
        if self.port == 0 {
            return 0;
        }
        GetPropW(self.port as HWND, windows_sys::w!("SunnyDock.Panel.Drag")) as usize
    }
    pub unsafe fn tray_popup(&self) -> Option<RECT> {
        let port = self.port as HWND;
        if port.is_null() || GetPropW(port, windows_sys::w!("SunnyDock.Panel.Kind")) as usize != 2 {
            return None;
        }
        let window = GetPropW(port, windows_sys::w!("SunnyDock.Panel.Hwnd")) as HWND;
        let mut rect = zeroed();
        (IsWindowVisible(window) != 0 && GetWindowRect(window, &mut rect) != 0).then_some(rect)
    }
    pub unsafe fn accept_drop(&mut self, host: &menu::Menu, token: usize, slot: isize) {
        if (1..=i32::MAX as usize).contains(&token)
            && self.connect(host)
            && self.tray_drag() == token
        {
            PostMessageW(self.port as HWND, MESSAGE + 12, token, slot);
        }
    }
    pub unsafe fn move_tray(&mut self, host: &menu::Menu, id: u32, slot: isize) -> bool {
        self.connect(host) && PostMessageW(self.port as HWND, MESSAGE + 13, id as usize, slot) != 0
    }
    // A result must never create, activate or reopen a panel.
    pub unsafe fn quota_result(&self, host: &menu::Menu, id: usize, code: isize) {
        let port = self.port as HWND;
        let mut owner = 0;
        if !port.is_null()
            && GetWindowThreadProcessId(port, &mut owner) != 0
            && host.pid() == Some(owner)
        {
            PostMessageW(port, MESSAGE + 11, id, code);
        }
    }
    pub fn close(&mut self, host: &menu::Menu) {
        self.pending = None;
        self.auto = None;
        self.dwell.deadline = None;
        unsafe {
            if self.connect(host) {
                self.send(0, None);
            }
        }
    }
    pub fn click(&mut self, host: &mut menu::Menu, v: &View, i: usize, kind: u32) {
        let a = Anchor::at(v, i, kind);
        self.dwell.click(a.target);
        self.auto = None;
        host.ensure_host(v);
        if self
            .pending
            .is_some_and(|(prev, _)| prev.target == a.target)
        {
            self.pending = None;
            return;
        }
        self.pending = Some((a, Instant::now() + Duration::from_secs(6)));
        unsafe { self.maintain(host, Instant::now()) }
    }
    pub unsafe fn maintain(&mut self, host: &menu::Menu, now: Instant) {
        if self.pending.is_some_and(|(_, until)| now >= until) {
            self.pending = None;
        }
        if self.connect(host) {
            if let Some((a, _)) = self.pending {
                if let Some(pid) = host.pid() {
                    AllowSetForegroundWindow(pid);
                }
                if self.send(a.target.kind, Some(a)) {
                    self.pending = None;
                }
            }
        }
    }
    pub unsafe fn update(&mut self, host: &menu::Menu, views: &[View], p: POINT, now: Instant) {
        if self.pending.is_some() {
            self.maintain(host, now);
        }
        let anchor = views.iter().find_map(|v| Anchor::hit(v, p));
        let next = anchor.map(|a| a.target);
        let prev = self.dwell.over;
        if self.dwell.enter(next, now) && self.auto.is_some() && self.connect(host) {
            if prev == self.auto {
                self.send(7, None);
            }
            if next == self.auto {
                self.send(8, None);
            }
        }
        if self.dwell.due(now) && self.pending.is_none() {
            let Some(a) = anchor else {
                return;
            };
            if !self.connect(host) {
                self.dwell.deadline = Some(now + Duration::from_millis(145));
                return;
            }
            let port = self.port as HWND;
            let open = GetPropW(port, windows_sys::w!("SunnyDock.Panel.Kind")) as usize;
            if open != 0 && GetPropW(port, windows_sys::w!("SunnyDock.Panel.Hover")).is_null() {
                return;
            }
            if self.send(a.target.kind + 3, Some(a)) {
                self.auto = Some(a.target);
            }
        }
    }
    pub fn interval(&self, now: Instant, period: Duration) -> Duration {
        if self.pending.is_some() {
            return period.min(Duration::from_millis(30));
        }
        self.dwell
            .deadline
            .map_or(period, |t| period.min(t.saturating_duration_since(now)))
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn dwell_is_continuous_and_single_shot_per_monitor() {
        let now = Instant::now();
        let a = Target { view: 1, kind: 2 };
        let mut d = Dwell::default();
        assert!(d.enter(Some(a), now));
        assert!(!d.enter(Some(a), now + Duration::from_millis(600)));
        assert!(!d.due(now + Duration::from_millis(999)));
        assert!(d.due(now + DELAY));
        assert!(!d.due(now + DELAY + DELAY));
        assert!(d.enter(Some(Target { view: 2, ..a }), now + DELAY + DELAY));
        assert!(d.enter(None, now + DELAY + DELAY));
        assert!(!d.due(now + DELAY * 4));
    }
    #[test]
    fn click_suppresses_dwell_until_pointer_leaves() {
        let now = Instant::now();
        let a = Target { view: 3, kind: 1 };
        let mut d = Dwell::default();
        d.enter(Some(a), now);
        d.click(a);
        d.click(a);
        assert!(!d.enter(Some(a), now + DELAY));
        assert!(!d.due(now + DELAY * 2));
        d.enter(None, now + DELAY * 2);
        d.enter(Some(a), now + DELAY * 2);
        assert!(d.due(now + DELAY * 3));
    }
}

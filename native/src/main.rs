#![windows_subsystem = "windows"]
mod apps;
mod backdrop;
mod flyout;
mod frame;
mod glass;
mod layout;
mod menu;
mod preview;
mod quota;
mod render;
mod sampling;
mod shell;
mod start;
mod tray_drag;
use apps::App;
use layout::*;
use serde_json::Value;
use shell::*;
use std::{
    env, fs,
    mem::{size_of, zeroed},
    os::windows::process::CommandExt,
    path::{Path, PathBuf},
    process::{Child, Command},
    ptr::{null, null_mut},
    sync::{
        atomic::{AtomicU32, Ordering},
        mpsc, Arc,
    },
    time::{Duration, Instant},
};
use windows_sys::Win32::{
    Foundation::*,
    Graphics::Gdi::*,
    System::{LibraryLoader::GetModuleHandleW, SystemInformation::GetLocalTime, Threading::*},
    UI::{HiDpi::*, Input::KeyboardAndMouse::*, Shell::*, WindowsAndMessaging::*},
};

#[derive(Clone, Default)]
pub struct Tile {
    pub key: String,
    pub art: Option<PathBuf>,
    pub fallback: Option<Arc<Vec<u8>>>,
    pub label: String,
    pub running: bool,
    pub active: bool,
    pub x: f32,
    pub y: f32,
    pub size: f32,
}
#[derive(Clone, Default)]
pub struct Prefs {
    pub white: bool,
    pub material: glass::Material,
    pub icon_size: u8,
    pub clock: i32,
    pub date: i32,
    pub quota: Option<u8>,
    pub reset: String,
    pub divider: Option<f32>,
    pub frames: bool,
    pub quota_style: i32,
}
fn wide(v: &str) -> Vec<u16> {
    v.encode_utf16().chain(Some(0)).collect()
}
fn local_now() -> chrono::DateTime<chrono::Utc> {
    use chrono::TimeZone;
    let mut t: SYSTEMTIME = unsafe { zeroed() };
    unsafe { GetLocalTime(&mut t) };
    chrono::Utc
        .with_ymd_and_hms(
            t.wYear as i32,
            t.wMonth as _,
            t.wDay as _,
            t.wHour as _,
            t.wMinute as _,
            t.wSecond as _,
        )
        .single()
        .unwrap_or_default()
}
fn json(path: PathBuf) -> Option<Value> {
    serde_json::from_str(
        fs::read_to_string(path)
            .ok()?
            .trim_start_matches('\u{feff}'),
    )
    .ok()
}
fn tools() -> Command {
    let mut c = Command::new(
        env::current_exe()
            .unwrap()
            .with_file_name("SunnyDock.Tools.exe"),
    );
    c.creation_flags(CREATE_NO_WINDOW);
    c
}
fn profile() -> PathBuf {
    PathBuf::from(env::var_os("LOCALAPPDATA").unwrap()).join("SunnyDock")
}

struct View {
    s: Screen,
    h: HWND,
    layout: Layout,
    surf: Surface,
    r: render::Renderer,
    spacer: Spacer,
    hidden: bool,
    hover: Option<i32>,
    moving: bool,
    dirty: bool,
    last: Instant,
    hz: u32,
}
impl View {
    unsafe fn new(s: Screen, m: &Model) -> Option<Self> {
        let layout = Layout::new(m, &s);
        let surf = Surface::new(layout.w, layout.h)?;
        let h = window(false);
        if h.is_null() {
            return None;
        }
        Some(Self {
            hz: frame::refresh(&s),
            s,
            h,
            layout,
            surf,
            r: render::Renderer::new(),
            spacer: Spacer::default(),
            hidden: true,
            hover: None,
            moving: false,
            dirty: true,
            last: Instant::now(),
        })
    }
    unsafe fn update(&mut self, m: &Model) -> bool {
        let mut l = Layout::new(m, &self.s);
        if self.r.returned.as_ref().is_some_and(|key| {
            !self.layout.tiles.iter().any(|t| t.key == *key)
                && l.tiles.iter().any(|t| t.key == *key)
        }) {
            // The same tray item was already pinned back.
            self.r.returned = None;
        }
        if self
            .layout
            .tiles
            .iter()
            .map(|t| &t.key)
            .ne(l.tiles.iter().map(|t| &t.key))
        {
            self.r.drag.reset_slots();
        }
        let mut animate: BOOL = 1;
        SystemParametersInfoW(
            SPI_GETCLIENTAREAANIMATION,
            0,
            (&mut animate as *mut BOOL).cast(),
            0,
        );
        self.moving = l.inherit(&self.layout, self.hover, !self.hidden && animate != 0);
        self.layout = l;
        self.dirty = true;
        true
    }
    unsafe fn draw(&mut self, smoke: bool) -> bool {
        let l = &self.layout;
        // The transition may keep the union of old and new bounds until
        // the final frame. Resize only when submitting the new bounds.
        if l.w != self.surf.w || l.h != self.surf.h {
            let Some(s) = Surface::new(l.w, l.h) else {
                return false;
            };
            self.surf = s;
        }
        let frame = self
            .r
            .paint_motion(l.w as _, l.h as _, l.board, &l.tiles, &l.prefs, &l.exits);
        self.dirty = false;
        if smoke && !self.hidden {
            return true;
        }
        let ok = self.surf.submit(self.h, l.x, l.y, frame);
        if smoke && ok {
            frame::live_frame(l.prefs.material, frame);
        }
        ok
    }
    unsafe fn tick(
        &mut self,
        p: POINT,
        now: Instant,
        second: bool,
        day: bool,
        smoke: bool,
    ) -> bool {
        if self.hidden && !smoke {
            return true;
        }
        let l = &mut self.layout;
        let over = if !smoke && l.hit(p).is_some() {
            Some(p.x)
        } else {
            None
        };
        let dt = now
            .duration_since(self.last)
            .as_secs_f32()
            .clamp(0.001, 0.032);
        if over != self.hover || self.moving {
            self.moving = l.step(over, dt);
            self.hover = over;
            self.dirty = true;
        }
        if self.r.drag.step(dt) {
            self.moving = true;
            self.dirty = true;
        }
        self.last = now;
        if second
            && l.tiles
                .iter()
                .any(|t| t.key == "clock" || (day && t.key == "date"))
        {
            self.dirty = true
        }
        !self.dirty || self.draw(smoke)
    }
    unsafe fn reveal(&mut self) {
        let full = self.s.full_screen();
        if self.hidden != full {
            self.hidden = full;
            if full {
                ShowWindow(self.h, SW_HIDE);
            } else {
                self.dirty = true;
                SetWindowPos(
                    self.h,
                    HWND_TOPMOST,
                    0,
                    0,
                    0,
                    0,
                    SWP_NOACTIVATE | SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW,
                );
            }
        }
        self.spacer.reserve(&self.s, self.layout.height);
    }
    fn snapshot(&mut self) {
        let l = &self.layout;
        let bytes = self
            .r
            .paint(l.w as _, l.h as _, l.board, &l.tiles, &l.prefs);
        let mut rgba = bytes.to_vec();
        for pixel in rgba.chunks_exact_mut(4) {
            pixel.swap(0, 2);
            let a = pixel[3] as u32;
            if a > 0 {
                for c in &mut pixel[..3] {
                    *c = ((*c as u32 * 255 + a / 2) / a).min(255) as u8;
                }
            }
        }
        if let Ok(f) = fs::File::create(
            env::current_exe()
                .unwrap()
                .with_file_name("native-preview.png"),
        ) {
            let mut encoder = png::Encoder::new(f, l.w as u32, l.h as u32);
            encoder.set_color(png::ColorType::Rgba);
            encoder.set_depth(png::BitDepth::Eight);
            if let Ok(mut w) = encoder.write_header() {
                let _ = w.write_image_data(&rgba);
            }
        }
    }
}
impl Drop for View {
    fn drop(&mut self) {
        unsafe {
            DeregisterShellHookWindow(self.h);
            DestroyWindow(self.h);
        }
    }
}

fn running(c: &mut Option<Child>) -> bool {
    if let Some(child) = c.as_mut() {
        if let Ok(None) = child.try_wait() {
            return true;
        }
    }
    *c = None;
    false
}
#[derive(Default)]
struct Panels {
    start: menu::Menu,
    flyouts: flyout::Flyouts,
    editor: Option<Child>,
    tray: Option<Child>,
}
unsafe extern "system" fn activate_panel(h: HWND, l: LPARAM) -> BOOL {
    let mut pid = 0;
    GetWindowThreadProcessId(h, &mut pid);
    if pid == l as u32
        && IsWindowVisible(h) != 0
        && GetWindowLongW(h, GWL_EXSTYLE) as u32 & WS_EX_TOOLWINDOW == 0
    {
        if IsIconic(h) != 0 {
            ShowWindowAsync(h, SW_RESTORE);
        }
        SetForegroundWindow(h);
        return 0;
    }
    1
}
impl Panels {
    fn open(&mut self, kind: &str, v: &View, i: usize) {
        if kind == "start" {
            self.flyouts.close(&self.start);
            self.start.toggle(v);
            return;
        }
        let op = match kind {
            "quick" => 1,
            "tray" => 2,
            "usage" => 3,
            _ => 0,
        };
        if op != 0 {
            self.flyouts.click(&mut self.start, v, i, op);
            return;
        }
        let c = &mut self.editor;
        if running(c) {
            if let Some(child) = c {
                unsafe {
                    AllowSetForegroundWindow(child.id());
                    let ev = OpenEventW(
                        EVENT_MODIFY_STATE,
                        0,
                        wide(&format!(
                            "Local\\SunnyDock.Native.Tab.{}.{}",
                            child.id(),
                            kind
                        ))
                        .as_ptr(),
                    );
                    if !ev.is_null() {
                        SetEvent(ev);
                        CloseHandle(ev);
                    } else {
                        EnumWindows(Some(activate_panel), child.id() as _);
                    }
                }
            }
            return;
        }
        let l = &v.layout;
        *c = tools()
            .args([
                "/nativePanel",
                kind,
                &v.s.device,
                &l.center(i).to_string(),
                &l.top().to_string(),
            ])
            .spawn()
            .ok();
        if let Some(child) = c {
            unsafe {
                AllowSetForegroundWindow(child.id());
            }
        }
    }
    fn press(&mut self, m: &Model, v: &View, i: usize, right: bool) {
        if let Some(a) = m.app(i) {
            if a.own_settings && a.windows.is_empty() {
                self.open("settings", v, i);
            } else {
                apps::activate(a);
            }
            return;
        }
        let key = &m.tiles[i].key;
        let kind = match key.as_str() {
            "win" => "start",
            "up" => "tray",
            "control" => "quick",
            "cw" => "usage",
            "clock" | "date" => {
                // Queue the real system clock action even during cold start.
                self.flyouts
                    .click(&mut self.start, v, i, if key == "date" { 15 } else { 14 });
                return;
            }
            k if k.starts_with("tray:") => {
                let _ = tools()
                    .args(["/nativeTrayClick", k, if right { "right" } else { "left" }])
                    .spawn();
                return;
            }
            _ => return,
        };
        self.open(kind, v, i)
    }
    unsafe fn menu(&mut self, v: &View, m: &Model, hit: Option<usize>, p: POINT) {
        let menu = CreatePopupMenu();
        if menu.is_null() {
            return;
        }
        let app = hit.and_then(|i| m.app(i));
        let item = |id: usize, label: &str| {
            AppendMenuW(menu, MF_STRING, id, wide(label).as_ptr());
        };
        if let Some(a) = app {
            item(1, "打开新窗口");
            item(
                2,
                if a.pinned {
                    "取消固定"
                } else {
                    "固定到 Dock"
                },
            );
            if !a.windows.is_empty() {
                item(3, "关闭窗口");
            }
            AppendMenuW(menu, MF_SEPARATOR, 0, null());
        }
        if hit.is_some_and(|i| m.tiles[i].key == "cw") {
            item(8, "Codex 用量设置");
        }
        item(4, "SunnyDock 设置");
        item(5, "主题工作室");
        item(6, "快速设置");
        AppendMenuW(menu, MF_SEPARATOR, 0, null());
        item(7, "退出并恢复系统任务栏");
        SetForegroundWindow(v.h);
        let action = TrackPopupMenu(
            menu,
            TPM_RETURNCMD | TPM_RIGHTBUTTON | TPM_BOTTOMALIGN,
            p.x,
            p.y,
            0,
            v.h,
            null(),
        );
        DestroyMenu(menu);
        PostMessageW(v.h, WM_NULL, 0, 0);
        match action {
            1 => {
                if let Some(a) = app {
                    if a.own_settings {
                        self.open("settings", v, 0);
                    } else {
                        apps::launch(a)
                    }
                }
            }
            2 => {
                if let Some(a) = app {
                    apps::pin(a, &profile())
                }
            }
            3 => {
                if let Some(&h) =
                    app.and_then(|a| a.windows.first().filter(|&&h| a.valid_window(h)))
                {
                    PostMessageW(h as HWND, WM_CLOSE, 0, 0);
                }
            }
            4 => self.open("settings", v, 0),
            5 => self.open("studio", v, 0),
            6 => self.open(
                "quick",
                v,
                m.tiles
                    .iter()
                    .position(|t| t.key == "control")
                    .or(hit)
                    .unwrap_or(0),
            ),
            8 => self.open("quota", v, 0),
            7 => PostQuitMessage(0),
            _ => (),
        }
    }
}

fn initial_config(dir: &Path) -> Value {
    if let Some(c) = json(dir.join("glass.json")) {
        return c;
    }
    // Match Looks.NewDesign immediately, before the first settings save.
    let art = json(dir.join("icons/index.json")).unwrap_or_else(|| serde_json::json!({}));
    serde_json::json!({
        "mode":0,"scale":163,"iconSize":42,"spacing":8,"bottomGap":4,
        "primaryOnly":true,"whiteDivider":true,"clock":2,"date":2,"frames":true,
        "styles":[{"opacity":8,"frost":0,"highlight":33,"shadow":12,"refraction":10,"radius":15},
                  {"opacity":56,"frost":84,"highlight":52,"shadow":36,"refraction":20,"radius":15},
                  {"opacity":30,"frost":48,"highlight":68,"shadow":42,"refraction":52,"radius":15}],
        "widgetThemes":{"up":false,"control":false,"clock":false,"date":false},
        "rightOrder":["up","control","cw","clock","date"],"art":art,"order":[],
        "manualWidgetGlass":true,
        "widgetGlass":{"opacity":32,"frost":0,"highlight":33,"shadow":12,"refraction":10,"radius":15},
        "quotaStyle":0,"hiddenWidgets":[],"pinnedTray":[]
    })
}
fn scan(
    profile: PathBuf,
    smoke: bool,
    refresh: Arc<AtomicU32>,
) -> (mpsc::Receiver<(Instant, Model)>, mpsc::SyncSender<()>) {
    let ui = unsafe { GetCurrentThreadId() };
    let (wake, events) = mpsc::sync_channel(1);
    let (tx, rx) = mpsc::sync_channel(1);
    std::thread::spawn(move || {
        let mut scanner = apps::Scanner::new();
        let mut quota = quota::Refresh::new(Instant::now());
        let mut c = initial_config(&profile);
        let mut ink = vec![];
        loop {
            let started = Instant::now();
            if let Some(v) = json(profile.join("glass.json")) {
                c = v
            }
            let apps = scanner.scan(&profile, &c);
            let mut model = Model::new(&profile, c.clone(), apps);
            if !smoke {
                let request = refresh.swap(0, Ordering::Relaxed);
                if let Some((id, code)) = quota.tick(&model, Instant::now(), request) {
                    unsafe {
                        PostThreadMessageW(ui, WM_APP + 28, id as usize, code as isize);
                    }
                }
            }
            model.contrast(&ink);
            ink.clone_from(&model.ink);
            if tx.send((started, model)).is_err() {
                break;
            }
            unsafe {
                PostThreadMessageW(ui, WM_APP + 26, 0, 0);
            }
            match events.recv_timeout(Duration::from_millis(1300)) {
                Err(mpsc::RecvTimeoutError::Disconnected) => break,
                Err(mpsc::RecvTimeoutError::Timeout) => (),
                Ok(()) => {
                    // Closing a group often produces a burst of shell events.
                    std::thread::sleep(Duration::from_millis(24));
                    let _ = events.try_recv();
                }
            }
        }
    });
    (rx, wake)
}
struct Hover {
    anchor: Option<(usize, usize)>,
    since: Instant,
    inside: Instant,
    shelf: Option<preview::Shelf>,
    shown: bool,
}
impl Hover {
    fn new() -> Self {
        Self {
            anchor: None,
            since: Instant::now(),
            inside: Instant::now(),
            shelf: None,
            shown: false,
        }
    }
    fn update(&mut self, views: &[View], m: &Model, p: POINT, now: Instant) {
        if self.shelf.as_ref().is_some_and(|s| s.contains(p.x, p.y)) {
            self.inside = now;
            return;
        }
        let hit = views
            .iter()
            .enumerate()
            .filter(|(_, v)| !v.hidden)
            .find_map(|(n, v)| v.layout.hit(p).map(|i| (n, i)));
        if hit.is_none()
            && self.shelf.is_some()
            && now.duration_since(self.inside) < Duration::from_millis(360)
        {
            return;
        }
        if self.anchor != hit {
            *self = Self::new();
            self.anchor = hit;
        }
        if let Some((n, i)) = hit {
            self.inside = now;
            if !self.shown && now.duration_since(self.since) >= Duration::from_millis(350) {
                self.shown = true;
                if let Some(a) = m.app(i).filter(|a| !a.windows.is_empty()) {
                    let v = &views[n];
                    let l = &v.layout;
                    let top = l.top().min(l.y + l.tiles[i].y as i32);
                    self.shelf = preview::Shelf::new(
                        &a.windows
                            .iter()
                            .copied()
                            .filter(|h| a.valid_window(*h))
                            .collect::<Vec<_>>(),
                        l.center(i),
                        top,
                        v.s.l,
                        v.s.l + v.s.w,
                        v.s.dpi,
                    );
                }
            }
        }
    }
}
struct Recovery {
    _guard: Option<Child>,
}
impl Drop for Recovery {
    fn drop(&mut self) {
        if self._guard.is_some() {
            unsafe {
                bars(std::process::id(), false, false);
            }
        }
    }
}

// The file is written once, on release. Reflect that exact permutation
// immediately, without waiting for a window scan or restarting hover motion.
fn commit_app(m: &mut Model, views: &mut [View], from: usize, to: usize, dir: &Path) -> bool {
    if from == to
        || m.app(from).is_none()
        || m.app(to).is_none()
        || !apps::move_app(&m.apps, from - 1, to - 1, dir)
    {
        return false;
    }
    let app = m.apps.remove(from - 1);
    m.apps.insert(to - 1, app);
    let tile = m.tiles.remove(from);
    m.tiles.insert(to, tile);
    for v in views {
        v.r.drag.commit(from, to);
        v.layout.commit_app(from, to);
        v.dirty = true;
        v.moving = true;
    }
    true
}

unsafe fn run(smoke: bool, stop: HANDLE, start: HANDLE, settings: HANDLE) -> bool {
    if !register() {
        return false;
    }
    let mut recovery = Recovery { _guard: None };
    let dir = profile();
    // Shell changes and manual refreshes share a coalescing wake-up. Keep the
    // refresh ticket separately so a burst of window events cannot drop it.
    let refresh = Arc::new(AtomicU32::new(0));
    let (rx, wake) = scan(dir.clone(), smoke, refresh.clone());
    let mut last_ticket = (None, 0);
    let shell_event = RegisterWindowMessageW(windows_sys::w!("SHELLHOOK"));
    let mut m = rx
        .recv_timeout(Duration::from_millis(2200))
        .map(|(_, m)| m)
        .unwrap_or_else(|_| Model::new(&dir, initial_config(&dir), vec![]));
    let mut order_saved = None;
    let mut views: Vec<_> = screens(m.primary)
        .into_iter()
        .map(|s| View::new(s, &m))
        .collect::<Option<Vec<_>>>()
        .unwrap_or_default();
    if views.is_empty() || views.iter_mut().any(|v| !v.draw(smoke)) {
        return false;
    }
    if smoke {
        if env::var_os("SUNNYDOCK_LIVE_TEST").is_none() {
            views[0].snapshot();
        } else {
            for v in &mut views {
                frame::sample_fixture(v);
            }
        }
    } else {
        recovery._guard = guard();
        if recovery._guard.is_none() {
            return false;
        }
        RegisterShellHookWindow(views[0].h);
        start::install();
        if RegisterHotKey(
            null_mut(),
            1,
            MOD_CONTROL | MOD_ALT | MOD_NOREPEAT,
            VK_F12 as u32,
        ) == 0
        {
            return false;
        }
        for v in &mut views {
            v.reveal();
        }

        bars(std::process::id(), true, m.primary);
    }
    let mut msg: MSG = zeroed();
    let mut point: POINT = zeroed();
    let began = Instant::now();
    let mut second = local_now().timestamp();
    let mut next_check = began;
    let mut next_tray = began + Duration::from_secs(1);
    let mut hover = Hover::new();
    let mut press: Option<(usize, usize, POINT)> = None;
    let mut dragging: Option<tray_drag::Drag> = None;
    let mut move_expiry: Option<Instant> = None;
    let mut panels = Panels::default();
    let mut fast = false;
    let mut preview = None;
    let mut sampler = sampling::Sampler::new();
    let Some(mut ticker) = frame::Clock::new() else {
        return false;
    };
    loop {
        if !ticker.next(&mut msg) {
            return false;
        }
        if msg.message == WM_QUIT {
            return true;
        }
        let now = Instant::now();
        if !smoke && (msg.message == WM_HOTKEY || WaitForSingleObject(stop, 0) == WAIT_OBJECT_0) {
            break;
        }
        GetCursorPos(&mut point);
        let p = if (WM_MOUSEFIRST..=WM_MOUSELAST).contains(&msg.message) {
            msg.pt
        } else {
            point
        };
        if msg.message == glass::PREVIEW {
            // Coalesce edits if the renderer is catching up after a stall.
            let mut newest = None;
            loop {
                if let Some(change) = glass::Preview::decode(msg.wParam, msg.lParam, now) {
                    newest = Some(change);
                }
                if PeekMessageW(
                    &mut msg,
                    null_mut(),
                    glass::PREVIEW,
                    glass::PREVIEW,
                    PM_REMOVE,
                ) == 0
                {
                    break;
                }
                if msg.message == WM_QUIT {
                    return true;
                }
            }
            if let Some(change) = newest {
                preview = Some(change);
                if m.prefs.material != change.value {
                    m.prefs.material = change.value;
                    for v in &mut views {
                        v.layout.prefs.material = change.value;
                        v.dirty = true;
                    }
                    if !ticker.arm(None) {
                        return false;
                    }
                }
            }
            continue;
        }
        if shell_event != 0 && msg.message == shell_event && !smoke {
            if msg.wParam as u32 == HSHELL_WINDOWDESTROYED
                && m.apps.iter().any(|a| a.windows.contains(&msg.lParam))
            {
                let _ = wake.try_send(());
            }
            continue;
        }
        if msg.message == WM_APP + 26 {
            if !fast && !ticker.arm(None) {
                return false;
            }
            continue;
        }
        if msg.message == WM_APP + 27 && !smoke {
            let ticket = (panels.start.pid(), msg.wParam);
            if (1..=i32::MAX as usize).contains(&msg.wParam)
                && msg.lParam == 0
                && ticket.0.is_some()
                && ticket != last_ticket
                && views.iter().any(|v| v.h == msg.hwnd)
            {
                last_ticket = ticket;
                refresh.store(msg.wParam as u32, Ordering::Relaxed);
                let _ = wake.try_send(());
            }
            continue;
        }
        if msg.message == WM_APP + 28 && !smoke && msg.hwnd.is_null() {
            if (panels.start.pid(), msg.wParam) == last_ticket && msg.wParam != 0 {
                panels
                    .flyouts
                    .quota_result(&panels.start, msg.wParam, msg.lParam);
            }
            continue;
        }
        if msg.message == WM_APP + 29 && !smoke {
            if views.iter().any(|v| v.h == msg.hwnd) {
                let release = tray_drag::unpack(msg.lParam);
                let slot = tray_drag::slot(&views, release);
                panels
                    .flyouts
                    .accept_drop(&panels.start, msg.wParam, slot, release);
            }
            continue;
        }
        if msg.message == WM_APP + 30 && !smoke {
            if views.iter().any(|v| v.h == msg.hwnd) {
                let _ = wake.try_send(());
            }
            continue;
        }
        if msg.message == WM_APP + 24 && !smoke {
            let menu = msg.wParam as HWND;
            let mut pid = 0;
            if GetWindowThreadProcessId(menu, &mut pid) != 0
                && Some(pid) == panels.start.pid()
                && IsWindowVisible(menu) != 0
            {
                // Reassert the layered dock once after Start has activated,
                // keeping keyboard focus and text input in the Start menu.
                for v in views.iter().filter(|v| !v.hidden) {
                    SetWindowPos(
                        v.h,
                        HWND_TOPMOST,
                        0,
                        0,
                        0,
                        0,
                        SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER,
                    );
                }
            }
            continue;
        }
        if msg.message == WM_APP + 25 && !smoke {
            panels.open("quota", &views[0], 0);
            continue;
        }
        if msg.message == WM_APP + 21 && !smoke {
            let target = views
                .iter()
                .find(|v| !v.hidden && v.layout.hit(p).is_some())
                .or_else(|| views.iter().find(|v| !v.hidden));
            if let Some(v) = target {
                panels.open("start", v, 0);
            }
            continue;
        }
        if msg.message == 0x02a3 && !fast {
            if !ticker.arm(None) {
                return false;
            }
            fast = true;
        }
        if msg.message == WM_APP + 17 {
            next_check = now;
        }
        let tick = msg.message == WM_APP + 22;
        let mut tracking_drag = false;
        if let Some((n, i, down)) = press {
            let v = &views[n];
            if GetCapture() != v.h {
                panels.flyouts.end_tray_preview(&panels.start, false);
                press = None;
                dragging = None;
            } else if (tick
                || (v.h == msg.hwnd && matches!(msg.message, WM_MOUSEMOVE | WM_LBUTTONUP)))
                && (m.app(i).is_some() || m.tiles[i].key.starts_with("tray:"))
            {
                tracking_drag = true;
                let tray = m.tiles[i].key.starts_with("tray:");
                let p = if msg.message == WM_MOUSEMOVE {
                    point
                } else {
                    p
                };
                let moved = dragging.is_some() || tray_drag::beyond(v, down, p);
                let cancel = GetAsyncKeyState(VK_ESCAPE as i32) < 0 || v.hidden;
                let release = msg.message == WM_LBUTTONUP
                    || (tick
                        && !tray_drag::primary_down()
                        && PeekMessageW(
                            &mut zeroed(),
                            v.h,
                            WM_LBUTTONUP,
                            WM_LBUTTONUP,
                            PM_NOREMOVE,
                        ) == 0);
                if cancel || (release && (moved || tick)) {
                    let mut returned = false;
                    if !cancel && moved && tray {
                        let to_popup = tray_drag::returning(&views, &panels, p);
                        if tray_drag::request(&views, &mut panels, &m.tiles[i].key, p) {
                            returned = to_popup;
                            // The helper saves tray placement asynchronously.
                            // Keep the returned icon in the panel, avoiding a
                            // flash and an extra exit animation on the Dock.
                            for view in &mut views {
                                view.r.returned = returned.then(|| m.tiles[i].key.clone());
                                view.dirty = true;
                            }
                            move_expiry = Some(now + Duration::from_secs(2));
                        }
                    } else if !cancel && moved {
                        let last = dragging.as_ref().and_then(|d| d.target);
                        if let Some((_, to)) = tray_drag::app_target(&views, p, last) {
                            if commit_app(&mut m, &mut views, i, to, &dir) {
                                order_saved = Some(Instant::now());
                                let _ = wake.try_send(());
                            }
                        }
                    }
                    panels.flyouts.end_tray_preview(&panels.start, returned);
                    dragging = None;
                    press = None;
                    ReleaseCapture();
                    if !tick {
                        if !ticker.arm(None) {
                            return false;
                        }
                        continue;
                    }
                } else if moved {
                    let drag =
                        dragging.get_or_insert_with(|| tray_drag::Drag::new(v, i, down, p, now));
                    if tray {
                        if tick {
                            panels.flyouts.preview_tray(&panels.start, &views, p, now);
                        }
                    } else {
                        drag.target = tray_drag::app_target(&views, p, drag.target);
                    }
                    drag.track(p, now, tray && panels.flyouts.tray_popup().is_some());
                }
            }
        }
        if tick {
            if move_expiry.is_some_and(|until| now >= until) {
                tray_drag::clear(views[0].h);
                for view in &mut views {
                    view.dirty |= view.r.returned.take().is_some();
                }
                move_expiry = None;
            }
            if smoke && now.duration_since(began).as_secs() >= 15 {
                break;
            }
            if !smoke && WaitForSingleObject(start, 0) == WAIT_OBJECT_0 {
                panels.open("start", &views[0], 0);
            }
            if !smoke && WaitForSingleObject(settings, 0) == WAIT_OBJECT_0 {
                panels.open("settings", &views[0], 0);
            }
            if press.is_none() {
                // A scan may have been queued before the press. Never undo a
                // completed drop for one frame while waiting for a fresh scan.
                if let Some((_, mut new)) = rx
                    .try_recv()
                    .ok()
                    .filter(|(t, _)| order_saved.is_none_or(|s| *t >= s))
                {
                    order_saved = None;
                    new.prefs.material =
                        glass::Preview::reconcile(&mut preview, new.prefs.material, now);
                    if new.prefs.material != m.prefs.material || !new.same(&m) {
                        if m.apps.len() != new.apps.len()
                            || m.apps.iter().zip(&new.apps).any(|(a, b)| {
                                a.key != b.key
                                    || a.windows != b.windows
                                    || a.window_owners != b.window_owners
                            })
                        {
                            hover = Hover::new();
                        }
                        if m.primary != new.primary {
                            next_check = now
                        }
                        m = new;
                        for v in &mut views {
                            if !v.update(&m) {
                                return false;
                            }
                        }
                    }
                }
            }
            if !smoke && now >= next_check {
                next_check = now + Duration::from_millis(850);
                if !running(&mut recovery._guard) {
                    bars(std::process::id(), false, false);
                    return false;
                }
                let displays = screens(m.primary);
                if !displays.is_empty() && displays.iter().ne(views.iter().map(|v| &v.s)) {
                    let next: Vec<_> = displays
                        .into_iter()
                        .map(|s| View::new(s, &m))
                        .collect::<Option<Vec<_>>>()
                        .unwrap_or_default();
                    if next.is_empty() {
                        return false;
                    }
                    panels.flyouts.close(&panels.start);
                    dragging = None;
                    views = next;
                    RegisterShellHookWindow(views[0].h);
                    hover = Hover::new();
                    press = None;
                    for v in &mut views {
                        if !v.draw(false) {
                            return false;
                        }
                    }
                }
                for v in &mut views {
                    v.reveal();
                }
                start::ENABLED.store(
                    views.iter().any(|v| !v.hidden) && panels.start.available(),
                    std::sync::atomic::Ordering::Relaxed,
                );
                bars(std::process::id(), true, m.primary);
                panels.start.maintain(&views[0]);
                panels.flyouts.maintain(&panels.start, now);
                if now >= next_tray && !running(&mut panels.tray) {
                    panels.tray = tools().arg("/nativeTray").spawn().ok();
                    next_tray = now + Duration::from_secs(45);
                }
            }
            if smoke && now.duration_since(began).as_secs() < 4 {
                for v in &mut views {
                    let l = &mut v.layout;
                    l.step(
                        Some(
                            l.x + (now.duration_since(began).as_secs_f32() % 1. * l.w as f32)
                                as i32,
                        ),
                        0.016,
                    );
                    v.moving = true;
                }
            }
            if !smoke {
                sampler.update(&mut views, now);
            }
            let t = local_now().timestamp();
            let changed = t != second;
            let day = t.div_euclid(86400) != second.div_euclid(86400);
            second = t;
            let inbound = !smoke && panels.flyouts.tray_drag() != 0;
            for (n, v) in views.iter_mut().enumerate() {
                let drag = dragging.as_ref();
                tray_drag::marker(v, p, inbound, drag.is_some_and(|d| d.tray));
                let mut held = None;
                let mut gap = None;
                if let (Some((source, i, _)), Some(d)) = (press, drag.filter(|d| d.visible())) {
                    let (target, slot) = d.target.unwrap_or((source, i));
                    if n == target {
                        held = Some(i);
                        gap = (!d.tray).then_some(slot);
                    }
                }
                v.dirty |=
                    v.r.drag
                        .set(inbound || drag.is_some(), held, gap, v.layout.tiles.len());
                if !v.tick(p, now, changed, day, smoke) {
                    return false;
                }
            }
            if !smoke && press.is_none() && !inbound {
                panels.flyouts.update(&panels.start, &views, p, now);
                hover.update(&views, &m, p, now)
            }
            let rate = views
                .iter()
                .filter(|v| v.moving && (!v.hidden || smoke))
                .map(|v| v.hz)
                .max();
            fast = rate.is_some();
            let period = rate.map_or(Duration::from_millis(145), |hz| {
                Duration::from_secs_f64(1. / hz as f64)
            });
            let period = if inbound || tracking_drag {
                period.min(Duration::from_millis(16))
            } else if press.is_none() {
                panels.flyouts.interval(now, period)
            } else {
                period
            };
            if !ticker.arm(Some(period)) {
                return false;
            }
            continue;
        }
        if !smoke && (WM_MOUSEFIRST..=WM_MOUSELAST).contains(&msg.message) {
            if let Some(shelf) = &hover.shelf {
                if shelf.contains(p.x, p.y) {
                    if matches!(
                        msg.message,
                        WM_LBUTTONDOWN | WM_RBUTTONDOWN | WM_MBUTTONDOWN | WM_XBUTTONDOWN
                    ) {
                        panels.flyouts.close(&panels.start);
                    }
                    if matches!(msg.message, WM_LBUTTONUP | WM_MBUTTONUP) {
                        shelf.click(p.x, p.y, msg.message == WM_MBUTTONUP);
                        hover = Hover::new();
                    }
                    continue;
                }
            }
            if let Some(n) = views.iter().position(|v| v.h == msg.hwnd) {
                let v = &mut views[n];
                let hit = v.layout.hit(p);
                // Panel buttons switch, pin or toggle on release. All other
                // presses, including the gap between tiles, dismiss a panel.
                if matches!(
                    msg.message,
                    WM_LBUTTONDOWN | WM_RBUTTONDOWN | WM_MBUTTONDOWN | WM_XBUTTONDOWN
                ) && !(msg.message == WM_LBUTTONDOWN
                    && hit.is_some_and(|i| {
                        matches!(v.layout.tiles[i].key.as_str(), "control" | "up" | "cw")
                            || (v.layout.tiles[i].key.starts_with("tray:")
                                && panels.flyouts.tray_popup().is_some())
                    }))
                {
                    panels.flyouts.close(&panels.start);
                }
                if msg.message == WM_RBUTTONDOWN
                    || msg.message == WM_MBUTTONDOWN
                    || msg.message == WM_LBUTTONDOWN && hit != Some(0)
                {
                    panels.start.dismiss();
                }
                match msg.message {
                    WM_MOUSEMOVE => {
                        let mut leave = TRACKMOUSEEVENT {
                            cbSize: size_of::<TRACKMOUSEEVENT>() as _,
                            dwFlags: TME_LEAVE,
                            hwndTrack: v.h,
                            dwHoverTime: 0,
                        };
                        TrackMouseEvent(&mut leave);
                        if !fast {
                            if !ticker.arm(None) {
                                return false;
                            }
                            fast = true;
                        }
                    }
                    WM_LBUTTONDOWN => {
                        hover = Hover::new();
                        if let Some(i) = hit {
                            press = Some((n, i, p));
                            SetCapture(v.h);
                            if (m.app(i).is_some() || m.tiles[i].key.starts_with("tray:"))
                                && !ticker.arm(None)
                            {
                                return false;
                            }
                        }
                    }
                    WM_LBUTTONUP => {
                        ReleaseCapture();
                        if let (Some((k, i, down)), Some(j)) = (press.take(), hit) {
                            if k == n
                                && i == j
                                && (p.x - down.x).abs() < 12
                                && (p.y - down.y).abs() < 12
                            {
                                if m.tiles[i].key.starts_with("tray:") {
                                    panels.flyouts.close(&panels.start);
                                }
                                panels.press(&m, v, i, false);
                            }
                        }
                    }
                    WM_MBUTTONUP => {
                        if let Some(app) = hit.and_then(|i| m.app(i)) {
                            if app.own_settings {
                                panels.open("settings", v, 0);
                            } else {
                                apps::launch(app)
                            }
                        }
                    }
                    WM_RBUTTONUP => {
                        hover = Hover::new();
                        match hit {
                            Some(i) if m.tiles[i].key.starts_with("tray:") => {
                                panels.press(&m, v, i, true)
                            }
                            _ => panels.menu(v, &m, hit, p),
                        }
                    }
                    _ => (),
                }
            }
        }
        TranslateMessage(&msg);
        DispatchMessageW(&msg);
        if press.is_some() && GetCapture().is_null() {
            press = None;
            dragging = None;
            panels.flyouts.end_tray_preview(&panels.start, false);
        }
    }
    true
}
fn main() {
    let args: Vec<_> = env::args().skip(1).collect();
    let mode = args
        .first()
        .map(|s| s.to_ascii_lowercase())
        .unwrap_or_default();
    unsafe {
        SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        match mode.as_str() {
            "/watch" => {
                if let Some(pid) = args.get(1).and_then(|s| s.parse().ok()) {
                    watch(pid);
                }
                return;
            }
            "/exit" | "/restore" => {
                let e = OpenEventW(EVENT_MODIFY_STATE, 0, STOP);
                if !e.is_null() {
                    SetEvent(e);
                    CloseHandle(e);
                }
                if mode == "/restore" || e.is_null() {
                    bars(0, false, false);
                }
                return;
            }
            "/applytheme" => {
                let status = tools().args(&args).status();
                std::process::exit(status.ok().and_then(|s| s.code()).unwrap_or(1))
            }
            "/bench" => {
                if !frame::bench() {
                    std::process::exit(6)
                }
                return;
            }
            "/guard-test" => {
                let Some(mut child) = guard() else {
                    std::process::exit(4)
                };
                std::thread::sleep(Duration::from_millis(550));
                if !matches!(child.try_wait(), Ok(None)) {
                    std::process::exit(5)
                }
                return;
            }
            "/smoke" => {
                if !run(true, null_mut(), null_mut(), null_mut()) {
                    std::process::exit(3)
                }
                return;
            }
            _ => (),
        }
        let mutex = CreateMutexW(null(), 1, windows_sys::w!("Local\\SunnyDock.Main.2026"));
        if mutex.is_null() || GetLastError() == ERROR_ALREADY_EXISTS {
            if mode == "/start" || mode == "/settings" || mode.is_empty() {
                let e = OpenEventW(
                    EVENT_MODIFY_STATE,
                    0,
                    if mode == "/start" { START } else { SETTINGS },
                );
                if !e.is_null() {
                    SetEvent(e);
                    CloseHandle(e);
                }
            }
            return;
        }
        let stop = CreateEventW(null(), 0, 0, STOP);
        let start = CreateEventW(null(), 0, (mode == "/start") as _, START);
        let settings = CreateEventW(null(), 0, (mode == "/settings") as _, SETTINGS);
        let ok = !start.is_null()
            && !stop.is_null()
            && !settings.is_null()
            && run(false, stop, start, settings);
        CloseHandle(settings);
        CloseHandle(stop);
        CloseHandle(start);
        ReleaseMutex(mutex);
        CloseHandle(mutex);
        if !ok {
            std::process::exit(2)
        }
    }
}

#[cfg(test)]
mod profile_tests {
    use super::*;
    #[test]
    fn new_install_preserves_bundled_art_on_first_reorder() {
        let root = std::env::temp_dir().join(format!("SunnyDockFirstRun-{}", std::process::id()));
        fs::create_dir(&root).unwrap();
        fs::create_dir(root.join("icons")).unwrap();
        fs::write(root.join("icons/index.json"), r#"{"win":"example.png"}"#).unwrap();
        let apps = vec![
            App {
                key: "a".into(),
                ..Default::default()
            },
            App {
                key: "b".into(),
                ..Default::default()
            },
        ];
        let m = Model::new(&root, initial_config(&root), apps);
        assert_eq!(
            (m.primary, m.icon, m.pitch, m.gap, m.scale),
            (true, 42., 50., 4., 1.63)
        );
        assert_eq!(m.tiles[0].art, Some(root.join("icons/example.png")));
        assert_eq!(m.tiles[3].key, "up");
        let preset = glass::Finish {
            opacity: 32,
            ..Default::default()
        };
        assert_eq!(m.prefs.material.dock, glass::Finish::default());
        assert_eq!(m.prefs.material.custom, Some(preset));
        assert_eq!(
            (m.prefs.quota_style, m.prefs.clock, m.prefs.date),
            (0, 2, 2)
        );
        for key in ["cw", "up", "control"] {
            assert!(m
                .tiles
                .iter()
                .any(|tile| tile.key == key && tile.art.is_none()));
        }
        apps::move_app(&m.apps, 0, 1, &root);
        let saved = initial_config(&root);
        assert_eq!(saved["art"]["win"], "example.png");
        assert_eq!(saved["order"][0], "b");
        assert_eq!(glass::Material::from_config(&saved).custom, Some(preset));
        // The fresh-install preset must never override an existing choice.
        for (manual, expected) in [(false, None), (true, Some(67))] {
            let old = serde_json::json!({"manualWidgetGlass":manual,"widgetGlass":{"opacity":67}});
            fs::write(root.join("glass.json"), old.to_string()).unwrap();
            let loaded = initial_config(&root);
            assert_eq!(loaded, old);
            assert_eq!(
                glass::Material::from_config(&loaded)
                    .custom
                    .map(|f| f.opacity),
                expected
            );
        }
        fs::remove_file(root.join("icons/index.json")).unwrap();
        fs::remove_file(root.join("glass.json")).unwrap();
        fs::remove_dir(root.join("icons")).unwrap();
        fs::remove_dir(root).unwrap();
    }
}

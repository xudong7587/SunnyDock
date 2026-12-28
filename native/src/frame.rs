//! Wait on the GUI queue and a one-shot, high resolution clock together.
//! Never change the system timer resolution. No render thread wakes while idle.
use super::*;
pub struct Clock {
    timer: HANDLE,
    deadline: Instant,
}
impl Drop for Clock {
    fn drop(&mut self) {
        unsafe {
            CloseHandle(self.timer);
        }
    }
}
impl Clock {
    pub unsafe fn new() -> Option<Self> {
        let mut timer = CreateWaitableTimerExW(
            null(),
            null(),
            CREATE_WAITABLE_TIMER_HIGH_RESOLUTION,
            TIMER_ALL_ACCESS,
        );
        if timer.is_null() {
            timer = CreateWaitableTimerExW(null(), null(), 0, TIMER_ALL_ACCESS);
        }
        if timer.is_null() {
            return None;
        }
        let mut clock = Self {
            timer,
            deadline: Instant::now(),
        };
        clock.arm(None).then_some(clock)
    }
    pub unsafe fn arm(&mut self, interval: Option<Duration>) -> bool {
        let now = Instant::now();
        self.deadline = if let Some(dt) = interval {
            // A slow frame must not start a train of catch-up paints.
            let target = self.deadline + dt;
            if target <= now || target > now + dt + Duration::from_millis(1) {
                now + Duration::from_micros(350)
            } else {
                target
            }
        } else {
            now + Duration::from_micros(1)
        };
        let due = -((self.deadline.saturating_duration_since(now).as_nanos() / 100).max(1) as i64);
        SetWaitableTimer(self.timer, &due, 0, None, null(), 0) != 0
    }
    pub unsafe fn next(&self, msg: &mut MSG) -> bool {
        loop {
            match MsgWaitForMultipleObjectsEx(
                1,
                &self.timer,
                INFINITE,
                QS_ALLINPUT,
                MWMO_INPUTAVAILABLE,
            ) {
                WAIT_OBJECT_0 => {
                    msg.message = WM_APP + 22;
                    return true;
                }
                1 => {
                    if PeekMessageW(msg, null_mut(), 0, 0, PM_REMOVE) != 0 {
                        return true;
                    }
                }
                _ => return false,
            }
        }
    }
}

pub unsafe fn refresh(s: &Screen) -> u32 {
    let mut mode: DEVMODEW = zeroed();
    mode.dmSize = size_of::<DEVMODEW>() as _;
    if EnumDisplaySettingsW(wide(&s.device).as_ptr(), ENUM_CURRENT_SETTINGS, &mut mode) != 0
        && mode.dmDisplayFrequency >= 40
    {
        return mode.dmDisplayFrequency.min(240);
    }
    60
}

// Uses a hidden layered window, the current layout and two sweeps across
// the same row. Does not change pointer position, foreground, taskbar or pins.
pub unsafe fn bench() -> bool {
    if !register() {
        return false;
    }
    let dir = profile();
    let conf = json(dir.join("glass.json")).unwrap_or_default();
    let mut apps = apps::Scanner::new().scan(&dir, &conf);
    if !apps.iter().any(|a| a.own_settings) {
        apps.push(App {
            key: "own".into(),
            label: "SunnyDock 设置".into(),
            own_settings: true,
            ..Default::default()
        });
    }
    let model = Model::new(&dir, conf, apps);
    let mut out = String::new();
    for s in screens(false) {
        let hz = refresh(&s);
        let Some(mut v) = View::new(s, &model) else {
            return false;
        };
        if !v.draw(true) {
            return false;
        }
        if v.s.primary {
            v.snapshot();
        }
        let mut draw = Vec::new();
        let mut submit = Vec::new();
        let mut intervals = Vec::new();
        let mut msg: MSG = zeroed();
        let Some(mut clock) = Clock::new() else {
            return false;
        };
        let mut prev = Instant::now();
        for i in 0..124 {
            while clock.next(&mut msg) && msg.message != WM_APP + 22 {
                DispatchMessageW(&msg);
            }
            let a = Instant::now();
            let l = &mut v.layout;
            let u = (0.5 - 0.46 * (i as f32 * std::f32::consts::PI / 62.).cos()) * l.w as f32;
            l.step(Some(l.x + u as i32), a.duration_since(prev).as_secs_f32());
            let pixels = v.r.paint(l.w as _, l.h as _, l.board, &l.tiles, &l.prefs);
            let b = Instant::now();
            if !v.surf.submit(v.h, l.x, l.y, pixels) {
                return false;
            }
            let c = Instant::now();
            if i >= 4 {
                intervals.push((a - prev).as_micros());
                draw.push((b - a).as_micros());
                submit.push((c - b).as_micros());
            }
            prev = a;
            if !clock.arm(Some(Duration::from_secs_f64(1. / hz as f64))) {
                return false;
            }
        }
        let summary = |samples: &mut Vec<u128>| {
            samples.sort_unstable();
            format!("{}/{}/{}", samples[60], samples[114], samples[119])
        };
        out.push_str(&format!(
            "{}x{} {}Hz {} tiles (us p50/p95/max) paint {} submit {} interval {}\n",
            v.s.w,
            v.s.h,
            hz,
            v.layout.tiles.len(),
            summary(&mut draw),
            summary(&mut submit),
            summary(&mut intervals)
        ));
    }
    fs::write(
        env::current_exe().unwrap().with_file_name("frames.txt"),
        out,
    )
    .is_ok()
}

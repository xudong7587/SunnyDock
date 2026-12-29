//! One reusable Start process across all monitors. Prewarm after the dock
//! is visible. A request during startup waits in memory, not on the UI thread.
use super::*;
#[cfg(test)]
#[path = "menu_tests.rs"]
mod tests;
#[derive(Default)]
pub struct Menu {
    child: Option<Child>,
    last: String,
    request: Option<String>,
    attempt: Option<Instant>,
    written: Option<PathBuf>,
}
impl Menu {
    pub fn pid(&self) -> Option<u32> {
        self.child.as_ref().map(Child::id)
    }
    pub fn ensure_host(&mut self, view: &View) {
        if !running(&mut self.child) {
            self.attempt = None;
        }
        self.maintain(view);
    }
    pub fn available(&mut self) -> bool {
        if !running(&mut self.child) {
            return false;
        }
        let pid = self.child.as_ref().unwrap().id();
        unsafe {
            let e = OpenEventW(
                EVENT_MODIFY_STATE,
                0,
                wide(&format!("Local\\SunnyDock.Native.ShowStart.{pid}")).as_ptr(),
            );
            if e.is_null() {
                return false;
            }
            CloseHandle(e);
            true
        }
    }
    fn signal(&self, name: &str) -> bool {
        let Some(p) = &self.child else { return false };
        unsafe {
            let e = OpenEventW(
                EVENT_MODIFY_STATE,
                0,
                wide(&format!("Local\\SunnyDock.Native.{name}.{}", p.id())).as_ptr(),
            );
            if e.is_null() {
                return false;
            }
            if name == "ShowStart" {
                AllowSetForegroundWindow(p.id());
            }
            let ok = SetEvent(e) != 0;
            CloseHandle(e);
            ok
        }
    }
    fn clear_anchor(&mut self) {
        if let Some(path) = self.written.take() {
            let _ = fs::remove_file(path);
        }
    }
    fn anchor(v: &View) -> String {
        // Start is leftmost. Its resting X need not move during magnification.
        format!(
            "{}|{}|{}",
            v.s.device,
            v.layout.start_center(),
            v.layout.top()
        )
    }
    fn position(&mut self, value: &str) -> bool {
        let Some(p) = &self.child else { return false };
        if self.last == value {
            return true;
        }
        let path = profile().join(format!("native-start-{}.txt", p.id()));
        let tmp = path.with_extension(format!("{}.tmp", std::process::id()));
        let Ok(mut f) = fs::OpenOptions::new()
            .create_new(true)
            .write(true)
            .open(&tmp)
        else {
            return false;
        };
        let ok = std::io::Write::write_all(&mut f, value.as_bytes()).is_ok();
        drop(f);
        if !ok || fs::rename(&tmp, &path).is_err() {
            let _ = fs::remove_file(tmp);
            return false;
        }
        self.last = value.into();
        self.written = Some(path);
        true
    }
    pub fn maintain(&mut self, view: &View) {
        if !running(&mut self.child) {
            self.clear_anchor();
            if self.request.is_none()
                && self
                    .attempt
                    .is_some_and(|t| t.elapsed() < Duration::from_secs(30))
            {
                return;
            }
            let open = self.request.is_some();
            self.attempt = Some(Instant::now());
            self.child = tools()
                .args([
                    "/nativePanel",
                    if open { "start" } else { "warm" },
                    &view.s.device,
                    &view.layout.start_center().to_string(),
                    &view.layout.top().to_string(),
                    &std::process::id().to_string(),
                ])
                .spawn()
                .ok();
            if let Some(child) = &self.child {
                if open {
                    unsafe {
                        AllowSetForegroundWindow(child.id());
                    }
                }
                self.last = Self::anchor(view);
            }
            self.request = None;
            return;
        }
        if let Some(pos) = self.request.take() {
            if !self.position(&pos) || !self.signal("ShowStart") {
                if self
                    .attempt
                    .is_some_and(|t| t.elapsed() < Duration::from_secs(6))
                {
                    self.request = Some(pos)
                }
            }
        }
    }
    pub fn toggle(&mut self, view: &View) {
        self.request = Some(Self::anchor(view));
        self.maintain(view)
    }
    pub fn dismiss(&mut self) {
        self.request = None;
        self.signal("Dismiss");
    }
}
impl Drop for Menu {
    fn drop(&mut self) {
        self.signal("StopStart");
        self.clear_anchor();
    }
}

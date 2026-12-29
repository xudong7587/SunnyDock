use crate::{layout::Model, tools};
use serde_json::Value;
use std::{
    fs::File,
    io::Read,
    path::Path,
    process::Child,
    time::{Duration, Instant, SystemTime, UNIX_EPOCH},
};

const TTL: Duration = Duration::from_secs(630);

pub fn read(profile: &Path, config: &Value) -> (Option<u8>, String) {
    if config["codexBound"] != true {
        return (None, String::new());
    }
    read_cache(&profile.join("native-quota.txt")).unwrap_or_default()
}

fn read_cache(path: &Path) -> Option<(Option<u8>, String)> {
    // Read the timestamp and contents of the same file across atomic replacements.
    let mut file = File::open(path).ok()?;
    let meta = file.metadata().ok()?;
    let now = SystemTime::now();
    if meta.len() > 128 || now.duration_since(meta.modified().ok()?).ok()? >= TTL {
        return None;
    }
    let mut text = String::new();
    file.read_to_string(&mut text).ok()?;
    let (pct, label) = parse(&text, now.duration_since(UNIX_EPOCH).ok()?.as_secs())?;
    Some((Some(pct), label))
}

// Older tools publish a preformatted label. New ones also include the
// server reset timestamp, so the countdown keeps ticking between fetches.
fn parse(text: &str, now: u64) -> Option<(u8, String)> {
    let mut fields = text.trim_start_matches('\u{feff}').trim().split('|');
    let pct = fields.next()?.parse::<u8>().ok().filter(|p| *p <= 100)?;
    let old = fields.next()?;
    let Some(reset) = fields.nth(1) else {
        return Some((pct, old.chars().take(12).collect()));
    };
    let label = match reset.parse::<u64>().ok()? {
        0 => "—".to_owned(),
        end if end <= now || end >= 253_402_300_799 => return None,
        end => match end - now {
            1..60 => "<1m".to_owned(),
            secs @ 60..3600 => format!("{}m", secs.div_ceil(60)),
            secs => format!("{}h", secs.div_ceil(3600)),
        },
    };
    Some((pct, label))
}

// Owned by the existing background scanner. Never start a second helper
// while the first is busy, and never start or wait for one on the UI thread.
pub struct Refresh {
    worker: Option<(Child, Instant)>,
    next: Instant,
    enabled: Option<bool>,
    had_sample: bool,
    failures: u32,
    ticket: Option<u32>,
}

impl Refresh {
    pub fn new(now: Instant) -> Self {
        Self {
            worker: None,
            next: now + Duration::from_secs(4),
            enabled: None,
            had_sample: false,
            failures: 0,
            ticket: None,
        }
    }

    fn finished(&mut self, now: Instant, code: Option<i32>) {
        self.failures = if code == Some(0) {
            0
        } else {
            (self.failures + 1).min(4)
        };
        let seconds = match code {
            Some(0) => 120,
            Some(5) => 300, // Needs interactive login.
            _ => 15 << (self.failures - 1),
        };
        self.next = now + Duration::from_secs(seconds);
    }

    fn due(&mut self, now: Instant, enabled: bool, has_sample: bool) -> bool {
        // Rebind, unhide or crossing a weekly reset should not wait for a
        // routine poll. A failed request still observes its full backoff.
        if self.enabled == Some(false) && enabled {
            self.failures = 0;
            self.next = now;
        } else if self.had_sample && !has_sample && self.failures == 0 {
            self.next = now;
        }
        self.enabled = Some(enabled);
        self.had_sample = has_sample;
        enabled && self.worker.is_none() && (self.ticket.is_some() || now >= self.next)
    }

    fn reply(&mut self, code: i32) -> Option<(u32, i32)> {
        self.ticket.take().map(|id| (id, code))
    }

    pub fn tick(&mut self, model: &Model, now: Instant, request: u32) -> Option<(u32, i32)> {
        let enabled =
            model.config["codexBound"] == true && model.tiles.iter().any(|t| t.key == "cw");
        self.poll(now, enabled, model.prefs.quota.is_some(), request, || {
            tools().arg("/nativeQuota").spawn()
        })
    }

    fn poll(
        &mut self,
        now: Instant,
        enabled: bool,
        has_sample: bool,
        request: u32,
        spawn: impl FnOnce() -> std::io::Result<Child>,
    ) -> Option<(u32, i32)> {
        // Attach to an automatic read before polling its exit. A newer UI
        // request supersedes any ticket from a panel that was closed.
        if request != 0 {
            self.ticket = Some(request);
        }
        let mut reply = if enabled { None } else { self.reply(3) };
        if let Some((child, deadline)) = &mut self.worker {
            match child.try_wait() {
                Ok(Some(status)) => {
                    self.worker = None;
                    self.finished(now, status.code());
                    if enabled {
                        reply = self.reply(status.code().unwrap_or(1));
                    }
                }
                _ if now >= *deadline => {
                    // Bound a stalled /nativeQuota process, but wait until
                    // try_wait confirms exit before scheduling another.
                    let _ = child.kill();
                    *deadline = now + Duration::from_secs(30);
                    if enabled {
                        reply = self.reply(1);
                    }
                }
                _ => {}
            }
        }
        if self.due(now, enabled, has_sample) {
            match spawn() {
                Ok(child) => self.worker = Some((child, now + Duration::from_secs(30))),
                Err(_) => {
                    self.finished(now, None);
                    reply = self.reply(1);
                }
            }
        }
        reply
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn manual_read_bypasses_delay_and_reports_spawn_failure_once() {
        let now = Instant::now();
        let mut refresh = Refresh::new(now);
        refresh.finished(now, Some(0));
        let result = refresh.poll(now, true, true, 17, || {
            Err(std::io::ErrorKind::NotFound.into())
        });
        assert_eq!(result, Some((17, 1)));
        assert_eq!(refresh.poll(now, true, true, 0, || unreachable!()), None);
        assert!(!refresh.due(now + Duration::from_secs(14), true, true));
        assert!(refresh.due(now + Duration::from_secs(15), true, true));
    }

    #[test]
    fn disabled_widget_never_starts_a_manual_worker() {
        let now = Instant::now();
        let mut refresh = Refresh::new(now);
        refresh.ticket = Some(10);
        let disabled = refresh.poll(now, false, false, 11, || unreachable!());
        assert_eq!(disabled, Some((11, 3)));
        assert_eq!(refresh.poll(now, false, false, 0, || unreachable!()), None);
    }

    #[test]
    fn manual_request_joins_automatic_worker_even_at_exit() {
        use std::os::windows::process::CommandExt;
        use std::process::{Command, Stdio};
        let now = Instant::now();
        let mut refresh = Refresh::new(now);
        let due = now + Duration::from_secs(4);
        // A short-lived test harness stands in for the quota helper. Do not
        // start the real Dock, open a user profile or contact Codex.
        let automatic = refresh.poll(due, true, true, 0, || {
            Command::new(std::env::current_exe()?)
                .arg("--list")
                .stdout(Stdio::null())
                .creation_flags(0x08000000)
                .spawn()
        });
        assert_eq!(automatic, None);
        refresh.worker.as_mut().unwrap().0.wait().unwrap();
        let joined = refresh.poll(due, true, true, 23, || unreachable!());
        assert_eq!(joined, Some((23, 0)));
        assert_eq!(refresh.poll(due, true, true, 0, || unreachable!()), None);
        assert!(!refresh.due(due + Duration::from_secs(119), true, true));
    }

    #[test]
    fn updated_cache_invalidates_the_idle_model_until_expiry_or_unbind() {
        let dir = std::env::temp_dir().join(format!("SunnyDock-Quota-{}", std::process::id()));
        std::fs::create_dir(&dir).unwrap();
        let file = dir.join("native-quota.txt");
        let current = |bound| Model::new(&dir, serde_json::json!({"codexBound":bound}), Vec::new());
        let empty = current(true);
        std::fs::write(&file, "80|7h|20").unwrap();
        let old = current(true);
        assert_eq!(old.prefs.quota, Some(80));
        assert!(!empty.same(&old));
        std::fs::write(&file, "52|—|21|0").unwrap();
        assert!(!old.same(&current(true)));
        assert_eq!(current(false).prefs.quota, None);
        File::options()
            .write(true)
            .open(&file)
            .unwrap()
            .set_modified(SystemTime::now() - TTL - Duration::from_secs(1))
            .unwrap();
        assert!(empty.same(&current(true)));
        std::fs::remove_file(file).unwrap();
        std::fs::remove_dir(dir).unwrap();
    }

    #[test]
    fn reset_tracks_utc_without_waiting_for_another_request() {
        let text = "61|stale|95|7201";
        for (now, time) in [
            (3600, "2h"),
            (3601, "1h"),
            (3602, "60m"),
            (7141, "1m"),
            (7142, "<1m"),
        ] {
            assert_eq!(parse(text, now), Some((61, time.into())));
        }
        assert_eq!(parse(text, 7201), None);
        assert_eq!(parse("100|3h|83", 1), Some((100, "3h".into())));
        assert_eq!(parse("0|3h|-1|0", 1), Some((0, "—".into())));
        assert_eq!(parse("101|3h|-1|0", 1), None);
    }

    #[test]
    fn failures_back_off_and_a_success_or_rebind_resets_the_schedule() {
        let mut now = Instant::now();
        let mut worker = Refresh::new(now);
        assert!(!worker.due(now, true, false));
        now += Duration::from_secs(4);
        assert!(worker.due(now, true, false));
        for delay in [15, 30, 60, 120, 120] {
            worker.finished(now, None);
            assert!(!worker.due(now, true, false));
            now += Duration::from_secs(delay);
            assert!(worker.due(now, true, false));
        }
        worker.finished(now, Some(0));
        assert!(!worker.due(now, true, true));
        assert!(worker.due(now, true, false));
        worker.finished(now, Some(5));
        now += Duration::from_secs(299);
        assert!(!worker.due(now, true, false));
        assert!(!worker.due(now, false, false));
        assert!(worker.due(now, true, false));
    }
}

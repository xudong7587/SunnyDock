//! Run with cargo test --release --test shelf -- --ignored --nocapture
//! Dedicated off-screen windows only. Never enumerates the user's windows.
#[path = "../src/preview.rs"]
mod preview;
mod apps {
    pub fn activate_window(_: isize) {
        panic!("unexpected activation")
    }
}
use std::{
    os::windows::process::CommandExt,
    process::{Command, Stdio},
    ptr::{null, null_mut},
    time::{Duration, Instant},
};
use windows_sys::Win32::{System::Threading::*, UI::WindowsAndMessaging::*};

#[test]
#[ignore = "requires an interactive Windows desktop"]
fn sample_windows() {
    if std::env::var_os("SUNNYDOCK_SHELF_CHILD").is_none() {
        return;
    }
    unsafe {
        let mut wins = vec![];
        for _ in 0..6 {
            let h = CreateWindowExW(
                WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE,
                windows_sys::w!("STATIC"),
                windows_sys::w!("SunnyDock test"),
                WS_POPUP,
                -21000,
                -21000,
                480,
                270,
                null_mut(),
                null_mut(),
                null_mut(),
                null(),
            );
            assert!(!h.is_null());
            ShowWindow(h, SW_SHOWNOACTIVATE);
            wins.push(h);
        }
        let until = Instant::now() + Duration::from_secs(12);
        let mut m = std::mem::zeroed();
        while Instant::now() < until && wins.iter().any(|h| IsWindow(*h) != 0) {
            while PeekMessageW(&mut m, null_mut(), 0, 0, PM_REMOVE) != 0 {
                DispatchMessageW(&m);
            }
            std::thread::sleep(Duration::from_millis(8));
        }
        for h in wins {
            DestroyWindow(h);
        }
    }
}

#[test]
#[ignore = "requires an interactive Windows desktop"]
fn preview_lifetimes() {
    unsafe {
        let mut source = Command::new(std::env::current_exe().unwrap())
            .args(["--ignored", "--exact", "sample_windows"])
            .env("SUNNYDOCK_SHELF_CHILD", "1")
            .stdout(Stdio::null())
            .creation_flags(CREATE_NO_WINDOW)
            .spawn()
            .unwrap();
        let start = Instant::now();
        let mut wins = vec![];
        while wins.len() != 6 && start.elapsed() < Duration::from_secs(4) {
            wins.clear();
            let mut h = null_mut();
            loop {
                h = FindWindowExW(
                    null_mut(),
                    h,
                    windows_sys::w!("STATIC"),
                    windows_sys::w!("SunnyDock test"),
                );
                if h.is_null() {
                    break;
                }
                let mut id = 0;
                GetWindowThreadProcessId(h, &mut id);
                if id == source.id() && IsWindowVisible(h) != 0 {
                    wins.push(h as isize);
                }
            }
            if wins.len() != 6 {
                std::thread::sleep(Duration::from_millis(20));
            }
        }
        assert_eq!(wins.len(), 6);
        let count = || {
            [
                GetGuiResources(GetCurrentProcess(), 0),
                GetGuiResources(GetCurrentProcess(), 1),
            ]
        };
        let run = || {
            let shelf = preview::Shelf::new(&wins, -20000, -19000, -21280, -18720, 1.5).unwrap();
            assert!(shelf.contains(-20000, -19100));
            assert!(!shelf.contains(-20000, -18100));
            shelf.click(-20000, -18100, false);
        };
        run();
        let before = count();
        let t = Instant::now();
        for _ in 0..30 {
            run();
        }
        let after = count();
        println!(
            "30 preview lifecycles in {:?}, GDI/USER {:?} -> {:?}",
            t.elapsed(),
            before,
            after
        );
        for &h in &wins {
            PostMessageW(h as _, WM_CLOSE, 0, 0);
        }
        assert!(source.wait().unwrap().success());
        assert!(preview::Shelf::new(&wins, -20000, -19000, -21280, -18720, 1.5).is_none());
        assert!(after[0] <= before[0] + 1 && after[1] <= before[1] + 1);
    }
}

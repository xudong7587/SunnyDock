//! Interactive test for the real WPF host. Feed pointer positions directly
//! into the native timer, without claiming a work area or moving the mouse.
use super::*;
#[track_caller]
fn wait_until(timeout: u64, mut done: impl FnMut() -> bool) {
    let then = Instant::now();
    while !done() {
        assert!(
            then.elapsed() < Duration::from_millis(timeout),
            "panel timeout"
        );
        std::thread::sleep(Duration::from_millis(8));
    }
}
#[test]
#[ignore = "uses the WPF companion built in native/dist on an interactive desktop"]
fn hover_pin_switch_and_leave() {
    unsafe {
        SetThreadDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        assert!(register() || GetLastError() == ERROR_CLASS_ALREADY_EXISTS);
        let model = Model::new(
            &env::temp_dir().join("SunnyDock.LayoutTest.Empty"),
            serde_json::json!({"rightOrder":["cw","up","control","clock","date"]}),
            vec![],
        );
        let mut views: Vec<_> = screens(false)
            .into_iter()
            .map(|s| View::new(s, &model).unwrap())
            .collect();
        assert!(!views.is_empty());
        // WPF also checks the real cursor before closing a hover popup.
        // Keep synthetic anchors on the opposite side of its screen rather
        // than relying on the user to park the pointer outside the panel.
        let mut cursor: POINT = zeroed();
        GetCursorPos(&mut cursor);
        for v in &mut views {
            v.hidden = false;
            let s = &v.s;
            if cursor.x >= s.l && cursor.x < s.l + s.w && cursor.y >= s.t && cursor.y < s.t + s.h {
                let center = s.l
                    + if cursor.x < s.l + s.w / 2 {
                        3 * s.w / 4
                    } else {
                        s.w / 4
                    };
                v.layout.x = center - v.layout.w / 2;
            }
        }
        let mut host = Menu::default();
        let first = &views[0];
        host.child = Some(
            Command::new(Path::new(env!("CARGO_MANIFEST_DIR")).join("dist/SunnyDock.Tools.exe"))
                .args([
                    "/nativePanel",
                    "warm",
                    &first.s.device,
                    &first.layout.start_center().to_string(),
                    &first.layout.top().to_string(),
                    &std::process::id().to_string(),
                ])
                .creation_flags(CREATE_NO_WINDOW)
                .spawn()
                .unwrap(),
        );
        let mut fly = flyout::Flyouts::default();
        let title = wide(&format!("SunnyDock.Native.Panels.{}", host.pid().unwrap()));
        let port = || FindWindowExW(HWND_MESSAGE, null_mut(), null(), title.as_ptr());
        wait_until(6000, || !port().is_null());
        let port = port();
        let kind = || GetPropW(port, windows_sys::w!("SunnyDock.Panel.Kind")) as usize;
        let auto = || !GetPropW(port, windows_sys::w!("SunnyDock.Panel.Hover")).is_null();
        let panel = || GetPropW(port, windows_sys::w!("SunnyDock.Panel.Hwnd")) as HWND;
        fly.maintain(&host, Instant::now());
        std::thread::sleep(Duration::from_millis(800));
        let outside = POINT {
            x: -29000,
            y: -29000,
        };
        for v in &views {
            for (key, id) in [("control", 1), ("up", 2), ("cw", 3)] {
                let i = v.layout.tiles.iter().position(|t| t.key == key).unwrap();
                let tile = &v.layout.tiles[i];
                let p = POINT {
                    x: v.layout.center(i),
                    y: v.layout.y + (tile.y + 0.5 * tile.size).round() as i32,
                };
                let t = Instant::now();
                let at = |ms| t + Duration::from_millis(ms);
                fly.update(&host, &views, p, t);
                fly.update(&host, &views, p, at(999));
                assert_eq!(kind(), 0);
                fly.update(&host, &views, p, at(1000));
                wait_until(1700, || {
                    kind() == id && auto() && IsWindowVisible(panel()) != 0
                });
                let h = panel();
                let mut bounds: RECT = zeroed();
                assert_ne!(GetWindowRect(h, &mut bounds), 0);
                assert!(bounds.left >= v.s.l - 2 && bounds.right <= v.s.l + v.s.w + 2);
                assert!(bounds.top >= v.s.t - 2 && bounds.bottom <= v.s.t + v.s.h + 2);
                fly.update(&host, &views, outside, at(1050));
                std::thread::sleep(Duration::from_millis(95));
                fly.update(&host, &views, p, at(1150));
                std::thread::sleep(Duration::from_millis(440));
                assert_eq!(kind(), id);
                fly.click(&mut host, v, i, id as u32);
                wait_until(800, || !auto());
                assert_eq!(panel(), h);
                fly.update(&host, &views, outside, at(1600));
                std::thread::sleep(Duration::from_millis(450));
                assert_eq!(kind(), id);
                fly.click(&mut host, v, i, id as u32);
                wait_until(800, || kind() == 0);
                fly.update(&host, &views, p, at(3000));
                assert_eq!(kind(), 0);
                fly.update(&host, &views, outside, at(3050));
                fly.update(&host, &views, p, at(3100));
                fly.update(&host, &views, p, at(4100));
                wait_until(1000, || kind() == id && auto());
                fly.update(&host, &views, outside, at(4150));
                wait_until(1600, || kind() == 0);
                eprintln!(
                    "{}x{} {key} hover, return, pin, toggle and leave passed",
                    v.s.w, v.s.h
                );
            }
        }
        assert!(host.signal("StopStart"));
        wait_until(3500, || !running(&mut host.child));
    }
}

#[test]
#[ignore = "run tests/Run.ps1 first to build the isolated WPF test host"]
fn tray_drop_between_native_and_wpf() {
    unsafe {
        SetThreadDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        assert!(register() || GetLastError() == ERROR_CLASS_ALREADY_EXISTS);
        let model = Model::new(
            &env::temp_dir().join("SunnyDock.LayoutTest.Empty"),
            serde_json::json!({"rightOrder":["up","control","cw","clock","date"]}),
            vec![],
        );
        // The host validates popup anchors against physical screens. Our view
        // stays invisible and pointer positions are passed directly to Rust.
        let s = screens(true).remove(0);
        let mut v = View::new(s, &model).unwrap();
        v.hidden = false;
        let up = POINT {
            x: v.layout.center(1) - 3,
            y: v.layout.top() + 20,
        };
        let mut panels = Panels::default();
        panels.start.child = Some(
            Command::new(Path::new(env!("CARGO_MANIFEST_DIR")).join("../tests/bin/DockChecks.exe"))
                .args(["/studioTest", "TrayBridge"])
                .env(
                    "SUNNYDOCK_TEST_VIEW",
                    format!("{},{},{}", std::process::id(), up.x, up.y),
                )
                .creation_flags(CREATE_NO_WINDOW)
                .spawn()
                .unwrap(),
        );
        let views = [v];
        let mut msg: MSG = zeroed();
        let h = views[0].h;
        wait_until(4000, || {
            PeekMessageW(&mut msg, h, WM_APP + 29, WM_APP + 29, PM_REMOVE) != 0
        });
        let slot = tray_drag::slot(&views, tray_drag::unpack(msg.lParam));
        assert_eq!(slot, 0);
        panels
            .flyouts
            .accept_drop(&panels.start, msg.wParam, slot, up);
        wait_until(2500, || {
            PeekMessageW(&mut msg, h, WM_APP + 30, WM_APP + 30, PM_REMOVE) != 0
        });
        let released = Instant::now();
        panels.flyouts.update(&panels.start, &views, up, released);
        panels
            .flyouts
            .update(&panels.start, &views, up, released + Duration::from_secs(2));
        std::thread::sleep(Duration::from_millis(150));
        assert!(
            panels.flyouts.tray_popup().is_none(),
            "chevron reopened at the drop position"
        );
        let expect_preview = |step: isize| {
            let mut note: MSG = zeroed();
            wait_until(2500, || {
                PeekMessageW(&mut note, h, WM_APP + 31, WM_APP + 31, PM_REMOVE) != 0
            });
            assert_eq!(note.wParam as isize, step);
        };
        SetPropW(
            h,
            windows_sys::w!("SunnyDock.Tray.Drag.1"),
            1usize as HANDLE,
        );
        SetPropW(
            h,
            windows_sys::w!("SunnyDock.Tray.Preview.1"),
            3735129547usize as HANDLE,
        );
        let now = Instant::now();
        panels.flyouts.preview_tray(&panels.start, &views, up, now);
        expect_preview(1);
        let panel = panels.flyouts.tray_popup().unwrap();
        let gap = POINT {
            x: up.x,
            y: (panel.bottom + views[0].layout.top()) / 2,
        };
        panels
            .flyouts
            .preview_tray(&panels.start, &views, gap, now + Duration::from_millis(750));
        panels.flyouts.end_tray_preview(&panels.start, false);
        expect_preview(-1);
        assert!(panels.flyouts.tray_popup().is_none());
        panels.flyouts.click(&mut panels.start, &views[0], 1, 2);
        wait_until(1500, || panels.flyouts.tray_popup().is_some());
        let center = |r: RECT| POINT {
            x: (r.left + r.right) / 2,
            y: (r.top + r.bottom) / 2,
        };
        let inside = center(panels.flyouts.tray_popup().unwrap());
        panels
            .flyouts
            .preview_tray(&panels.start, &views, inside, Instant::now());
        expect_preview(2);
        panels.flyouts.end_tray_preview(&panels.start, false);
        expect_preview(-2);
        assert!(panels.flyouts.tray_popup().is_some());
        panels
            .flyouts
            .preview_tray(&panels.start, &views, up, Instant::now());
        expect_preview(3);
        let drop_at = center(panels.flyouts.tray_popup().unwrap());
        assert!(tray_drag::request(
            &views,
            &mut panels,
            "tray:player:7",
            drop_at
        ));
        panels.flyouts.end_tray_preview(&panels.start, true);
        RemovePropW(h, windows_sys::w!("SunnyDock.Tray.Drag.1"));
        RemovePropW(h, windows_sys::w!("SunnyDock.Tray.Preview.1"));
        wait_until(2500, || {
            PeekMessageW(&mut msg, h, WM_APP + 30, WM_APP + 30, PM_REMOVE) != 0
        });
        wait_until(2500, || {
            PeekMessageW(&mut msg, h, WM_APP + 29, WM_APP + 29, PM_REMOVE) != 0
        });
        panels
            .flyouts
            .accept_drop(&panels.start, msg.wParam, slot, up);
        wait_until(2500, || {
            PeekMessageW(&mut msg, h, WM_APP + 30, WM_APP + 30, PM_REMOVE) != 0
        });
        expect_preview(-3);
        assert!(panels.flyouts.tray_popup().is_none());
        SetPropW(
            h,
            windows_sys::w!("SunnyDock.Tray.Drag.1"),
            1usize as HANDLE,
        );
        SetPropW(
            h,
            windows_sys::w!("SunnyDock.Tray.Preview.1"),
            3735129547usize as HANDLE,
        );
        panels
            .flyouts
            .preview_tray(&panels.start, &views, up, Instant::now());
        expect_preview(4);
        assert!(tray_drag::request(&views, &mut panels, "tray:player:7", up));
        panels.flyouts.end_tray_preview(&panels.start, true);
        RemovePropW(h, windows_sys::w!("SunnyDock.Tray.Drag.1"));
        RemovePropW(h, windows_sys::w!("SunnyDock.Tray.Preview.1"));
        wait_until(2500, || {
            PeekMessageW(&mut msg, h, WM_APP + 30, WM_APP + 30, PM_REMOVE) != 0
        });
        assert!(panels.flyouts.tray_popup().is_none());
        assert!(panels
            .start
            .child
            .as_mut()
            .unwrap()
            .wait()
            .unwrap()
            .success());
    }
}

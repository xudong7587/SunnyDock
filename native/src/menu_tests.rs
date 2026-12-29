//! Interactive test for the real WPF host. Feed pointer positions directly
//! into the native timer, without claiming a work area or moving the mouse.
use super::*;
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
        assert!(register());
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
        for v in &mut views {
            v.hidden = false;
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
                // Park away from the test row. The host also guards its
                // actual window bounds so a real pointer inside keeps it open.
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

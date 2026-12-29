//! Shell integration and recovery. The watchdog does not initialize the renderer,
//! Shell extensions, COM, or a message pump.
use super::*;
const MARK: windows_sys::core::PCWSTR = windows_sys::w!("SunnyDock.Rust.Hidden.1");
const CLASS: windows_sys::core::PCWSTR = windows_sys::w!("SunnyDock.Rust.View.1");
pub const SETTINGS: windows_sys::core::PCWSTR =
    windows_sys::w!("Local\\SunnyDock.Native.Settings.2026");
pub const STOP: windows_sys::core::PCWSTR = windows_sys::w!("Local\\SunnyDock.Exit.2026");
pub const START: windows_sys::core::PCWSTR = windows_sys::w!("Local\\SunnyDock.Start.2026");

pub unsafe fn bars(owner: u32, hide: bool, primary: bool) {
    for (index, class) in [
        windows_sys::w!("Shell_TrayWnd"),
        windows_sys::w!("Shell_SecondaryTrayWnd"),
    ]
    .into_iter()
    .enumerate()
    {
        let mut h = null_mut();
        loop {
            h = FindWindowExW(null_mut(), h, class, null());
            if h.is_null() {
                break;
            }
            let registered = GetPropW(h, MARK) as usize as u32;
            if hide && (!primary || index == 0) {
                // Explorer only exposes some live tray buttons while the
                // primary taskbar is visible. Bound the click host's lease
                // even if that process exits before releasing it.
                if index == 0 && registered == owner {
                    let until =
                        GetPropW(h, windows_sys::w!("SunnyDock.Rust.TrayClick.1")) as usize as u64;
                    let now = windows_sys::Win32::System::SystemInformation::GetTickCount64();
                    if until > now && until - now <= 3000 {
                        continue;
                    }
                }
                if IsWindowVisible(h) != 0 && SetPropW(h, MARK, owner as usize as HANDLE) != 0 {
                    ShowWindowAsync(h, SW_HIDE);
                }
            } else if registered != 0 && (owner == 0 || registered == owner) {
                if ShowWindowAsync(h, SW_SHOWNOACTIVATE) != 0 {
                    RemovePropW(h, MARK);
                }
            }
        }
    }
}
pub unsafe fn watch(owner: u32) {
    let parent = OpenProcess(
        PROCESS_SYNCHRONIZE | PROCESS_QUERY_LIMITED_INFORMATION,
        0,
        owner,
    );
    if parent.is_null() {
        return;
    }
    let mut exe = [0u16; 32768];
    let mut len = exe.len() as u32;
    if QueryFullProcessImageNameW(parent, 0, exe.as_mut_ptr(), &mut len) != 0
        && std::env::current_exe().ok()
            == Some(PathBuf::from(String::from_utf16_lossy(
                &exe[..len as usize],
            )))
    {
        let ready = OpenEventW(
            EVENT_MODIFY_STATE,
            0,
            wide(&format!("Local\\SunnyDock.Native.Ready.{owner}")).as_ptr(),
        );
        if !ready.is_null() {
            SetEvent(ready);
            CloseHandle(ready);
        }
        if WaitForSingleObject(parent, INFINITE) == WAIT_OBJECT_0 {
            bars(owner, false, false);
        }
    }
    CloseHandle(parent);
}
pub unsafe fn guard() -> Option<Child> {
    let pid = std::process::id();
    let ready = CreateEventW(
        null(),
        1,
        0,
        wide(&format!("Local\\SunnyDock.Native.Ready.{pid}")).as_ptr(),
    );
    if ready.is_null() {
        return None;
    }
    let child = Command::new(std::env::current_exe().ok()?)
        .args(["/watch", &pid.to_string()])
        .creation_flags(CREATE_NO_WINDOW)
        .spawn()
        .ok();
    let ok = child.is_some() && WaitForSingleObject(ready, 4000) == WAIT_OBJECT_0;
    CloseHandle(ready);
    child.filter(|_| ok)
}

#[derive(Clone, Debug, PartialEq)]
pub struct Screen {
    pub device: String,
    pub l: i32,
    pub t: i32,
    pub w: i32,
    pub h: i32,
    pub dpi: f32,
    pub primary: bool,
}
unsafe extern "system" fn collect(m: HMONITOR, _: HDC, _: *mut RECT, data: LPARAM) -> BOOL {
    let mut info: MONITORINFOEXW = zeroed();
    info.monitorInfo.cbSize = size_of::<MONITORINFOEXW>() as _;
    if GetMonitorInfoW(m, &mut info.monitorInfo) != 0 {
        let r = info.monitorInfo.rcMonitor;
        let mut dx = 96;
        let mut dy = 96;
        GetDpiForMonitor(m, MDT_EFFECTIVE_DPI, &mut dx, &mut dy);
        let device = String::from_utf16_lossy(
            &info.szDevice[..info.szDevice.iter().position(|&v| v == 0).unwrap_or(32)],
        );
        if r.right > r.left + 100 && r.bottom > r.top + 100 {
            (*(data as *mut Vec<Screen>)).push(Screen {
                device,
                l: r.left,
                t: r.top,
                w: r.right - r.left,
                h: r.bottom - r.top,
                dpi: (dx as f32 / 96.).clamp(0.5, 6.),
                primary: info.monitorInfo.dwFlags & 1 != 0,
            });
        }
    }
    1
}
pub unsafe fn screens(primary: bool) -> Vec<Screen> {
    let mut v = Vec::<Screen>::new();
    EnumDisplayMonitors(null_mut(), null(), Some(collect), &mut v as *mut _ as _);
    v.sort_by_key(|s| !s.primary);
    if primary {
        v.truncate(1);
    }
    v
}
impl Screen {
    pub fn full_screen(&self) -> bool {
        unsafe {
            let h = GetForegroundWindow();
            let mut r: RECT = zeroed();
            let mut class = [0u16; 128];
            let n = GetClassNameW(h, class.as_mut_ptr(), 128).max(0) as usize;
            !matches!(
                String::from_utf16_lossy(&class[..n]).as_str(),
                "Progman" | "WorkerW" | "Shell_TrayWnd" | "Windows.UI.Core.CoreWindow"
            ) && GetWindowLongW(h, GWL_STYLE) as u32 & WS_CAPTION == 0
                && GetWindowRect(h, &mut r) != 0
                && r.left <= self.l
                && r.right >= self.l + self.w
                && r.top <= self.t
                && r.bottom >= self.t + self.h
        }
    }
}
unsafe extern "system" fn proc(h: HWND, m: u32, w: WPARAM, l: LPARAM) -> LRESULT {
    match m {
        WM_MOUSEACTIVATE => MA_NOACTIVATE as isize,
        WM_CLOSE => {
            PostQuitMessage(0);
            0
        }
        WM_DISPLAYCHANGE | WM_DPICHANGED => {
            PostThreadMessageW(GetCurrentThreadId(), WM_APP + 17, 0, 0);
            0
        }
        _ => DefWindowProcW(h, m, w, l),
    }
}
pub unsafe fn register() -> bool {
    let c = WNDCLASSW {
        lpfnWndProc: Some(proc),
        hInstance: GetModuleHandleW(null()),
        lpszClassName: CLASS,
        hCursor: LoadCursorW(null_mut(), IDC_ARROW),
        ..zeroed()
    };
    RegisterClassW(&c) != 0
}
pub unsafe fn window(transparent: bool) -> HWND {
    CreateWindowExW(
        WS_EX_NOACTIVATE
            | WS_EX_TOOLWINDOW
            | WS_EX_LAYERED
            | if transparent {
                WS_EX_TRANSPARENT
            } else {
                WS_EX_TOPMOST
            },
        CLASS,
        windows_sys::w!("SunnyDock"),
        WS_POPUP,
        0,
        0,
        1,
        1,
        null_mut(),
        null_mut(),
        GetModuleHandleW(null()),
        null(),
    )
}

pub struct Surface {
    dc: HDC,
    bmp: HBITMAP,
    old: HGDIOBJ,
    bits: *mut u8,
    pub w: i32,
    pub h: i32,
}
impl Surface {
    pub unsafe fn new(w: i32, h: i32) -> Option<Self> {
        if !(1..=32768).contains(&w) || !(1..=4096).contains(&h) {
            return None;
        }
        let dc = CreateCompatibleDC(null_mut());
        if dc.is_null() {
            return None;
        }
        let mut info: BITMAPINFO = zeroed();
        info.bmiHeader = BITMAPINFOHEADER {
            biSize: size_of::<BITMAPINFOHEADER>() as _,
            biWidth: w,
            biHeight: -h,
            biPlanes: 1,
            biBitCount: 32,
            biCompression: BI_RGB,
            ..zeroed()
        };
        let mut bits = null_mut();
        let bmp = CreateDIBSection(dc, &info, DIB_RGB_COLORS, &mut bits, null_mut(), 0);
        if bmp.is_null() {
            DeleteDC(dc);
            return None;
        }
        let old = SelectObject(dc, bmp);
        Some(Self {
            dc,
            bmp,
            old,
            bits: bits as _,
            w,
            h,
        })
    }
    pub unsafe fn submit(&self, hwnd: HWND, x: i32, y: i32, frame: &[u8]) -> bool {
        if frame.len() != self.w as usize * self.h as usize * 4 {
            return false;
        }
        std::ptr::copy_nonoverlapping(frame.as_ptr(), self.bits, frame.len());
        let blend = BLENDFUNCTION {
            BlendOp: AC_SRC_OVER as _,
            BlendFlags: 0,
            SourceConstantAlpha: 255,
            AlphaFormat: AC_SRC_ALPHA as _,
        };
        UpdateLayeredWindow(
            hwnd,
            null_mut(),
            &POINT { x, y },
            &SIZE {
                cx: self.w,
                cy: self.h,
            },
            self.dc,
            &POINT { x: 0, y: 0 },
            0,
            &blend,
            ULW_ALPHA,
        ) != 0
    }
}
impl Drop for Surface {
    fn drop(&mut self) {
        unsafe {
            SelectObject(self.dc, self.old);
            DeleteObject(self.bmp);
            DeleteDC(self.dc);
        }
    }
}

// Reserve only the part not already reserved by Explorer. The transparent
// appbar is separate from the interactive window (which grows on hover).
#[derive(Default)]
pub struct Spacer {
    window: HWND,
    extra: i32,
    added: bool,
    explorer: HWND,
}
impl Spacer {
    unsafe fn data(&self) -> APPBARDATA {
        APPBARDATA {
            cbSize: size_of::<APPBARDATA>() as u32,
            hWnd: self.window,
            uEdge: ABE_BOTTOM,
            uCallbackMessage: WM_APP + 18,
            ..zeroed()
        }
    }
    unsafe fn remove(&mut self) {
        if self.added {
            SHAppBarMessage(ABM_REMOVE, &mut self.data());
            self.added = false;
        }
        self.extra = 0;
    }
    pub unsafe fn reserve(&mut self, s: &Screen, height: i32) {
        let explorer = FindWindowW(windows_sys::w!("Shell_TrayWnd"), null());
        if explorer.is_null() {
            return;
        }
        if self.explorer != explorer {
            self.explorer = explorer;
            self.added = false;
            self.extra = 0;
        }
        let m = MonitorFromPoint(
            POINT {
                x: s.l + 1,
                y: s.t + 1,
            },
            MONITOR_DEFAULTTONULL,
        );
        let mut info: MONITORINFO = zeroed();
        info.cbSize = size_of::<MONITORINFO>() as u32;
        if GetMonitorInfoW(m, &mut info) == 0 {
            return;
        }
        let bottom = s.t + s.h;
        let want = bottom - height;
        if info.rcWork.bottom == want && self.added {
            return;
        }
        let delta = (info.rcWork.bottom + self.extra).min(bottom) - want;
        if delta <= 0 {
            self.remove();
            return;
        }
        if self.window.is_null() {
            self.window = window(true);
            if self.window.is_null() {
                return;
            }
            SetLayeredWindowAttributes(self.window, 0, 0, LWA_ALPHA);
            SetWindowPos(
                self.window,
                HWND_BOTTOM,
                s.l,
                bottom - 1,
                s.w,
                1,
                SWP_NOACTIVATE,
            );
        }
        if !self.added {
            self.added = SHAppBarMessage(ABM_NEW, &mut self.data()) != 0;
            if !self.added {
                return;
            }
        }
        let mut d = self.data();
        d.rc = info.rcMonitor;
        d.rc.top = want;
        SHAppBarMessage(ABM_QUERYPOS, &mut d);
        if self.extra > 0 && d.rc.bottom == info.rcWork.bottom {
            d.rc.bottom += self.extra;
        }
        d.rc.top = d.rc.bottom - delta;
        if d.rc.top < s.t || d.rc.bottom > bottom {
            return;
        }
        SHAppBarMessage(ABM_SETPOS, &mut d);
        let r = d.rc;
        self.extra = r.bottom - r.top;
        SetWindowPos(
            self.window,
            HWND_BOTTOM,
            r.left,
            r.top,
            r.right - r.left,
            self.extra,
            SWP_NOACTIVATE | SWP_SHOWWINDOW,
        );
        SHAppBarMessage(ABM_WINDOWPOSCHANGED, &mut d);
    }
}
impl Drop for Spacer {
    fn drop(&mut self) {
        unsafe {
            self.remove();
            if !self.window.is_null() {
                DestroyWindow(self.window);
            }
        }
    }
}

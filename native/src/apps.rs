//! Windows application inventory. Only the scanner thread calls the shell for
//! metadata. The UI receives owned strings, window IDs and shared icon pixels.
use serde_json::Value;
use std::{
    collections::{HashMap, HashSet},
    ffi::c_void,
    fs,
    io::{self, Write},
    mem::{size_of, zeroed},
    path::{Path, PathBuf},
    ptr::{null, null_mut},
    sync::{Arc, OnceLock},
};
use windows_sys::{
    core::GUID,
    Win32::{
        Foundation::{CloseHandle, BOOL, HWND, LPARAM},
        Graphics::{
            Dwm::{DwmGetWindowAttribute, DWMWA_CLOAKED},
            Gdi::*,
        },
        Storage::Packaging::Appx::GetApplicationUserModelId,
        System::{
            Com::{CoInitializeEx, CoTaskMemFree, CoUninitialize, COINIT_APARTMENTTHREADED},
            Threading::*,
        },
        UI::{Shell::*, WindowsAndMessaging::*},
    },
};

const APPS: &str = "shell:appsfolder\\";
const EDGE: i32 = 64;
const BYTES: usize = (EDGE * EDGE * 4) as usize;
type Pixels = Arc<Vec<u8>>;

#[derive(Clone, Debug, Default)]
pub struct App {
    pub key: String,
    pub label: String,
    /// Original launch identity, including the shortcut's arguments.
    pub path: String,
    pub art: Option<PathBuf>,
    pub fallback: Option<Pixels>,
    pub windows: Vec<isize>,
    /// In windows order: HWND owner PID, GUI thread ID, application PID.
    /// ApplicationFrameHost can own the HWND on a packaged app's behalf.
    pub window_owners: Vec<(u32, u32, u32)>,
    pub active: bool,
    pub pinned: bool,
    pub own_settings: bool,
    pub(crate) own_links: Vec<String>,
}

const SETTINGS: &str = "SunnyDock 设置";
const STUDIO: &str = "SunnyDock 主题工作室";

// The shell and its adjacent helper are one app. Never match a similarly
// named program in another installation or a different working directory.
struct Installation {
    path: String,
    key: String,
    tools: String,
}
impl Installation {
    fn at(exe: &Path) -> Self {
        let path = exe
            .with_file_name("SunnyDock.exe")
            .to_string_lossy()
            .into_owned();
        let tools = exe.with_file_name("SunnyDock.Tools.exe");
        Self {
            key: Self::normalize(&path),
            tools: Self::normalize(&tools.to_string_lossy()),
            path,
        }
    }
    fn normalize(path: &str) -> String {
        path.strip_prefix(r"\\?\")
            .unwrap_or(path)
            .replace('/', "\\")
            .to_lowercase()
    }
    fn matches(&self, path: &str) -> bool {
        let key = Self::normalize(path);
        key == self.key || key == self.tools
    }
}
fn installation(path: &str) -> Option<&'static Installation> {
    static INSTALL: OnceLock<Option<Installation>> = OnceLock::new();
    let name = path.rsplit(['\\', '/']).next()?;
    if !name.eq_ignore_ascii_case("SunnyDock.exe")
        && !name.eq_ignore_ascii_case("SunnyDock.Tools.exe")
    {
        return None;
    }
    INSTALL
        .get_or_init(|| {
            std::env::current_exe()
                .ok()
                .map(|exe| Installation::at(&exe))
        })
        .as_ref()
        .filter(|install| install.matches(path))
}
fn settings_title(hwnd: isize) -> Option<&'static str> {
    let mut buf = [0u16; 80];
    unsafe {
        GetWindowTextW(hwnd as HWND, buf.as_mut_ptr(), buf.len() as i32);
    }
    match string(&buf).as_str() {
        SETTINGS => Some(SETTINGS),
        STUDIO => Some(STUDIO),
        _ => None,
    }
}

impl App {
    pub fn valid_window(&self, hwnd: isize) -> bool {
        let Some(i) = self.windows.iter().position(|&h| h == hwnd) else {
            return false;
        };
        let Some(&(owner, thread, application)) = self.window_owners.get(i) else {
            return false;
        };
        let h = hwnd as HWND;
        let mut current = 0;
        unsafe {
            if hwnd == 0
                || owner == 0
                || thread == 0
                || IsWindowVisible(h) == 0
                || GetWindowThreadProcessId(h, &mut current) != thread
                || current != owner
            {
                return false;
            }
            if owner != application {
                EnumChildWindows(h, Some(child_window), (&mut current as *mut u32) as LPARAM);
            }
            current == application
        }
    }
}

fn wide(text: &str) -> Vec<u16> {
    text.encode_utf16().chain(Some(0)).collect()
}
fn string(buf: &[u16]) -> String {
    String::from_utf16_lossy(&buf[..buf.iter().position(|&w| w == 0).unwrap_or(buf.len())])
}
fn explorer() -> PathBuf {
    PathBuf::from(std::env::var_os("SystemRoot").unwrap_or_else(|| r"C:\Windows".into()))
        .join("explorer.exe")
}
fn usable(s: &str) -> bool {
    !s.contains('\0') && (Path::new(s).is_absolute() || s.to_lowercase().starts_with(APPS))
}
fn read_json(path: &Path) -> io::Result<Value> {
    let text = fs::read_to_string(path)?;
    serde_json::from_str(text.trim_start_matches('\u{feff}'))
        .map_err(|_| io::ErrorKind::InvalidData.into())
}
fn pins(profile: &Path) -> io::Result<Vec<String>> {
    match read_json(&profile.join("pins.json")) {
        Ok(json) => serde_json::from_value(json).map_err(|_| io::ErrorKind::InvalidData.into()),
        Err(e) if e.kind() == io::ErrorKind::NotFound => {
            let mut list = vec![explorer().to_string_lossy().into_owned()];
            if let Some(dir) = std::env::var_os("APPDATA") {
                let bar = PathBuf::from(dir)
                    .join(r"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
                for name in ["Microsoft Edge.lnk", "微信.lnk"] {
                    let path = bar.join(name);
                    if path.is_file() {
                        list.push(path.to_string_lossy().into_owned());
                    }
                }
            }
            Ok(list)
        }
        Err(e) => Err(e),
    }
}
// Write in the same directory, preserve the old file if a write fails, and
// never replace a malformed preferences file with an empty profile.
fn save(profile: &Path, file: &str, value: &Value) -> io::Result<()> {
    fs::create_dir_all(profile)?;
    let dest = profile.join(file);
    let tmp = profile.join(format!("{}.{}.tmp", file, std::process::id()));
    let mut output = fs::OpenOptions::new()
        .write(true)
        .create_new(true)
        .open(&tmp)?;
    let result = (|| {
        output.write_all(value.to_string().as_bytes())?;
        output.sync_all()?;
        drop(output);
        fs::rename(&tmp, &dest)
    })();
    if result.is_err() {
        let _ = fs::remove_file(tmp);
    }
    result
}

pub fn pin(app: &App, profile: &Path) {
    if !usable(&app.path) {
        return;
    }
    let Ok(mut list) = pins(profile) else { return };
    let key = app.path.to_lowercase();
    let matches = |p: &String| {
        let raw = p.to_lowercase();
        raw == key
            || (app.own_settings && (installation(p).is_some() || app.own_links.contains(&raw)))
    };
    let present = list.iter().any(matches);
    // An older UI snapshot must not reverse a newer change on disk.
    if present != app.pinned {
        return;
    }
    if present {
        list.retain(|p| !matches(p));
    } else {
        list.push(app.path.clone());
    }
    if save(profile, "pins.json", &Value::from(list)).is_err() {
        eprintln!("Could not save pinned applications");
    }
}

pub fn move_app(apps: &[App], from: usize, to: usize, profile: &Path) {
    if from >= apps.len() || to >= apps.len() || from == to {
        return;
    }
    let mut config = match read_json(&profile.join("glass.json")) {
        Ok(v) if v.is_object() => v,
        Err(e) if e.kind() == io::ErrorKind::NotFound => crate::initial_config(profile),
        _ => return,
    };
    let mut order: Vec<String> = apps.iter().map(|a| a.key.clone()).collect();
    let key = order.remove(from);
    order.insert(to, key);
    if let Some(rest) = config["order"].as_array() {
        for old in rest.iter().filter_map(Value::as_str) {
            if order.len() >= apps.len() + 200 {
                break;
            }
            let old = installation(old).map_or_else(|| old.to_lowercase(), |own| own.key.clone());
            if !order.contains(&old) {
                order.push(old);
            }
        }
    }
    config["order"] = Value::from(order);
    if save(profile, "glass.json", &config).is_err() {
        eprintln!("Could not save application order");
    }
}

pub fn activate_window(hwnd: isize) {
    let h = hwnd as HWND;
    unsafe {
        if IsWindow(h) != 0 {
            if IsIconic(h) != 0 {
                ShowWindowAsync(h, SW_RESTORE);
            }
            SetForegroundWindow(h);
        }
    }
}
pub fn activate(app: &App) {
    // The scan is intentionally periodic. Do not minimize a window based
    // on a foreground snapshot taken before the user's last Alt+Tab.
    let foreground = unsafe { GetForegroundWindow() as isize };
    if app.valid_window(foreground) {
        if let Some(&other) = app
            .windows
            .iter()
            .rev()
            .find(|&&h| h != foreground && app.valid_window(h))
        {
            return activate_window(other);
        }
        unsafe {
            let h = foreground as HWND;
            if IsIconic(h) == 0 && GetForegroundWindow() == h && app.valid_window(foreground) {
                ShowWindowAsync(h, SW_MINIMIZE);
                return;
            }
        }
    }
    if let Some(&live) = app.windows.iter().find(|&&h| app.valid_window(h)) {
        activate_window(live);
    } else {
        launch(app);
    }
}
pub fn launch(app: &App) {
    if !usable(&app.path) {
        return;
    }
    let shell = app.path.to_lowercase().starts_with(APPS);
    if shell && app.path.contains('"') {
        return;
    }
    let path = if shell {
        wide(&explorer().to_string_lossy())
    } else {
        wide(&app.path)
    };
    let args = if shell {
        wide(&format!("\"{}\"", app.path))
    } else {
        vec![]
    };
    let result = unsafe {
        ShellExecuteW(
            null_mut(),
            null(),
            path.as_ptr(),
            if shell { args.as_ptr() } else { null() },
            null(),
            SW_SHOWNORMAL,
        )
    };
    if result as isize <= 32 {
        if let Some(&h) = app.windows.iter().find(|&&h| app.valid_window(h)) {
            activate_window(h);
        }
    }
}

fn class_name(h: HWND) -> String {
    let mut buf = [0u16; 128];
    unsafe {
        GetClassNameW(h, buf.as_mut_ptr(), buf.len() as i32);
    }
    string(&buf)
}
unsafe extern "system" fn child_window(h: HWND, param: LPARAM) -> BOOL {
    let pid = &mut *(param as *mut u32);
    let mut other = 0;
    GetWindowThreadProcessId(h, &mut other);
    if other != 0 && other != *pid && class_name(h) == "Windows.UI.Core.CoreWindow" {
        *pid = other;
        return 0;
    }
    1
}
unsafe extern "system" fn top_window(h: HWND, param: LPARAM) -> BOOL {
    if IsWindowVisible(h) == 0 {
        return 1;
    }
    let mut pid = 0;
    let thread = GetWindowThreadProcessId(h, &mut pid);
    let owner = pid;
    if thread == 0 || pid == 0 || pid == std::process::id() {
        return 1;
    }
    let ex = GetWindowLongW(h, GWL_EXSTYLE) as u32;
    if ex & WS_EX_APPWINDOW == 0
        && (ex & (WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW) != 0
            || !GetWindow(h, GW_OWNER).is_null()
            || GetWindowTextLengthW(h) == 0)
    {
        return 1;
    }
    let mut cloak = 0u32;
    if DwmGetWindowAttribute(h, DWMWA_CLOAKED as u32, (&mut cloak as *mut u32).cast(), 4) == 0
        && cloak != 0
    {
        return 1;
    }
    match class_name(h).as_str() {
        "Progman"
        | "WorkerW"
        | "Shell_TrayWnd"
        | "Shell_SecondaryTrayWnd"
        | "Windows.UI.Core.CoreWindow"
        | "#32768" => return 1,
        "ApplicationFrameWindow" => {
            let host = pid;
            EnumChildWindows(h, Some(child_window), (&mut pid as *mut u32) as LPARAM);
            if pid == host {
                return 1;
            }
        }
        _ => {}
    }
    let list = &mut *(param as *mut Vec<(isize, u32, u32, u32)>);
    list.push((h as isize, owner, thread, pid));
    1
}

fn process_path(pid: u32) -> Option<String> {
    let mut buf = [0u16; 2048];
    let mut length = buf.len() as u32;
    unsafe {
        let process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, 0, pid);
        if process.is_null() {
            return None;
        }
        let id = if GetApplicationUserModelId(process, &mut length, buf.as_mut_ptr()) == 0 {
            string(&buf)
        } else {
            String::new()
        };
        let path = if id.contains('!') {
            Some(format!("shell:AppsFolder\\{}", id))
        } else {
            length = buf.len() as u32;
            (QueryFullProcessImageNameW(process, PROCESS_NAME_WIN32, buf.as_mut_ptr(), &mut length)
                != 0)
                .then(|| string(&buf))
        };
        CloseHandle(process);
        path
    }
}

// IShellItem2::GetString(PKEY_Link_TargetParsingPath) works for .lnk files
// and desktop apps pinned by AppsFolder identity. Never launch this resolved
// target directly: the original shell item can carry arguments/working dir.
fn target(path: &str) -> Option<String> {
    #[repr(C)]
    struct PropertyKey {
        fmtid: GUID,
        pid: u32,
    }
    #[repr(C)]
    struct ItemVtable {
        unknown: [usize; 2],
        release: unsafe extern "system" fn(*mut c_void) -> u32,
        methods: [usize; 14],
        get_string:
            unsafe extern "system" fn(*mut c_void, *const PropertyKey, *mut *mut u16) -> i32,
    }
    const IID: GUID = GUID::from_u128(0x7e9fb0d3_919f_4307_ab2e_9b1860310c93);
    let key = PropertyKey {
        fmtid: PSGUID_LINK,
        pid: PID_LINK_TARGET,
    };
    let mut item = null_mut();
    unsafe {
        if SHCreateItemFromParsingName(wide(path).as_ptr(), null_mut(), &IID, &mut item) < 0
            || item.is_null()
        {
            return None;
        }
        let vt = &**(item as *const *const ItemVtable);
        let mut value = null_mut();
        let hr = (vt.get_string)(item, &key, &mut value);
        (vt.release)(item);
        if hr < 0 || value.is_null() {
            return None;
        }
        let mut n = 0;
        while n < 32768 && *value.add(n) != 0 {
            n += 1;
        }
        let result = String::from_utf16_lossy(std::slice::from_raw_parts(value, n));
        CoTaskMemFree(value.cast());
        (!result.is_empty()).then_some(result)
    }
}

// Draw over black and white to recover premultiplied coverage for both
// legacy mask icons and 32-bit alpha icons, without relying on GDI's alpha byte.
unsafe fn raster(icon: HICON) -> Option<Pixels> {
    if icon.is_null() {
        return None;
    }
    let dc = CreateCompatibleDC(null_mut());
    if dc.is_null() {
        return None;
    }
    let mut info: BITMAPINFO = zeroed();
    info.bmiHeader.biSize = size_of::<BITMAPINFOHEADER>() as u32;
    info.bmiHeader.biWidth = EDGE;
    info.bmiHeader.biHeight = -EDGE;
    info.bmiHeader.biPlanes = 1;
    info.bmiHeader.biBitCount = 32;
    info.bmiHeader.biCompression = BI_RGB;
    let mut bits = null_mut();
    let dib = CreateDIBSection(dc, &info, DIB_RGB_COLORS, &mut bits, null_mut(), 0);
    if dib.is_null() {
        DeleteDC(dc);
        return None;
    }
    let old = SelectObject(dc, dib);
    let result = (|| {
        if old.is_null() || bits.is_null() {
            return None;
        }
        let draw = |value: u8| {
            std::ptr::write_bytes(bits.cast::<u8>(), value, BYTES);
            let ok = DrawIconEx(dc, 0, 0, icon, EDGE, EDGE, 0, null_mut(), DI_NORMAL) != 0;
            GdiFlush();
            ok
        };
        if !draw(0) {
            return None;
        }
        let mut out = std::slice::from_raw_parts(bits.cast::<u8>(), BYTES).to_vec();
        if !draw(255) {
            return None;
        }
        let white = std::slice::from_raw_parts(bits.cast::<u8>(), BYTES);
        for (b, w) in out.chunks_exact_mut(4).zip(white.chunks_exact(4)) {
            let a = 255 - w[1].saturating_sub(b[1]);
            for c in &mut b[..3] {
                *c = (*c).min(a);
            }
            b[3] = a;
        }
        out.chunks_exact(4).any(|c| c[3] > 0).then(|| Arc::new(out))
    })();
    if !old.is_null() {
        SelectObject(dc, old);
    }
    DeleteObject(dib);
    DeleteDC(dc);
    result
}

fn file_icon(path: &str) -> (String, Option<Pixels>) {
    let key = path.to_lowercase();
    let name = wide(path);
    let mut label = Path::new(path)
        .file_stem()
        .unwrap_or_default()
        .to_string_lossy()
        .into_owned();
    unsafe {
        if key.ends_with(".exe") {
            if label.eq_ignore_ascii_case("explorer") {
                label = "文件资源管理器".into();
            } else if label.eq_ignore_ascii_case("weixin") {
                label = "微信".into();
            }
            let mut icon = null_mut();
            if PrivateExtractIconsW(name.as_ptr(), 0, EDGE, EDGE, &mut icon, null_mut(), 1, 0) == 1
                && !icon.is_null()
            {
                let pixels = raster(icon);
                DestroyIcon(icon);
                if pixels.is_some() {
                    return (label, pixels);
                }
            }
        }
        let mut pidl = null_mut();
        let mut flags = SHGFI_ICON | SHGFI_LARGEICON | SHGFI_DISPLAYNAME;
        let shell = key.starts_with(APPS);
        let arg = if shell {
            if SHParseDisplayName(name.as_ptr(), null_mut(), &mut pidl, 0, null_mut()) < 0
                || pidl.is_null()
            {
                return (label, None);
            }
            flags |= SHGFI_PIDL;
            pidl.cast::<u16>() as *const u16
        } else {
            name.as_ptr()
        };
        let mut info: SHFILEINFOW = zeroed();
        SHGetFileInfoW(arg, 0, &mut info, size_of::<SHFILEINFOW>() as u32, flags);
        if !pidl.is_null() {
            CoTaskMemFree(pidl.cast());
        }
        let title = string(&info.szDisplayName);
        if !title.is_empty() && !key.ends_with(".exe") {
            label = title;
        }
        let pixels = raster(info.hIcon);
        if !info.hIcon.is_null() {
            DestroyIcon(info.hIcon);
        }
        (label, pixels)
    }
}

fn window_icon(h: isize) -> Option<Pixels> {
    unsafe {
        let mut icon = 0usize;
        SendMessageTimeoutW(
            h as HWND,
            WM_GETICON,
            ICON_BIG as usize,
            0,
            SMTO_ABORTIFHUNG | SMTO_ERRORONEXIT,
            40,
            &mut icon,
        );
        if icon == 0 {
            icon = GetClassLongPtrW(h as HWND, GCLP_HICON);
        }
        // Window and class icons are borrowed, not owned by the scanner.
        raster(icon as HICON)
    }
}

fn artwork(profile: &Path, map: &Value, keys: &[&str]) -> Option<PathBuf> {
    let resolve = |key: &str| {
        let file = map.get(key)?.as_str()?;
        if file.is_empty() || file.contains(['\\', '/', ':', '\0']) || file == "." || file == ".." {
            return None;
        }
        let path = profile.join("icons").join(file);
        path.is_file().then_some(path)
    };
    for key in keys {
        if let Some(path) = resolve(key) {
            return Some(path);
        }
    }
    for key in keys {
        if key.ends_with(".exe") {
            if let Some(path) = resolve(&format!("file:{}", key.rsplit('\\').next()?)) {
                return Some(path);
            }
        }
    }
    None
}

struct Metadata {
    label: String,
    key: String,
    icon: Option<Pixels>,
    tried_window: bool,
}
impl Metadata {
    fn load(path: &str) -> Self {
        let raw = path.to_lowercase();
        let key = if raw == "shell:appsfolder\\microsoft.windows.explorer" {
            explorer().to_string_lossy().to_lowercase()
        } else if raw.ends_with(".lnk") || (raw.starts_with(APPS) && !raw.contains('!')) {
            target(path)
                .filter(|s| s.to_lowercase().ends_with(".exe"))
                .map(|s| s.to_lowercase())
                .unwrap_or(raw)
        } else {
            raw
        };
        let (label, icon) = if installation(&key).is_some() {
            (SETTINGS.into(), None)
        } else {
            file_icon(path)
        };
        Self {
            label,
            key,
            icon,
            tried_window: false,
        }
    }
}

// Shell extensions and their COM apartment belong to the persistent scan
// thread. Releasing and loading them on every poll can block the next scan.
struct Apartment(bool);
impl Drop for Apartment {
    fn drop(&mut self) {
        if self.0 {
            unsafe {
                CoUninitialize();
            }
        }
    }
}
thread_local! {
    static SHELL_APARTMENT:Apartment=Apartment(unsafe{CoInitializeEx(null(),COINIT_APARTMENTTHREADED as u32)>=0});
}

#[derive(Default)]
pub struct Scanner {
    metadata: HashMap<String, Metadata>,
    order: Vec<String>,
}
impl Scanner {
    pub fn new() -> Self {
        Self::default()
    }
    pub fn scan(&mut self, profile: &Path, config: &Value) -> Vec<App> {
        SHELL_APARTMENT.with(|_| {});
        let mut windows: Vec<(isize, u32, u32, u32)> = Vec::new();
        let fg = unsafe { GetForegroundWindow() as isize };
        unsafe {
            EnumWindows(
                Some(top_window),
                (&mut windows as *mut Vec<(isize, u32, u32, u32)>) as LPARAM,
            );
        }
        let mut paths = HashMap::<u32, Option<String>>::new();
        let mut result = Vec::<App>::new();
        let mut pinned = HashSet::new();
        let mut identities = HashMap::<String, Vec<usize>>::new();
        let mut settings_slot: Option<usize> = None;
        for path in pins(profile).unwrap_or_default() {
            if !usable(&path) || !pinned.insert(path.to_lowercase()) {
                continue;
            }
            let meta = self
                .metadata
                .entry(path.clone())
                .or_insert_with(|| Metadata::load(&path));
            if let Some(own) = installation(&meta.key) {
                let slot = *settings_slot.get_or_insert_with(|| {
                    identities
                        .entry(own.key.clone())
                        .or_default()
                        .push(result.len());
                    result.push(App {
                        key: own.key.clone(),
                        path: own.path.clone(),
                        label: SETTINGS.into(),
                        own_settings: true,
                        pinned: true,
                        ..App::default()
                    });
                    result.len() - 1
                });
                result[slot].own_links.push(path.to_lowercase());
                continue;
            }
            identities
                .entry(meta.key.clone())
                .or_default()
                .push(result.len());
            result.push(App {
                key: meta.key.clone(),
                path,
                pinned: true,
                ..App::default()
            });
        }
        // Do not merge unrelated shortcuts sharing the same host executable.
        let mut running = HashMap::new();
        for (identity, indexes) in identities {
            if indexes.len() == 1 {
                running.insert(identity, indexes[0]);
            } else {
                for i in indexes {
                    let app = &mut result[i];
                    app.key = app.path.to_lowercase();
                    if app.key == identity {
                        running.insert(identity.clone(), i);
                    }
                }
            }
        }
        for (hwnd, owner, thread, pid) in windows {
            let Some(path) = paths
                .entry(pid)
                .or_insert_with(|| process_path(pid))
                .as_ref()
            else {
                continue;
            };
            let mut key = path.to_lowercase();
            let mut title = None;
            let mut launch = path.as_str();
            if let Some(own) = installation(path) {
                // The short-lived Start, quick settings and tray hosts must
                // never show a running-app marker on the settings tile.
                let Some(caption) = settings_title(hwnd) else {
                    continue;
                };
                title = Some(caption);
                key = own.key.clone();
                launch = &own.path;
            }
            if key.contains("microsoft.lockapp_")
                || key.contains("microsoftwindows.client.cbs_")
                || matches!(
                    key.rsplit('\\').next(),
                    Some(
                        "textinputhost.exe"
                            | "lockapp.exe"
                            | "logonui.exe"
                            | "applicationframehost.exe"
                    )
                )
            {
                continue;
            }
            let i = *running.entry(key.clone()).or_insert_with(|| {
                result.push(App {
                    key,
                    path: launch.to_owned(),
                    ..App::default()
                });
                result.len() - 1
            });
            if let Some(caption) = title {
                let app = &mut result[i];
                app.own_settings = true;
                app.path = launch.to_owned();
                app.label = if app.windows.is_empty() || app.label == caption {
                    caption.into()
                } else {
                    "SunnyDock".into()
                };
            }
            result[i].windows.push(hwnd);
            result[i].window_owners.push((owner, thread, pid));
            result[i].active |= hwnd == fg;
        }
        for app in &mut result {
            if app.own_settings {
                continue;
            }
            let data = self
                .metadata
                .entry(app.path.clone())
                .or_insert_with(|| Metadata::load(&app.path));
            app.label = data.label.clone();
            app.art = artwork(
                profile,
                &config["art"],
                &[&app.path.to_lowercase(), &app.key, &data.key],
            );
            if data.icon.is_none() && !data.tried_window && !app.windows.is_empty() {
                data.tried_window = true;
                data.icon = window_icon(app.windows[0]);
            }
            app.fallback = data.icon.clone();
        }
        if self.metadata.len() > 192 {
            let live: HashSet<&str> = result.iter().map(|a| a.path.as_str()).collect();
            self.metadata.retain(|path, _| live.contains(path.as_str()));
        }
        // Foreground changes reorder EnumWindows. Keep the visual sequence
        // stable unless the user has explicitly reordered a tile.
        let mut preferred = HashMap::new();
        if let Some(order) = config["order"].as_array() {
            for (i, item) in order.iter().filter_map(Value::as_str).enumerate() {
                let key =
                    installation(item).map_or_else(|| item.to_lowercase(), |own| own.key.clone());
                preferred.entry(key).or_insert(i);
            }
        }
        result.sort_by_key(|a| {
            let index = preferred.get(&a.key).copied().unwrap_or(usize::MAX);
            let previous = if a.pinned {
                0
            } else {
                self.order
                    .iter()
                    .position(|k| k == &a.key)
                    .unwrap_or(usize::MAX)
            };
            (index, !a.pinned, previous)
        });
        self.order = result.iter().map(|a| a.key.clone()).collect();
        result
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use serde_json::json;
    #[test]
    fn settings_belongs_only_to_this_installation() {
        let own = Installation::at(Path::new(r"C:\Programs\SunnyDock\SunnyDock.exe"));
        assert!(own.matches(r"c:\programs\SunnyDock\SunnyDock.Tools.exe"));
        assert!(own.matches(r"\\?\C:\Programs\SunnyDock\SunnyDock.exe"));
        assert!(!own.matches(r"C:\Archive\SunnyDock\SunnyDock.Tools.exe"));
        assert!(!own.matches(r"C:\Programs\SunnyDock\Other.exe"));
    }
    #[test]
    fn independent_profile() {
        let profile =
            std::env::temp_dir().join(format!("SunnyDock-scan-test-{}", std::process::id()));
        fs::create_dir(&profile).unwrap();
        fs::create_dir(profile.join("icons")).unwrap();
        let icon = profile.join("icons").join("test.png");
        fs::write(&icon, []).unwrap();
        let config = json!({"art":{"file:fixture.exe":"test.png"},"order":["closed"],"clock":2});
        save(&profile, "glass.json", &config).unwrap();
        save(&profile, "pins.json", &json!([])).unwrap();
        let mut app = App {
            key: r"c:\tools\fixture.exe".into(),
            path: r"C:\Folder\Original.lnk".into(),
            ..App::default()
        };
        assert_eq!(
            artwork(&profile, &config["art"], &[&app.key]),
            Some(icon.clone())
        );
        assert_eq!(
            artwork(
                &profile,
                &json!({"file:fixture.exe":"..\\glass.json"}),
                &[&app.key]
            ),
            None
        );
        pin(&app, &profile);
        pin(&app, &profile);
        assert_eq!(pins(&profile).unwrap(), vec![app.path.clone()]);
        app.pinned = true;
        pin(&app, &profile);
        assert!(pins(&profile).unwrap().is_empty());
        let other = App {
            key: "other".into(),
            ..App::default()
        };
        move_app(&[app.clone(), other], 0, 1, &profile);
        let saved = read_json(&profile.join("glass.json")).unwrap();
        assert_eq!(saved["order"], json!(["other", app.key, "closed"]));
        assert_eq!(saved["art"], config["art"]);
        assert_eq!(saved["clock"], 2);
        fs::remove_file(icon).unwrap();
        fs::remove_dir(profile.join("icons")).unwrap();
        fs::remove_file(profile.join("glass.json")).unwrap();
        fs::remove_file(profile.join("pins.json")).unwrap();
        fs::remove_dir(profile).unwrap();
    }
}

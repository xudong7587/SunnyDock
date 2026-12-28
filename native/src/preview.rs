//! A single non-activating HWND for the whole shelf. DWM owns the live
//! thumbnails; the small background bitmap contains only card titles.
use std::{
    mem::zeroed,
    ptr::{null, null_mut},
};
use windows_sys::Win32::{
    Foundation::{HWND, RECT, SIZE},
    Graphics::{Dwm::*, Gdi::*},
    System::{
        LibraryLoader::GetModuleHandleW,
        SystemServices::{SS_BITMAP, SS_CENTERIMAGE, SS_NOTIFY},
    },
    UI::WindowsAndMessaging::*,
};

struct Card {
    source: isize,
    pid: u32,
    thumb: isize,
    cell: RECT,
}
impl Card {
    fn valid(&self) -> bool {
        let mut current = 0;
        unsafe {
            IsWindowVisible(self.source as HWND) != 0
                && GetWindowThreadProcessId(self.source as HWND, &mut current) != 0
                && current == self.pid
        }
    }
    unsafe fn attach(&mut self, host: HWND, pad: i32, title: i32) {
        let mut thumb = 0;
        if !self.valid() || DwmRegisterThumbnail(host, self.source as HWND, &mut thumb) < 0 {
            return;
        }
        let mut size = SIZE { cx: 0, cy: 0 };
        if DwmQueryThumbnailSourceSize(thumb, &mut size) < 0 || size.cx < 2 || size.cy < 2 {
            DwmUnregisterThumbnail(thumb);
            return;
        }
        let w = self.cell.right - self.cell.left - 2 * pad;
        let h = self.cell.bottom - self.cell.top - title - pad;
        let ratio = (w as f32 / size.cx as f32).min(h as f32 / size.cy as f32);
        let pw = (size.cx as f32 * ratio).round() as i32;
        let ph = (size.cy as f32 * ratio).round() as i32;
        let x = self.cell.left + pad + (w - pw) / 2;
        let y = self.cell.top + title + (h - ph) / 2;
        let mut props: DWM_THUMBNAIL_PROPERTIES = zeroed();
        props.dwFlags = DWM_TNP_VISIBLE | DWM_TNP_RECTDESTINATION | DWM_TNP_OPACITY;
        props.rcDestination = RECT {
            left: x,
            top: y,
            right: x + pw,
            bottom: y + ph,
        };
        props.opacity = 255;
        props.fVisible = 1;
        if DwmUpdateThumbnailProperties(thumb, &props) < 0 {
            DwmUnregisterThumbnail(thumb);
        } else {
            self.thumb = thumb;
        }
    }
}

pub struct Shelf {
    host: HWND,
    background: HBITMAP,
    bounds: RECT,
    cards: Vec<Card>,
}
fn inside(r: &RECT, x: i32, y: i32) -> bool {
    x >= r.left && x < r.right && y >= r.top && y < r.bottom
}

impl Shelf {
    /// Screen-space physical coordinates. Keep one row and at most five
    /// registrations even when a process owns dozens of windows.
    pub fn new(
        windows: &[isize],
        center: i32,
        top: i32,
        left: i32,
        right: i32,
        dpi: f32,
    ) -> Option<Self> {
        let px = |dip: f32| (dip * dpi.clamp(0.75, 5.)).round() as i32;
        let margin = px(10.);
        let available = right - left - 2 * margin;
        if !dpi.is_finite() || available < px(96.) {
            return None;
        }
        let max = (available / px(152.)).clamp(1, 5) as usize;
        let mut cards = Vec::new();
        for &source in windows {
            let mut pid = 0;
            unsafe {
                if IsWindowVisible(source as HWND) == 0
                    || GetWindowThreadProcessId(source as HWND, &mut pid) == 0
                {
                    continue;
                }
            }
            if pid == std::process::id() || cards.iter().any(|c: &Card| c.source == source) {
                continue;
            }
            cards.push(Card {
                source,
                pid,
                thumb: 0,
                cell: RECT {
                    left: 0,
                    right: 0,
                    top: 0,
                    bottom: 0,
                },
            });
            if cards.len() == max {
                break;
            }
        }
        if cards.is_empty() {
            return None;
        }
        let count = cards.len() as i32;
        let gap = px(6.);
        let card_w =
            ((available - (count + 1) * gap) / count).min(px(if count == 1 { 250. } else { 206. }));
        let title = px(27.);
        let height = 2 * gap + title + card_w * 3 / 5;
        let width = count * card_w + (count + 1) * gap;
        let x = (center - width / 2).clamp(left + margin, right - margin - width);
        let y = top - height - px(14.);
        let bounds = RECT {
            left: x,
            top: y,
            right: x + width,
            bottom: y + height,
        };
        unsafe {
            let host = CreateWindowExW(
                WS_EX_TOOLWINDOW | WS_EX_TOPMOST | WS_EX_NOACTIVATE,
                windows_sys::w!("STATIC"),
                null(),
                WS_POPUP | SS_BITMAP | SS_CENTERIMAGE | SS_NOTIFY,
                x,
                y,
                width,
                height,
                null_mut(),
                null_mut(),
                GetModuleHandleW(null()),
                null(),
            );
            if host.is_null() {
                return None;
            }
            let mut shelf = Shelf {
                host,
                background: null_mut(),
                bounds,
                cards,
            };
            for (attr, val) in [
                (DWMWA_WINDOW_CORNER_PREFERENCE, DWMWCP_ROUND as u32),
                (DWMWA_BORDER_COLOR, DWMWA_COLOR_NONE),
                (DWMWA_TRANSITIONS_FORCEDISABLED, 1),
            ] {
                DwmSetWindowAttribute(host, attr as u32, (&val as *const u32).cast(), 4);
            }
            for (i, card) in shelf.cards.iter_mut().enumerate() {
                let start = gap + (card_w + gap) * i as i32;
                card.cell = RECT {
                    left: start,
                    top: gap,
                    right: start + card_w,
                    bottom: height - gap,
                };
                card.attach(host, gap, title);
            }
            shelf.background = shelf.labels(width, height, title, gap, px(12.));
            if shelf.background.is_null() {
                return None;
            }
            SendMessageW(
                host,
                STM_SETIMAGE,
                IMAGE_BITMAP as usize,
                shelf.background as isize,
            );
            SetWindowPos(
                host,
                HWND_TOPMOST,
                x,
                y,
                width,
                height,
                SWP_NOACTIVATE | SWP_SHOWWINDOW,
            );
            Some(shelf)
        }
    }
    unsafe fn labels(&self, width: i32, height: i32, title: i32, pad: i32, size: i32) -> HBITMAP {
        let screen = GetDC(null_mut());
        if screen.is_null() {
            return null_mut();
        }
        let dc = CreateCompatibleDC(screen);
        let bitmap = CreateCompatibleBitmap(screen, width, height);
        ReleaseDC(null_mut(), screen);
        if dc.is_null() || bitmap.is_null() {
            if !dc.is_null() {
                DeleteDC(dc);
            }
            if !bitmap.is_null() {
                DeleteObject(bitmap);
            }
            return null_mut();
        }
        let old = SelectObject(dc, bitmap);
        let font = CreateFontW(
            -size,
            0,
            0,
            0,
            500,
            0,
            0,
            0,
            DEFAULT_CHARSET as u32,
            0,
            0,
            CLEARTYPE_QUALITY as u32,
            0,
            windows_sys::w!("Microsoft YaHei UI"),
        );
        if !font.is_null() {
            SelectObject(dc, font);
        }
        let brush = GetStockObject(DC_BRUSH);
        SelectObject(dc, brush);
        SelectObject(dc, GetStockObject(DC_PEN));
        SetDCBrushColor(dc, 0x00231e1a);
        FillRect(
            dc,
            &RECT {
                left: 0,
                top: 0,
                right: width,
                bottom: height,
            },
            brush,
        );
        SetDCPenColor(dc, 0x00453b34);
        SetDCBrushColor(dc, 0x00352c26);
        SetBkMode(dc, TRANSPARENT as i32);
        SetTextColor(dc, 0x00fffaf5);
        for card in &self.cards {
            let r = card.cell;
            RoundRect(dc, r.left, r.top, r.right, r.bottom, 2 * pad, 2 * pad);
            let mut buf = [0u16; 256];
            let n = GetWindowTextW(card.source as HWND, buf.as_mut_ptr(), buf.len() as i32);
            let mut caption = RECT {
                left: r.left + pad,
                right: r.right - pad,
                top: r.top,
                bottom: if card.thumb == 0 {
                    r.bottom
                } else {
                    r.top + title
                },
            };
            let text = if n > 0 {
                buf.as_ptr()
            } else {
                windows_sys::w!("窗口")
            };
            DrawTextW(
                dc,
                text,
                -1,
                &mut caption,
                DT_CENTER | DT_VCENTER | DT_NOPREFIX | DT_END_ELLIPSIS | DT_SINGLELINE,
            );
        }
        SelectObject(dc, old);
        DeleteDC(dc);
        if !font.is_null() {
            DeleteObject(font);
        }
        bitmap
    }
    pub fn contains(&self, x: i32, y: i32) -> bool {
        inside(&self.bounds, x, y)
    }
    pub fn click(&self, x: i32, y: i32, middle: bool) {
        let (x, y) = (x - self.bounds.left, y - self.bounds.top);
        if let Some(card) = self.cards.iter().find(|card| inside(&card.cell, x, y)) {
            if !card.valid() {
                return;
            }
            if middle {
                unsafe {
                    PostMessageW(card.source as HWND, WM_CLOSE, 0, 0);
                }
            } else {
                crate::apps::activate_window(card.source);
            }
        }
    }
}
impl Drop for Shelf {
    fn drop(&mut self) {
        unsafe {
            for c in &self.cards {
                if c.thumb != 0 {
                    DwmUnregisterThumbnail(c.thumb);
                }
            }
            // STATIC can return a private copy of a bitmap. Dispose it as
            // well as the original after detaching the control's image.
            if IsWindow(self.host) != 0 {
                let shown =
                    SendMessageW(self.host, STM_SETIMAGE, IMAGE_BITMAP as usize, 0) as HBITMAP;
                DestroyWindow(self.host);
                if !shown.is_null() && shown != self.background {
                    DeleteObject(shown);
                }
            }
            if !self.background.is_null() {
                DeleteObject(self.background);
            }
        }
    }
}

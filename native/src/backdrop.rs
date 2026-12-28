//! Edge colours for a stationary plate. The scan worker owns timing and
//! fallback decisions. Only per-column averages leave this module.
use std::{
    mem::{size_of, zeroed},
    ptr::null_mut,
};
use windows_sys::Win32::{
    Foundation::{POINT, RECT},
    Graphics::Gdi::*,
};

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Edges {
    pub top: Vec<u32>,
    pub bottom: Vec<u32>,
}

fn rgb(pixel: u32) -> [u64; 3] {
    [pixel >> 16, pixel >> 8, pixel].map(|v| (v & 255) as u64)
}

fn mean([r, g, b]: [u64; 3], count: usize) -> u32 {
    let n = count as u64;
    ((r / n) << 16 | (g / n) << 8 | b / n) as u32
}

fn delta(a: u32, other: u32) -> u64 {
    let [r, g, b] = rgb(a);
    let [x, y, z] = rgb(other);
    r.abs_diff(x) + g.abs_diff(y) + b.abs_diff(z)
}

impl Edges {
    // Match DesktopFrame.EdgeColors.Differs: ignore minor readback noise
    // but notice a small, sharply contrasting area moving behind the Dock.
    pub fn differs(&self, old: &Self) -> bool {
        let width = self.top.len();
        if [self.bottom.len(), old.top.len(), old.bottom.len()] != [width; 3] {
            return true;
        }
        let mut total = 0;
        let mut peaks = 0;
        for x in 0..width {
            let d = delta(self.top[x], old.top[x]) + delta(self.bottom[x], old.bottom[x]);
            total += d;
            if d >= 100 {
                peaks += 1;
            }
            if total > width as u64 * 21 || peaks >= 6 {
                return true;
            }
        }
        false
    }

    pub fn blurred(&self, radius: usize) -> Self {
        Self {
            top: blur(&self.top, radius),
            bottom: blur(&self.bottom, radius),
        }
    }
}

// A sliding box costs one add and one subtract per column, independent of
// the radius. Normalize clipped ends using only the columns on this plate.
fn blur(line: &[u32], radius: usize) -> Vec<u32> {
    if radius == 0 || line.len() < 2 {
        return line.to_vec();
    }
    let mut output = Vec::with_capacity(line.len());
    let mut sum = [0; 3];
    let (mut left, mut right) = (0, 0);
    for x in 0..line.len() {
        let end = x.saturating_add(radius).min(line.len() - 1);
        while right <= end {
            let c = rgb(line[right]);
            for i in 0..3 {
                sum[i] += c[i];
            }
            right += 1;
        }
        if left < x.saturating_sub(radius) {
            let c = rgb(line[left]);
            for i in 0..3 {
                sum[i] -= c[i];
            }
            left += 1;
        }
        output.push(mean(sum, right - left));
    }
    output
}

fn columns(band: &[u32], width: usize) -> Vec<u32> {
    (0..width)
        .map(|x| {
            let mut sum = [0; 3];
            for row in band.chunks_exact(width) {
                let c = rgb(row[x]);
                for i in 0..3 {
                    sum[i] += c[i];
                }
            }
            mean(sum, band.len() / width)
        })
        .collect()
}

// Leave one physical pixel clear on each side. A gap too small for a
// three-row average uses the upper colours, even on stacked monitors.
fn bands(plate: RECT, monitor: RECT, gap: i32) -> Option<(i32, i32, i32)> {
    let upper = plate.top.checked_sub(5)?;
    if plate.left < monitor.left
        || plate.right > monitor.right
        || upper < monitor.top
        || plate.bottom > monitor.bottom
    {
        return None;
    }
    let available = gap.min(monitor.bottom.saturating_sub(plate.bottom));
    let rows = if available >= 4 {
        (available - 1).min(4)
    } else {
        0
    };
    Some((upper, plate.bottom.saturating_add(1), rows))
}

/// All coordinates, dimensions and the free space below the plate are in
/// physical pixels. A failed or out-of-bounds read returns no colours.
pub fn sample(x: i32, y: i32, width: i32, height: i32, gap: i32) -> Option<Edges> {
    if !(1..=12288).contains(&width)
        || height <= 0
        || i64::from(width) * i64::from(height) > 16_000_000
        || gap < 0
    {
        return None;
    }
    let plate = RECT {
        left: x,
        top: y,
        right: x.checked_add(width)?,
        bottom: y.checked_add(height)?,
    };
    unsafe {
        let monitor = MonitorFromPoint(POINT { x, y }, MONITOR_DEFAULTTONULL);
        let mut info: MONITORINFO = zeroed();
        info.cbSize = size_of::<MONITORINFO>() as u32;
        if monitor.is_null() || GetMonitorInfoW(monitor, &mut info) == 0 {
            return None;
        }
        let (upper, lower, rows) = bands(plate, info.rcMonitor, gap)?;
        let screen = GetDC(null_mut());
        if screen.is_null() {
            return None;
        }
        let dc = CreateCompatibleDC(screen);
        if dc.is_null() {
            ReleaseDC(null_mut(), screen);
            return None;
        }
        // One temporary top-down BGRX strip, never a plate-sized bitmap.
        let mut dib: BITMAPINFO = zeroed();
        dib.bmiHeader.biSize = size_of::<BITMAPINFOHEADER>() as u32;
        dib.bmiHeader.biWidth = width;
        dib.bmiHeader.biHeight = -4;
        dib.bmiHeader.biPlanes = 1;
        dib.bmiHeader.biBitCount = 32;
        dib.bmiHeader.biCompression = BI_RGB;
        let mut bits = null_mut();
        let bitmap = CreateDIBSection(dc, &dib, DIB_RGB_COLORS, &mut bits, null_mut(), 0);
        let result = if bitmap.is_null() || bits.is_null() {
            None
        } else {
            let old = SelectObject(dc, bitmap);
            if old.is_null() || old as isize == -1 {
                None
            } else {
                // GDI may leave the reserved fourth byte of BGRX untouched.
                let data = bits.cast::<u32>();
                std::ptr::write_bytes(data, 0, width as usize * 4);
                let read = |start: i32, count: i32| {
                    let ok = BitBlt(dc, 0, 0, width, count, screen, x, start, SRCCOPY) != 0;
                    let flushed = GdiFlush() != 0;
                    let len = (width * count) as usize;
                    let averages = (ok && flushed)
                        .then(|| columns(std::slice::from_raw_parts(data, len), width as usize));
                    std::ptr::write_bytes(data, 0, len);
                    averages
                };
                let edges = read(upper, 4).and_then(|top| {
                    let bottom = if rows == 0 {
                        top.clone()
                    } else {
                        read(lower, rows)?
                    };
                    Some(Edges { top, bottom })
                });
                SelectObject(dc, old);
                edges
            }
        };
        if !bitmap.is_null() {
            DeleteObject(bitmap);
        }
        DeleteDC(dc);
        ReleaseDC(null_mut(), screen);
        result
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn averages_do_not_mix_columns_or_use_alpha() {
        let band = [
            0xff0000ff, 0x00ff0000, 0x0000ff00, 0x11ff0000, 0x00ff0000, 0x22ff0000,
        ];
        assert_eq!(columns(&band, 2), [0x555555, 0xff0000]);
    }

    #[test]
    fn blur_clips_the_window_and_keeps_edges_separate() {
        let edges = Edges {
            top: vec![0xff0000, 0, 0, 0x0000ff],
            bottom: vec![0x00ff00; 4],
        };
        assert_eq!(edges.blurred(0), edges);
        let soft = edges.blurred(1);
        assert_eq!(soft.top, [0x7f0000, 0x550000, 0x000055, 0x00007f]);
        assert_eq!(soft.bottom, edges.bottom);
        assert_eq!(edges.blurred(usize::MAX).top, [0x3f003f; 4]);
        assert!(blur(&[], 8).is_empty());
    }

    #[test]
    fn detects_global_changes_and_six_local_peaks() {
        let old = Edges {
            top: vec![0; 64],
            bottom: vec![0; 64],
        };
        let mut next = old.clone();
        next.top.fill(21);
        assert!(!next.differs(&old));
        next.bottom[63] = 1;
        assert!(next.differs(&old));
        next = old.clone();
        next.top[..6].fill(50);
        next.bottom[..5].fill(50);
        assert!(!next.differs(&old));
        next.bottom[5] = 50;
        assert!(next.differs(&old));
        next = old.clone();
        next.bottom.pop();
        assert!(next.differs(&old));
    }

    #[test]
    fn negative_coordinates_and_tight_gaps_stay_on_one_monitor() {
        let screen = RECT {
            left: -1920,
            top: -1080,
            right: 0,
            bottom: 0,
        };
        let mut plate = RECT {
            left: -1400,
            top: -95,
            right: -400,
            bottom: -5,
        };
        assert_eq!(bands(plate, screen, 20), Some((-100, -4, 4)));
        assert_eq!(bands(plate, screen, 4), Some((-100, -4, 3)));
        assert_eq!(bands(plate, screen, 2), Some((-100, -4, 0)));
        plate.bottom = 0;
        assert_eq!(bands(plate, screen, 8), Some((-100, 1, 0)));
        plate.top = -1076;
        assert!(bands(plate, screen, 8).is_none());
        assert!(sample(0, 0, 12_289, 1, 0).is_none());
        assert!(sample(i32::MAX, 0, 2, 1, 0).is_none());
    }
}

use super::{
    clip, depth, dot, gradient, line, mix, over, sat, scaled, DateTime, Datelike, Pixmap, Prefs,
    Timelike, Utc, SIDE, UNIT,
};
use chrono::{Duration, NaiveDate};
use std::f32::consts::TAU;
use std::ptr::null_mut;
use windows_sys::Win32::Graphics::Gdi::*;

// Render a single-channel mask at high resolution. ClearType fringes do
// not belong on a per-pixel alpha surface. No GDI handle survives a draw.
fn mask(text: &str, bold: bool) -> Option<Pixmap> {
    let chars: Vec<u16> = text.encode_utf16().take(24).collect();
    if chars.is_empty() {
        return None;
    }
    let name = if text.is_ascii() {
        "Segoe UI"
    } else {
        "Microsoft YaHei UI"
    };
    let family: Vec<u16> = name.encode_utf16().chain(Some(0)).collect();
    let w = (chars.len() + 1) * 96;
    let h = 148usize;
    unsafe {
        let dc = CreateCompatibleDC(null_mut());
        if dc.is_null() {
            return None;
        }
        let mut info: BITMAPINFO = std::mem::zeroed();
        info.bmiHeader.biSize = std::mem::size_of::<BITMAPINFOHEADER>() as u32;
        info.bmiHeader.biWidth = w as i32;
        info.bmiHeader.biHeight = -(h as i32);
        info.bmiHeader.biPlanes = 1;
        info.bmiHeader.biBitCount = 32;
        let mut data = null_mut();
        let bmp = CreateDIBSection(dc, &info, 0, &mut data, null_mut(), 0);
        let font = CreateFontW(
            -88,
            0,
            0,
            0,
            if bold { 700 } else { 500 },
            0,
            0,
            0,
            1,
            0,
            0,
            4,
            0,
            family.as_ptr(),
        );
        let mut result = None;
        if !font.is_null() && !bmp.is_null() && !data.is_null() {
            let prev = SelectObject(dc, bmp);
            let prev_font = SelectObject(dc, font);
            SetTextColor(dc, 0xffffff);
            SetBkMode(dc, 1);
            std::ptr::write_bytes(data.cast::<u8>(), 0, w * h * 4);
            TextOutW(dc, 8, 6, chars.as_ptr(), chars.len() as i32);
            GdiFlush();
            let bytes = std::slice::from_raw_parts(data.cast::<u8>(), w * h * 4);
            let (mut x0, mut y0, mut x1, mut y1) = (w, h, 0, 0);
            for (i, p) in bytes.chunks_exact(4).enumerate() {
                if p[1] == 0 {
                    continue;
                }
                x0 = x0.min(i % w);
                y0 = y0.min(i / w);
                x1 = x1.max(i % w);
                y1 = y1.max(i / w);
            }
            if x0 <= x1 && y0 <= y1 {
                let width = x1 - x0 + 1;
                result = Pixmap::new(width as u32, (y1 - y0 + 1) as u32);
                if let Some(img) = result.as_mut() {
                    for (i, p) in img.data_mut().chunks_exact_mut(4).enumerate() {
                        let a = bytes[4 * ((y0 + i / width) * w + x0 + i % width) + 1];
                        p.fill(a);
                    }
                }
            }
            SelectObject(dc, prev_font);
            SelectObject(dc, prev);
        }
        if !font.is_null() {
            DeleteObject(font);
        }
        if !bmp.is_null() {
            DeleteObject(bmp);
        }
        DeleteDC(dc);
        result
    }
}

pub(super) fn text(
    dst: &mut Pixmap,
    s: &str,
    x: f32,
    y: f32,
    width: f32,
    height: f32,
    rgb: u32,
    bold: bool,
) {
    let Some(mut img) = mask(s, bold) else {
        return;
    };
    for p in img.data_mut().chunks_exact_mut(4) {
        let a = p[3] as u32;
        for (j, c) in p[..3].iter_mut().enumerate() {
            *c = ((((rgb >> (j * 8)) & 255) * a + 127) / 255) as u8;
        }
    }
    let scale = (width / img.width() as f32).min(height / img.height() as f32);
    let w = (img.width() as f32 * scale).round().max(1.);
    let h = (img.height() as f32 * scale).round().max(1.);
    let glyph = super::resample(&img, w as u32, h as u32);
    scaled(
        dst,
        &glyph,
        (x - w * 0.5).round(),
        (y - h * 0.5).round(),
        w,
        h,
    );
}

fn distance(switches: bool, x: f32, y: f32) -> f32 {
    if !switches {
        let u = (x - 50.).abs();
        let t = ((u + y - 31.) * 0.5).clamp(0., 34.);
        return (u - t).hypot(y - 31. - t) - 7.65;
    }
    let dx = ((x - 50.).abs() - 26.).max(0.);
    let top = (dx.hypot(y - 27.) - 17.5).max(9.2 - (x - 76.).hypot(y - 27.));
    let ring = (dx.hypot(y - 73.) - 13.5).abs() - 4.;
    top.min(ring).min((x - 24.).hypot(y - 73.) - 7.25)
}
fn relief(pixel: &mut [u8], switches: bool, white: bool, x: f32, y: f32) {
    let d = distance(switches, x, y);
    if d >= 0.5 {
        return;
    }
    let shoulder = if switches {
        if y < 50. {
            5.4
        } else {
            3.8
        }
    } else {
        6.4
    };
    let dx = distance(switches, x + 0.8, y) - distance(switches, x - 0.8, y);
    let dy = distance(switches, x, y + 0.8) - distance(switches, x, y - 0.8);
    let light = (0.45 * dx + 0.89 * dy) * sat(1. + d / shoulder) / dx.hypot(dy).max(1.6);
    let inside = sat(0.5 + distance(switches, x - 1.4, y - 2.65) / 5.8);
    let glint = sat(light) / (1. + ((d + 0.95) / 1.85).powi(2)).powi(2);
    let base = if white {
        226. + 0.13 * y - 99. * inside + 36. * light + 20. * glint
    } else {
        32. + 0.16 * y - 26. * inside + 18. * light + 48. * glint
    };
    let channel = |n: f32| (base + n).round().clamp(0., 255.) as u32;
    over(
        pixel,
        (channel(0.) << 16) | (channel(3.) << 8) | channel(9.),
        0.5 - d * 1.3,
    );
}

pub(super) fn button_radius(p: &Prefs) -> f32 {
    (p.material.button().radius as f32 * 1.19 * UNIT / p.icon_size.clamp(20, 56) as f32)
        .min(UNIT * 0.5)
}
pub(super) fn button(dst: &mut Pixmap, p: &Prefs) {
    use super::optics::{Lens, Ray};
    let r = button_radius(p);
    let mat = p.material;
    let lens = Lens::new(
        mat.button(),
        mat.mode,
        UNIT / p.icon_size.clamp(20, 56) as f32,
    );
    let below = mat.dock.film(mat.mode);
    let overlay = sat((lens.film - below) / (1. - below));
    let manual = mat.custom.is_some();
    let extra_frost = (lens.rough - mat.dock.roughness(mat.mode)).max(0.);
    for (i, c) in dst.data_mut().chunks_exact_mut(4).enumerate() {
        let x = (i as u32 % SIDE) as f32 + 0.5;
        let y = (i as u32 / SIDE) as f32 + 0.5;
        let d = depth(x, y, UNIT, UNIT, r);
        if d <= -0.5 {
            continue;
        }
        let aa = sat(d + 0.5);
        // The underlying plate already contains the film, colour and frost.
        // A following button repeats only its curved lip, never the face.
        if manual {
            over(c, 0xffffff, aa * overlay);
            over(c, 0xb7c5d4, aa * 0.42 * extra_frost * extra_frost);
        }
        if d < 11. * lens.scale {
            let ray = Ray::new(x, y, UNIT, UNIT, r, lens.scale);
            ray.rim(c, &lens, aa);
        }
    }
}
pub(super) fn mark(dst: &mut Pixmap, white: bool, control: bool) {
    for (i, c) in dst.data_mut().chunks_exact_mut(4).enumerate() {
        let x = (i as u32 % SIDE) as f32 + 0.5;
        let y = (i as u32 / SIDE) as f32 + 0.5;
        relief(c, control, white, (x - 35.) / 1.3, (y - 35.) / 1.3);
    }
}

pub(super) fn quota(dst: &mut Pixmap, p: &Prefs) {
    let white = match p.quota_style {
        1 => false,
        2 => true,
        _ => p.white,
    };
    if p.quota_style != 0 {
        if white {
            gradient(dst, 0x535969, 0x1e212e);
        } else {
            gradient(dst, 0xffffff, 0xd6e1ef);
        }
        clip(dst, 62.5);
    }
    let pct = p.quota.unwrap_or(0).min(100);
    let (start, finish, badge) = match (pct, white) {
        (0..=10, _) => (0xff7b69, 0xdb3155, 0xae2741),
        (11..=25, _) => (0xffbb4d, 0xe77422, 0xaf450f),
        (_, true) => (0x52e6cc, 0x35acfa, 0x076f95),
        _ => (0x08b998, 0x086ebd, 0x076f95),
    };
    let angle = pct as f32 * TAU / 100.;
    let (cx, cy) = (100. + 63. * angle.sin(), 100. - 63. * angle.cos());
    let bw = match pct {
        100 => 76.,
        0..=9 => 47.,
        _ => 50. + 11. * angle.cos().powi(2),
    };
    for (i, c) in dst.data_mut().chunks_exact_mut(4).enumerate() {
        let x = (i as u32 % SIDE) as f32 + 0.5;
        let y = (i as u32 / SIDE) as f32 + 0.5;
        let dx = x - 100.;
        let dy = y - 100.;
        let offset = dx.hypot(dy) - 63.;
        let coverage = 8.6 - offset.abs();
        if coverage > 0. {
            if dx.atan2(-dy).rem_euclid(TAU) < angle {
                over(c, mix(start, finish, y / UNIT), coverage);
            } else {
                over(
                    c,
                    if white { 0xe4f4ff } else { 0x163152 },
                    0.4 * sat(coverage),
                );
            }
            let l = 0.22 * (-((offset - 2.3) / 3.3).powi(2)).exp()
                - 0.28 * (offset.abs() / 8.6).powi(6);
            over(
                c,
                if l >= 0. { 0xffffff } else { 0x08162d },
                l.abs() * sat(coverage),
            );
        }
        if p.quota.is_some() {
            let d = depth(x - cx + bw * 0.5, y - cy + 19., bw, 38., 15.);
            if d > -1.5 {
                over(
                    c,
                    mix(0xffffff, 0x102340, (y - cy + 19.) / 38.),
                    sat(1.5 + d) * 0.64,
                );
                over(
                    c,
                    mix(badge, 0x031534, 0.22 * sat((y - cy + 19.) / 38.)),
                    0.5 + d,
                );
            }
        }
    }
    if p.quota.is_some() {
        text(
            dst,
            &format!("{}%", pct),
            cx,
            cy,
            bw - 7.,
            23.,
            0xffffff,
            true,
        );
    }
    let max = if p.quota.is_some() && (cy - 100.).abs() < 32. {
        (2. * (cx - 100.).abs() - bw - 6.).clamp(42., 92.)
    } else {
        92.
    };
    let reset = if p.reset.is_empty() {
        "—"
    } else {
        p.reset.as_str()
    };
    text(
        dst,
        reset,
        100.,
        100.,
        max,
        33.,
        if white { 0xffffff } else { 0x061322 },
        true,
    );
}

fn polar(a: f32, r: f32) -> (f32, f32) {
    (100. + r * a.sin(), 100. - r * a.cos())
}

pub(super) fn clock(dst: &mut Pixmap, style: i32, now: &DateTime<Utc>) {
    if matches!(style, 3 | 4) {
        landscape(dst, style == 3);
        text(
            dst,
            &now.format("%H:%M").to_string(),
            100.,
            53.,
            155.,
            44.,
            if style == 3 { 0x173350 } else { 0xf0ffff },
            true,
        );
        text(
            dst,
            &now.format("%S").to_string(),
            100.,
            174.,
            60.,
            17.,
            0xffffff,
            true,
        );
        return;
    }
    let basic = style == 0;
    let dark = style == 1;
    let ink = if dark {
        0xf5f4ef
    } else if basic {
        0x172849
    } else {
        0x242632
    };
    if basic {
        dot(dst, 100., 100., 100., 0xffffff, 255);
    } else {
        if dark {
            gradient(dst, 0x46474f, 0x0d0e10);
        } else {
            gradient(dst, 0xffffff, 0xdce3ef);
        }
        clip(dst, 50.);
        for (i, c) in dst.data_mut().chunks_exact_mut(4).enumerate() {
            let x = (i as u32 % SIDE) as f32 + 0.5;
            let y = (i as u32 / SIDE) as f32 + 0.5;
            let d = (x - 100.).hypot(y - 100.);
            if d >= 99. {
                continue;
            }
            let v = (x * 0.4 + y * 0.6) / UNIT;
            if dark {
                over(c, mix(0xf0ede5, 0x797a81, v), 99. - d);
                over(c, mix(0x373940, 0x101115, v), 97. - d);
            } else {
                over(c, 0xffffff, 0.45 * sat(98. - d));
                over(c, mix(0xffffff, 0xe2e5ea, v), 97. - d);
            }
        }
    }
    let ticks = if dark { 120 } else { 60 };
    for i in 0..ticks {
        let major = i % (ticks / 12) == 0;
        let a = i as f32 * TAU / ticks as f32;
        let edge = if basic {
            97.
        } else if dark {
            92.
        } else {
            90.
        };
        let len = if major {
            if dark {
                11.
            } else {
                9.
            }
        } else if dark && i % 2 == 1 {
            2.6
        } else {
            4.
        };
        line(
            dst,
            polar(a, edge),
            polar(a, edge - len),
            if major { 2.8 } else { 1.1 },
            ink,
            if major { 245 } else { 115 },
        );
        if major && (basic || i % (ticks / 4) == 0) {
            let (x, y) = polar(
                a,
                if basic {
                    71.
                } else if dark {
                    61.
                } else {
                    66.
                },
            );
            let n = if i == 0 { 12 } else { i * 12 / ticks };
            text(
                dst,
                &n.to_string(),
                x,
                y,
                27.,
                if basic { 17. } else { 13. },
                ink,
                false,
            );
        }
    }
}

// Keep dial, labels and outer shadow cached. A second tick changes only
// these three short paths, even on an inactive monitor.
pub(super) fn hands(dst: &mut Pixmap, style: i32, now: &DateTime<Utc>, x: f32, y: f32, side: f32) {
    let basic = style == 0;
    let dark = style == 1;
    let ink = if dark {
        0xf5f4ef
    } else if basic {
        0x172849
    } else {
        0x242632
    };
    let scale = side / UNIT;
    let hand = |image: &mut Pixmap, a: f32, tail: f32, length: f32, width: f32, color: u32| {
        let pos = |r: f32| {
            let (u, v) = polar(a, r);
            (x + u * scale, y + v * scale)
        };
        line(
            image,
            pos(-tail),
            pos(length),
            (width * scale).max(0.8),
            color,
            255,
        );
    };
    let m = now.minute() as f32 + now.second() as f32 / 60.;
    let h = (now.hour() % 12) as f32 + m / 60.;
    hand(
        dst,
        h * TAU / 12.,
        8.,
        if dark { 41. } else { 45. },
        7.5,
        ink,
    );
    hand(
        dst,
        m * TAU / 60.,
        9.,
        if dark { 68. } else { 74. },
        4.6,
        ink,
    );
    let accent = if dark { 0xff713c } else { 0xed5039 };
    hand(
        dst,
        now.second() as f32 * TAU / 60.,
        if basic { 19. } else { 10. },
        85.,
        2.,
        accent,
    );
    dot(dst, x + side / 2., y + side / 2., 4.3 * scale, accent, 255);
}

fn landscape(dst: &mut Pixmap, alpine: bool) {
    if alpine {
        gradient(dst, 0x94b9df, 0xffc29e);
    } else {
        gradient(dst, 0x090e2d, 0x04969b);
    }
    dot(dst, 155., 97., 17., 0xfffaea, 235);
    for (i, c) in dst.data_mut().chunks_exact_mut(4).enumerate() {
        let x = (i as u32 % SIDE) as f32;
        let y = (i as u32 / SIDE) as f32;
        if alpine {
            let roof = (82. + (x - 110.).abs() * 1.05)
                .min(94. + (x - 52.).abs() * 0.82)
                .min(105. + (x - 167.).abs() * 0.45);
            over(
                c,
                if y < roof + 10. { 0xfff7ec } else { 0x637da1 },
                y - roof,
            );
            over(c, 0x33577d, y - 129. - 10. * (x / 44.).sin());
            over(c, 0x163351, y - 149. + 9. * (x / 34.).cos());
        } else if y > 97. {
            let wave = 0.5 + 0.5 * (y * 1.95 + 14. * (x / 38. + y / 27.).sin()).sin();
            over(
                c,
                mix(0x85fff9, 0x0f3555, (y - 110.) / 65.),
                wave * 0.54 * sat((y - 97.) / 24.),
            );
        }
    }
    clip(dst, 50.);
}

pub(super) fn calendar(dst: &mut Pixmap, style: i32, now: &DateTime<Utc>) {
    let ink = 0x172849;
    let red = 0xd83440;
    let dow = now.weekday().num_days_from_monday() as i64;
    let wd = ["一", "二", "三", "四", "五", "六", "日"];
    let date = now.date_naive();
    let day = date.day().to_string();
    let month = format!("{}月", date.month());
    let weekday = format!("星期{}", wd[dow as usize]);
    if style == 3 {
        landscape(dst, true);
        text(
            dst,
            &format!("{}{}日", month, day),
            100.,
            51.,
            169.,
            40.,
            0x173350,
            true,
        );
        text(dst, &weekday, 100., 171., 131., 26., 0xffffff, false);
        return;
    }
    gradient(dst, 0xffffff, 0xfafcff);
    if style == 0 {
        for c in dst.data_mut()[..64 * 200 * 4].chunks_exact_mut(4) {
            over(c, 0xeb554a, 1.);
        }
        text(dst, &day, 100., 130., 155., 86., ink, false);
    } else if style == 1 {
        text(dst, &weekday, 100., 35., 150., 23., red, false);
        text(dst, &day, 100., 102., 147., 84., ink, false);
        text(dst, &month, 100., 166., 132., 20., 0x61718a, false);
    } else {
        let week = style != 4;
        let first = date.with_day(1).unwrap_or(date);
        let start = if week {
            date - Duration::days(dow)
        } else {
            first - Duration::days(first.weekday().num_days_from_monday() as i64)
        };
        let days = if week { 7 } else { 42 };
        let row_y = if week { 136. } else { 44. };
        if week {
            text(dst, &day, 56., 73., 87., 56., ink, false);
            text(dst, &weekday, 145., 56., 75., 18., red, false);
            text(dst, &month, 145., 91., 72., 23., ink, false);
        } else {
            text(dst, &month, 48., 20., 68., 17., red, true);
            text(
                dst,
                &date.year().to_string(),
                146.,
                20.,
                60.,
                12.,
                0x61718a,
                false,
            );
        }
        for (i, label) in wd.iter().enumerate() {
            text(
                dst,
                label,
                22. + 26. * i as f32,
                row_y,
                17.,
                11.,
                if i < 5 { 0x65728b } else { 0x929aab },
                false,
            );
        }
        for i in 0..days {
            let value: NaiveDate = start + Duration::days(i);
            if !week && value.month() != date.month() {
                continue;
            }
            let x = 22. + 26. * (i % 7) as f32;
            let y = row_y
                + if week {
                    24.
                } else {
                    22. + (i / 7) as f32 * 21.
                };
            let current = value == date;
            if current {
                dot(dst, x, y, if week { 11.6 } else { 10. }, red, 255);
            }
            text(
                dst,
                &value.day().to_string(),
                x,
                y,
                18.,
                if week { 11.5 } else { 10.5 },
                if current {
                    0xffffff
                } else if i % 7 >= 5 {
                    0x66728a
                } else {
                    ink
                },
                current,
            );
        }
    }
    clip(dst, 50.);
}

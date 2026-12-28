use super::{centered, scaled, Pixmap, Prefs, Tile, PAD, SIDE, UNIT};
use std::{fs::File, io::BufReader, path::Path};

pub(super) fn sat(x: f32) -> f32 {
    x.clamp(0., 1.)
}
pub(super) fn mix(a: u32, b: u32, t: f32) -> u32 {
    let t = (sat(t) * 256.) as u32;
    let c = |mask: u32| (((a & mask) * (256 - t) + (b & mask) * t) >> 8) & mask;
    c(0xff00ff) | c(0xff00)
}
pub(super) fn over(p: &mut [u8], rgb: u32, alpha: f32) {
    let a = (sat(alpha) * 255. + 0.5) as u32;
    if a == 0 {
        return;
    }
    let inv = 255 - a;
    for (i, d) in p[..3].iter_mut().enumerate() {
        *d = ((((rgb >> (8 * i)) & 255) * a + *d as u32 * inv + 127) / 255) as u8;
    }
    p[3] = (a + (p[3] as u32 * inv + 127) / 255) as u8;
}
fn fade(p: &mut [u8], coverage: f32) {
    if coverage < 1. {
        let t = sat(coverage);
        for c in p {
            *c = (*c as f32 * t + 0.5) as u8;
        }
    }
}

// The shoulder eases into each straight side, following the Dock's 2.35
// superellipse. Distances are in pixels, so the AA fringe stays one pixel.
pub(super) fn depth(x: f32, y: f32, w: f32, h: f32, r: f32) -> f32 {
    let dx = x.min(w - x);
    let dy = y.min(h - y);
    if dx >= r || dy >= r {
        return dx.min(dy);
    }
    r - ((r - dx).powf(2.35) + (r - dy).powf(2.35)).powf(1. / 2.35)
}
pub(super) fn clip(surface: &mut Pixmap, r: f32) {
    for (i, p) in surface.data_mut().chunks_exact_mut(4).enumerate() {
        let x = (i as u32 % SIDE) as f32 + 0.5;
        let y = (i as u32 / SIDE) as f32 + 0.5;
        fade(p, 0.5 + depth(x, y, UNIT, UNIT, r));
    }
}
pub(super) struct Plate {
    pub style: [i32; 6],
    pixels: Pixmap,
    cap: i32,
    pad: i32,
}
impl Plate {
    pub fn style(height: f32, p: &Prefs) -> [i32; 6] {
        [
            height.round().max(1.) as i32,
            p.mode,
            p.opacity.round() as i32,
            p.highlight.round() as i32,
            p.shadow.round() as i32,
            p.radius.round() as i32,
        ]
    }
    pub fn new(style: [i32; 6]) -> Self {
        let [height, mode, opacity, highlight, shadow, radius] = style;
        let h = height as f32;
        let scale = h / 60.;
        let pad = (h * 0.23).ceil() as i32;
        let cap = pad + (height + 1) / 2;
        let mid = if mode == 2 { 256 } else { 1 };
        let w = (2 * cap + mid) as u32;
        let mut pixels = Pixmap::new(w, (height + 2 * pad) as u32).unwrap();
        let r = (radius as f32 * 1.19 * scale).clamp(0., h * 0.5);
        let shine = sat(highlight as f32 * 0.01).sqrt();
        let shade = sat(shadow as f32 * 0.01).sqrt();
        let alpha = sat(opacity as f32 * 0.01) * if mode == 1 { 0.78 } else { 0.53 };
        let content = w as f32 - 2. * pad as f32;
        for (i, p) in pixels.data_mut().chunks_exact_mut(4).enumerate() {
            let x = (i as u32 % w) as f32 + 0.5 - pad as f32;
            let y = (i as u32 / w) as f32 + 0.5 - pad as f32;
            let d = depth(x, y, content, h, r);
            let v = sat(y / h);
            if d < 0.5 {
                let distance = (-depth(x, y - 2.5 * scale, content, h, r) / scale).max(0.);
                over(
                    p,
                    0x0b1323,
                    shade * 0.26 * (-distance * distance / 36.).exp() * sat(0.5 - d),
                );
                if d <= -0.5 {
                    continue;
                }
            }
            let u = sat((x - h * 0.5) / mid as f32);
            let mut fill = mix(0xf6faff, 0xe2e8f0, v);
            if mode == 2 {
                fill = mix(mix(0xbca9f5, 0x71e7dc, v), mix(0xf4add9, 0x79bdff, v), u);
            }
            let aa = sat(0.5 + d);
            let base = match mode {
                1 => 0.35 + alpha * 0.65,
                2 => 0.36 + alpha * 0.5,
                _ => alpha,
            };
            over(p, fill, aa * base);
            let dist = d.max(0.) / scale;
            let weight = (v - 0.5).abs() * 2.;
            let reflection = (-dist * 1.55).exp();
            let rim = (-(dist - 0.3).powi(2) / 0.24).exp();
            over(
                p,
                0xffffff,
                aa * shine * (weight * (rim * 0.41 + reflection * 0.22) + 0.035 * (1. - v)),
            );
            over(
                p,
                0x10203a,
                aa * shine
                    * ((1. - weight) * 0.40 * rim + 0.07 * (-(dist - 1.9).powi(2) / 1.5).exp()),
            );
        }
        Self {
            style,
            pixels,
            cap,
            pad,
        }
    }
    pub fn blit(&self, dst: &mut Pixmap, x: f32, y: f32, width: f32) {
        let left = x.round() as i32 - self.pad;
        let top = y.round() as i32 - self.pad;
        let right = left + width.round() as i32 + self.pad * 2;
        let (dw, dh) = (dst.width() as i32, dst.height() as i32);
        let stride = self.pixels.width() as i32;
        let cap = self.cap.min((right - left) / 2);
        let start = left.max(0);
        let end = right.min(dw);
        if start >= end {
            return;
        }
        let columns = (right - left - 2 * cap).max(1);
        // Copy the rounded caps at 1:1. Only the flat stretch between them
        // changes width while magnifying icons.
        for row in top.max(0)..(top + self.pixels.height() as i32).min(dh) {
            let off = ((row - top) * stride * 4) as usize;
            let data = &self.pixels.data()[off..off + stride as usize * 4];
            let line = &mut dst.data_mut()
                [((row * dw + start) * 4) as usize..((row * dw + end) * 4) as usize];
            let a = (left + cap).clamp(start, end);
            let b = (right - cap).clamp(a, end);
            let (lhs, tail) = line.split_at_mut(((a - start) * 4) as usize);
            let (middle, rhs) = tail.split_at_mut(((b - a) * 4) as usize);
            if !lhs.is_empty() {
                let k = ((start - left) * 4) as usize;
                lhs.copy_from_slice(&data[k..k + lhs.len()]);
            }
            if !rhs.is_empty() {
                let k = ((stride - right + b) * 4) as usize;
                rhs.copy_from_slice(&data[k..k + rhs.len()]);
            }
            if self.style[1] == 2 {
                for (n, c) in middle.chunks_exact_mut(4).enumerate() {
                    let col = (a + n as i32 - left - cap) * 256 / columns;
                    let k = ((self.cap + col) * 4) as usize;
                    c.copy_from_slice(&data[k..k + 4]);
                }
            } else if !middle.is_empty() {
                let k = self.cap as usize * 4;
                middle[..4].copy_from_slice(&data[k..k + 4]);
                let mut filled = 4;
                while filled < middle.len() {
                    let count = filled.min(middle.len() - filled);
                    middle.copy_within(0..count, filled);
                    filled += count;
                }
            }
        }
    }
}

// Downsample in stages so small tray icons don't skip source pixels.
pub(super) fn resample(src: &Pixmap, w: u32, h: u32) -> Pixmap {
    let mut current = src;
    let mut buffer;
    while current.width() > 2 * w && current.height() > 2 * h {
        let (nw, nh) = (current.width() / 2, current.height() / 2);
        let mut smaller = Pixmap::new(nw, nh).unwrap();
        scaled(&mut smaller, current, 0., 0., nw as f32, nh as f32);
        buffer = smaller;
        current = &buffer;
    }
    let mut result = Pixmap::new(w, h).unwrap();
    scaled(&mut result, current, 0., 0., w as f32, h as f32);
    result
}

fn tight(src: &Pixmap) -> Option<Pixmap> {
    let (w, h) = (src.width(), src.height());
    let (mut left, mut top, mut right, mut bottom) = (w, h, 0, 0);
    for (i, p) in src.data().chunks_exact(4).enumerate() {
        if p[3] < 32 {
            continue;
        }
        let (x, y) = (i as u32 % w, i as u32 / w);
        left = left.min(x);
        right = right.max(x);
        top = top.min(y);
        bottom = bottom.max(y);
    }
    if right < left || bottom < top {
        return None;
    }
    let (width, height) = (right - left + 1, bottom - top + 1);
    let mut crop = Pixmap::new(width, height)?;
    for (row, line) in crop
        .data_mut()
        .chunks_exact_mut(4 * width as usize)
        .enumerate()
    {
        let k = 4 * ((row as u32 + top) * w + left) as usize;
        line.copy_from_slice(&src.data()[k..k + line.len()]);
    }
    Some(crop)
}

pub(super) fn read_art(path: &Path) -> Option<Pixmap> {
    let file = File::open(path).ok()?;
    if file.metadata().ok()?.len() > 32 * 1024 * 1024 {
        return None;
    }
    let mut decoder = png::Decoder::new(BufReader::new(file));
    decoder.set_transformations(png::Transformations::EXPAND | png::Transformations::STRIP_16);
    let mut reader = decoder.read_info().ok()?;
    let (w, h) = reader.info().size();
    if w == 0 || h == 0 || w as u64 * h as u64 > 8_388_608 {
        return None;
    }
    let mut bytes = vec![0; reader.output_buffer_size()];
    let info = reader.next_frame(&mut bytes).ok()?;
    let mut src = Pixmap::new(info.width, info.height)?;
    for (p, c) in src
        .data_mut()
        .chunks_exact_mut(4)
        .zip(bytes.chunks_exact(info.color_type.samples()))
    {
        let (r, g, b, a) = match c {
            [r, g, b, a] => (*r, *g, *b, *a),
            [r, g, b] => (*r, *g, *b, 255),
            [v, a] => (*v, *v, *v, *a),
            [v] => (*v, *v, *v, 255),
            _ => return None,
        };
        let premul = |v: u8| ((v as u16 * a as u16 + 127) / 255) as u8;
        p.copy_from_slice(&[premul(b), premul(g), premul(r), a]);
    }
    let crop = tight(&src)?;
    let s = UNIT / crop.width().max(crop.height()) as f32;
    if s >= 1. {
        return Some(crop);
    }
    Some(resample(
        &crop,
        (crop.width() as f32 * s).round().max(1.) as u32,
        (crop.height() as f32 * s).round().max(1.) as u32,
    ))
}

pub(super) fn application(dst: &mut Pixmap, t: &Tile, p: &Prefs) {
    let native = t.fallback.as_ref().and_then(|bgra| {
        let mut map = Pixmap::new(64, 64)?;
        if bgra.len() != map.data().len() {
            return None;
        }
        map.data_mut().copy_from_slice(bgra);
        tight(&map)
    });
    if let Some(img) = native {
        let area = img.width() * img.height();
        let tile = img.data().chunks_exact(4).filter(|px| px[3] > 110).count() as f32
            > area as f32 * 0.85
            && img.width().min(img.height()) as f32 >= 0.9 * img.width().max(img.height()) as f32;
        if t.key.starts_with("tray:") {
            super::faces::button(dst, p, None);
            centered(dst, &img, 158.);
            return;
        }
        if p.frames && !tile {
            let white = img
                .data()
                .chunks_exact(4)
                .filter(|px| px[3] > 110 && px[0].min(px[1]).min(px[2]) > 195)
                .count();
            if white as f32 > area as f32 * 0.30 {
                gradient(dst, 0x52677f, 0x192235);
            } else {
                gradient(dst, 0xffffff, 0xe0e9f7);
            }
        }
        centered(dst, &img, if p.frames && !tile { 160. } else { UNIT });
        if p.frames {
            clip(dst, 62.5);
        }
    } else if t.key == "win" {
        gradient(dst, 0x17b7ff, 0x0a46de);
        for y in [48, 105] {
            for x in [48, 105] {
                for j in y..y + 47 {
                    for i in x..x + 47 {
                        let k = (j * 200 + i) * 4;
                        over(&mut dst.data_mut()[k..k + 4], 0xffffff, 1.);
                    }
                }
            }
        }
        clip(dst, 62.5);
    } else {
        gradient(dst, 0x668cd3, 0x354da3);
        clip(dst, 62.5);
        let s = t.label.chars().take(2).collect::<String>();
        super::faces::text(dst, &s, 100., 100., 132., 70., 0xffffff, true);
    }
}
pub(super) fn gradient(dst: &mut Pixmap, a: u32, b: u32) {
    for (j, row) in dst
        .data_mut()
        .chunks_exact_mut(SIDE as usize * 4)
        .enumerate()
    {
        let c = mix(a, b, j as f32 / UNIT);
        for px in row.chunks_exact_mut(4) {
            px.copy_from_slice(&[c as u8, (c >> 8) as u8, (c >> 16) as u8, 255]);
        }
    }
}

// A separable blur runs once per sprite, never during magnification.
pub(super) fn with_shadow(src: &Pixmap, glass: Option<&Prefs>) -> Pixmap {
    let n = (SIDE + 2 * PAD) as usize;
    let mut dst = Pixmap::new(n as u32, n as u32).unwrap();
    let opacity = glass.map_or(0.31, |p| 0.0046 * p.widget_shadow);
    let radius = glass.map(|p| (p.widget_radius * 1.19 * 5.).clamp(1., 100.));
    if opacity > 0. {
        let mut tmp = vec![0u8; n * n];
        for (y, row) in src.data().chunks_exact(4 * SIDE as usize).enumerate() {
            for (x, px) in row.chunks_exact(4).enumerate() {
                // Never cast the cut-in mark as a raised drop shadow. The glass
                // shadow belongs solely to the outside contour of the base.
                let alpha = radius.map_or(px[3], |r| {
                    (sat(0.5 + depth(x as f32 + 0.5, y as f32 + 0.5, UNIT, UNIT, r)) * 255.) as u8
                });
                tmp[(y + PAD as usize + 5) * n + x + PAD as usize] = alpha;
            }
        }
        let mut pass = vec![0u8; tmp.len()];
        for _ in 0..4 {
            for y in 0..n {
                let row = &tmp[y * n..(y + 1) * n];
                let mut sum = 0u32;
                for x in 0..n + 5 {
                    if x < n {
                        sum += row[x] as u32;
                    }
                    if x >= 11 {
                        sum -= row[x - 11] as u32;
                    }
                    if x >= 5 {
                        pass[(x - 5) * n + y] = ((sum + 5) / 11) as u8;
                    }
                }
            }
            std::mem::swap(&mut tmp, &mut pass);
        }
        for (i, (a, p)) in tmp
            .into_iter()
            .zip(dst.data_mut().chunks_exact_mut(4))
            .enumerate()
        {
            if a > 0 {
                let outside = radius.map_or(1., |r| {
                    sat(0.5
                        - depth(
                            (i % n) as f32 - PAD as f32 + 0.5,
                            (i / n) as f32 - PAD as f32 + 0.5,
                            UNIT,
                            UNIT,
                            r,
                        ))
                });
                over(p, 0x0c0c13, a as f32 * opacity * outside / 255.);
            }
        }
    }
    dst.draw_pixmap(
        PAD as i32,
        PAD as i32,
        src.as_ref(),
        &tiny_skia::PixmapPaint::default(),
        tiny_skia::Transform::identity(),
        None,
    );
    dst
}

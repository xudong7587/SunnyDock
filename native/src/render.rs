//! All surfaces use premultiplied BGRA (including tiny-skia's red/blue
//! channels). UpdateLayeredWindow can take the result without a conversion.
use crate::{Prefs, Tile};
use chrono::{DateTime, Datelike, Timelike, Utc};
use std::{
    collections::HashMap,
    hash::{Hash, Hasher},
    sync::Arc,
};
use tiny_skia::{Color, FilterQuality, Paint, PathBuilder, Pixmap, PixmapPaint, Transform};

mod blit;
mod faces;
mod logo;
mod texture;
use faces::*;
use texture::*;

// Widget artwork uses the same 200-unit square as the desktop clock.
const SIDE: u32 = 200;
const PAD: u32 = 16;
const UNIT: f32 = SIDE as f32;

struct Sprite {
    stamp: u64,
    // Keeping the source alive prevents a recycled allocation from matching
    // a different Shell icon at the same address.
    _source: Option<Arc<Vec<u8>>>,
    master: Pixmap,
    rest: Option<Pixmap>,
}

pub struct Renderer {
    frame: Pixmap,
    board: Option<Plate>,
    cache: HashMap<String, Sprite>,
}

fn stamp(tile: &Tile, p: &Prefs, now: &DateTime<Utc>) -> u64 {
    let mut h = std::collections::hash_map::DefaultHasher::new();
    tile.art.hash(&mut h);
    if tile.art.is_none() {
        match tile.key.as_str() {
            "clock" if matches!(p.clock, 3 | 4) => (p.clock, now.timestamp()).hash(&mut h),
            "clock" => p.clock.hash(&mut h),
            "date" => (p.date, now.date_naive()).hash(&mut h),
            _ => {
                p.frames.hash(&mut h);
                tile.label.hash(&mut h);
                tile.fallback.as_ref().map(Arc::as_ptr).hash(&mut h);
            }
        }
        if matches!(tile.key.as_str(), "cw" | "up" | "control") || tile.key.starts_with("tray:") {
            (p.white, p.mode, p.quota_style).hash(&mut h);
            for value in [
                p.opacity,
                p.widget_radius,
                p.widget_opacity,
                p.widget_highlight,
                p.widget_shadow,
            ] {
                value.to_bits().hash(&mut h);
            }
            if tile.key == "cw" {
                (p.quota, &p.reset).hash(&mut h);
            }
        }
    }
    h.finish()
}

fn sprite(tile: &Tile, p: &Prefs, now: &DateTime<Utc>, stamp: u64) -> Sprite {
    let mut face = Pixmap::new(SIDE, SIDE).unwrap();
    let custom = tile.art.as_deref().and_then(read_art);
    let glass = custom.is_none()
        && (matches!(tile.key.as_str(), "up" | "control")
            || (tile.key == "cw" && p.quota_style == 0)
            || tile.key.starts_with("tray:"));
    if let Some(art) = custom {
        // A user-supplied tile already has its own outline. Keep transparent
        // marks transparent instead of clipping all custom images to a box.
        centered(&mut face, &art, UNIT);
    } else {
        match tile.key.as_str() {
            "sunnydock:settings" => logo::settings(&mut face),
            "clock" => clock(&mut face, p.clock, now),
            "date" => calendar(&mut face, p.date, now),
            "up" | "control" => button(&mut face, p, Some(tile.key == "control")),
            "cw" => quota(&mut face, p),
            _ => application(&mut face, tile, p),
        }
    }
    Sprite {
        stamp,
        _source: tile.fallback.clone(),
        master: with_shadow(&face, glass.then_some(p)),
        rest: None,
    }
}

fn scaled(dst: &mut Pixmap, src: &Pixmap, x: f32, y: f32, w: f32, h: f32) {
    let paint = PixmapPaint {
        quality: FilterQuality::Bilinear,
        ..Default::default()
    };
    let trans = Transform::from_row(
        w / src.width() as f32,
        0.,
        0.,
        h / src.height() as f32,
        x,
        y,
    );
    dst.draw_pixmap(0, 0, src.as_ref(), &paint, trans, None);
}

fn centered(dst: &mut Pixmap, src: &Pixmap, span: f32) {
    let s = span / src.width().max(src.height()) as f32;
    let (w, h) = (s * src.width() as f32, s * src.height() as f32);
    scaled(dst, src, (UNIT - w) * 0.5, (UNIT - h) * 0.5, w, h);
}

impl Renderer {
    pub fn new() -> Self {
        Self {
            frame: Pixmap::new(1, 1).unwrap(),
            board: None,
            cache: HashMap::new(),
        }
    }

    pub fn paint(
        &mut self,
        width: u32,
        height: u32,
        board: [f32; 4],
        tiles: &[Tile],
        prefs: &Prefs,
    ) -> &[u8] {
        if width == 0 || height == 0 {
            return &[];
        }
        if (self.frame.width(), self.frame.height()) != (width, height) {
            self.frame = Pixmap::new(width, height).expect("Dock surface");
        } else {
            self.frame.fill(Color::TRANSPARENT);
        }
        let [x, y, w, h] = board;
        let style = Plate::style(h, prefs);
        if self.board.as_ref().map(|b| b.style) != Some(style) {
            self.board = Some(Plate::new(style));
        }
        self.board.as_ref().unwrap().blit(&mut self.frame, x, y, w);
        let ink = if prefs.white { 0xffffff } else { 0x0e1522 };
        if let Some(dx) = prefs.divider {
            line(
                &mut self.frame,
                (dx, y + h * 0.21),
                (dx, y + h * 0.79),
                (h / 78.).max(1.),
                ink,
                145,
            );
        }
        if self.cache.len() > tiles.len() + 12 {
            self.cache.retain(|k, _| tiles.iter().any(|v| v.key == *k));
        }
        let now = crate::local_now();
        for tile in tiles {
            if tile.size <= 0. {
                continue;
            }
            let id = stamp(tile, prefs, &now);
            if self.cache.get(&tile.key).map(|e| e.stamp) != Some(id) {
                self.cache
                    .insert(tile.key.clone(), sprite(tile, prefs, &now, id));
            }
            let item = self.cache.get_mut(&tile.key).unwrap();
            let margin = tile.size * PAD as f32 / UNIT;
            let side = tile.size + 2. * margin;
            let left = tile.x - margin;
            let top = tile.y - margin;
            // Cache one resting size. A hover never grows the cache, even on
            // high-refresh-rate screens or when crossing between monitors.
            let n = side.round().max(1.) as u32;
            if item.rest.is_none() {
                item.rest = Some(resample(&item.master, n, n));
            }
            match &item.rest {
                Some(img) if img.width() == n => {
                    self.frame.draw_pixmap(
                        left.round() as i32,
                        top.round() as i32,
                        img.as_ref(),
                        &PixmapPaint::default(),
                        Transform::identity(),
                        None,
                    );
                }
                _ => blit::draw(&mut self.frame, &item.master, left, top, side),
            }
            if tile.key == "clock" && tile.art.is_none() && !matches!(prefs.clock, 3 | 4) {
                hands(
                    &mut self.frame,
                    prefs.clock,
                    &now,
                    tile.x,
                    tile.y,
                    tile.size,
                );
            }
            if tile.running {
                let r = (h / 54.).max(1.3);
                dot(
                    &mut self.frame,
                    tile.x + tile.size * 0.5,
                    y + h * 0.946,
                    r,
                    ink,
                    if tile.active { 255 } else { 185 },
                );
            }
        }
        self.frame.data()
    }
}

fn solid(rgb: u32, a: u8) -> Paint<'static> {
    let mut fill = Paint::default();
    fill.set_color_rgba8(rgb as u8, (rgb >> 8) as u8, (rgb >> 16) as u8, a);
    fill.anti_alias = true;
    fill
}

fn dot(surface: &mut Pixmap, x: f32, y: f32, r: f32, color: u32, alpha: u8) {
    if let Some(circle) = PathBuilder::from_circle(x, y, r) {
        surface.fill_path(
            &circle,
            &solid(color, alpha),
            tiny_skia::FillRule::Winding,
            Transform::identity(),
            None,
        );
    }
}
fn line(dst: &mut Pixmap, a: (f32, f32), b: (f32, f32), width: f32, color: u32, alpha: u8) {
    let mut path = PathBuilder::new();
    path.move_to(a.0, a.1);
    path.line_to(b.0, b.1);
    let stroke = tiny_skia::Stroke {
        width,
        line_cap: tiny_skia::LineCap::Round,
        ..Default::default()
    };
    if let Some(path) = path.finish() {
        dst.stroke_path(
            &path,
            &solid(color, alpha),
            &stroke,
            Transform::identity(),
            None,
        );
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn only_the_mark_is_recessed() {
        for white in [false, true] {
            let p = Prefs {
                white,
                widget_highlight: 33.,
                widget_opacity: 18.,
                opacity: 8.,
                widget_radius: 15.,
                widget_shadow: 12.,
                ..Default::default()
            };
            let mut plain = Pixmap::new(SIDE, SIDE).unwrap();
            button(&mut plain, &p, None);
            let plain = with_shadow(&plain, Some(&p));
            for control in [false, true] {
                let mut marked = Pixmap::new(SIDE, SIDE).unwrap();
                button(&mut marked, &p, Some(control));
                let marked = with_shadow(&marked, Some(&p));
                let mut differences = 0;
                for (i, (a, b)) in plain.pixels().iter().zip(marked.pixels()).enumerate() {
                    if a == b {
                        continue;
                    }
                    differences += 1;
                    let x = i as u32 % plain.width();
                    let y = i as u32 / plain.width();
                    assert!(
                        (PAD + 34..=PAD + 166).contains(&x) && (PAD + 34..=PAD + 166).contains(&y)
                    );
                }
                assert!(differences > 1600);
            }
        }
    }
}

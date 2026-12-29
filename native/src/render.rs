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
mod optics;
mod reorder;
use crate::backdrop::Edges;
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
    ink: Option<Pixmap>,
    master: Pixmap,
    rest: Option<Pixmap>,
}

pub struct Renderer {
    pub tray_marker: Option<i32>,
    pub returned: Option<String>,
    pub drag: reorder::Feedback,
    frame: Pixmap,
    board: Option<Plate>,
    edges: Option<Edges>,
    backing: Option<((crate::glass::Material, u8), Pixmap)>,
    cutout: Option<Pixmap>,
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
            (p.white, p.quota_style).hash(&mut h);
            if tile.key == "cw" {
                (p.quota, &p.reset, p.icon_size < 30).hash(&mut h);
            }
        }
    }
    h.finish()
}

fn compose(backing: &Pixmap, ink: &Pixmap) -> Pixmap {
    let mut dst = backing.clone();
    dst.draw_pixmap(
        PAD as i32,
        PAD as i32,
        ink.as_ref(),
        &PixmapPaint::default(),
        Transform::identity(),
        None,
    );
    dst
}

fn sprite(tile: &Tile, p: &Prefs, now: &DateTime<Utc>, stamp: u64, backing: &Pixmap) -> Sprite {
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
            "up" | "control" => mark(&mut face, p.white, tile.key == "control"),
            "cw" => quota(&mut face, p),
            _ => application(&mut face, tile, p),
        }
    }
    Sprite {
        stamp,
        _source: tile.fallback.clone(),
        master: if glass {
            compose(backing, &face)
        } else {
            with_shadow(&face, None)
        },
        ink: glass.then_some(face),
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
            tray_marker: None,
            returned: None,
            drag: reorder::Feedback::default(),
            frame: Pixmap::new(1, 1).unwrap(),
            board: None,
            edges: None,
            backing: None,
            cutout: None,
            cache: HashMap::new(),
        }
    }

    pub fn drag_sprite(&self, key: &str, size: f32) -> Option<(i32, Vec<u8>)> {
        let side = (size * (1. + 2. * PAD as f32 / UNIT))
            .round()
            .clamp(12., 512.) as u32;
        Some((
            side as i32,
            resample(&self.cache.get(key)?.master, side, side).take(),
        ))
    }

    pub fn set_edges(&mut self, new: Option<Edges>) -> bool {
        match (&new, &self.edges) {
            (None, None) => return false,
            (Some(n), Some(o)) if !n.differs(o) => return false,
            _ => {}
        }
        self.edges = new;
        self.board = None;
        true
    }
    pub fn paint(
        &mut self,
        width: u32,
        height: u32,
        board: [f32; 4],
        tiles: &[Tile],
        prefs: &Prefs,
    ) -> &[u8] {
        self.paint_motion(width, height, board, tiles, prefs, &[])
    }
    pub fn paint_motion(
        &mut self,
        width: u32,
        height: u32,
        board: [f32; 4],
        tiles: &[Tile],
        prefs: &Prefs,
        exits: &[(Tile, f32)],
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
            self.board = Some(Plate::new(style, self.edges.as_ref()));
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
        // Reuse the last rendered sprite while its slot closes. Exiting
        // tiles are no longer interactive or part of the running app list.
        for (tile, alpha) in exits {
            if tile.size < 0.5 || *alpha <= 0. || self.returned.as_ref() == Some(&tile.key) {
                continue;
            }
            let Some(item) = self.cache.get(&tile.key) else {
                continue;
            };
            let k = tile.size / UNIT;
            let margin = k * PAD as f32;
            self.frame.draw_pixmap(
                0,
                0,
                item.master.as_ref(),
                &PixmapPaint {
                    opacity: *alpha,
                    quality: FilterQuality::Bilinear,
                    ..Default::default()
                },
                Transform::from_row(k, 0., 0., k, tile.x - margin, tile.y - margin),
                None,
            );
        }
        if exits.is_empty() && self.cache.len() > tiles.len() + 12 {
            self.cache.retain(|k, _| tiles.iter().any(|v| v.key == *k));
        }
        // All default buttons share one base. Never ask GDI to rasterize
        // the usage digits or regenerate a relief while dragging a slider.
        let mut mat = prefs.material;
        if mat.custom.is_none() {
            mat.dock.opacity = 0;
        } else {
            mat.dock = crate::glass::Finish {
                opacity: mat.dock.opacity,
                frost: mat.dock.frost,
                ..Default::default()
            };
        }
        let key = (mat, prefs.icon_size);
        if self.backing.as_ref().map(|v| v.0) != Some(key) {
            let mut base = Pixmap::new(SIDE, SIDE).unwrap();
            button(&mut base, prefs);
            let backing = with_shadow(&base, Some(prefs));
            // Source-over alone cannot make a manual tile clearer than
            // the glass below it. Remove the excess only within its contour.
            self.cutout = mat
                .custom
                .filter(|f| f.opacity < mat.dock.opacity)
                .map(|f| {
                    let mut mask = Pixmap::new(SIDE, SIDE).unwrap();
                    let reduction = (mat.dock.film(mat.mode) - f.film(mat.mode))
                        / (mat.dock.film(mat.mode) + 0.015);
                    mask.fill(Color::from_rgba(0., 0., 0., reduction).unwrap());
                    clip(&mut mask, button_radius(prefs));
                    mask
                });
            for item in self.cache.values_mut() {
                if let Some(ink) = &item.ink {
                    item.master = compose(&backing, ink);
                    item.rest = None;
                }
            }
            self.backing = Some((key, backing));
        }
        let backing = &self.backing.as_ref().unwrap().1;
        let now = crate::local_now();
        let light = self.drag.light();
        if let Some(gap) = self.drag.gap.and_then(|i| tiles.get(i)) {
            drop_slot(&mut self.frame, gap);
        }
        for (i, tile) in tiles.iter().enumerate() {
            if tile.size <= 0.
                || Some(i) == self.drag.held
                || self.returned.as_ref() == Some(&tile.key)
            {
                continue;
            }
            let [tx, ty, size] = self.drag.pose(tiles, i);
            let id = stamp(tile, prefs, &now);
            if self.cache.get(&tile.key).map(|e| e.stamp) != Some(id) {
                self.cache
                    .insert(tile.key.clone(), sprite(tile, prefs, &now, id, backing));
            }
            let item = self.cache.get_mut(&tile.key).unwrap();
            if let (Some(_), Some(mask)) = (&item.ink, &self.cutout) {
                let k = size / UNIT;
                self.frame.draw_pixmap(
                    0,
                    0,
                    mask.as_ref(),
                    &PixmapPaint {
                        blend_mode: tiny_skia::BlendMode::DestinationOut,
                        quality: FilterQuality::Bilinear,
                        ..Default::default()
                    },
                    Transform::from_row(k, 0., 0., k, tx, ty),
                    None,
                );
            }
            let margin = size * PAD as f32 / UNIT;
            let side = size + 2. * margin;
            let left = tx - margin;
            let top = ty - margin;
            // Cache one resting size. A hover never grows the cache, even on
            // high-refresh-rate screens or when crossing between monitors.
            let n = side.round().max(1.) as u32;
            if item.rest.is_none() {
                item.rest = Some(resample(&item.master, n, n));
            }
            match &item.rest {
                _ if light < 256 => {
                    blit::draw::<true>(&mut self.frame, &item.master, left, top, side, light)
                }
                Some(img) if img.width() == n && exits.is_empty() => {
                    self.frame.draw_pixmap(
                        left.round() as i32,
                        top.round() as i32,
                        img.as_ref(),
                        &PixmapPaint::default(),
                        Transform::identity(),
                        None,
                    );
                }
                _ => blit::draw::<false>(&mut self.frame, &item.master, left, top, side, 256),
            }
            if tile.key == "clock" && tile.art.is_none() && !matches!(prefs.clock, 3 | 4) {
                hands(&mut self.frame, prefs.clock, &now, tx, ty, size);
            }
            if tile.running {
                let r = (h / 54.).max(1.3);
                dot(
                    &mut self.frame,
                    tx + size * 0.5,
                    y + h * 0.946,
                    r,
                    ink,
                    if tile.active { 255 } else { 185 },
                );
            }
        }
        if let Some(x) = self.tray_marker {
            let k = (board[3] / 60.).clamp(1., 3.);
            let mut paint = Paint::default();
            paint.set_color_rgba8(252, 184, 54, 245);
            if let Some(r) = tiny_skia::Rect::from_xywh(
                x as f32 - k,
                board[1] + board[3] * 0.18,
                2. * k,
                board[3] * 0.64,
            ) {
                self.frame.fill_rect(r, &paint, Transform::identity(), None);
            }
        }
        self.frame.data()
    }
}

fn drop_slot(dst: &mut Pixmap, t: &Tile) {
    let (x, y, s) = (t.x, t.y, t.size);
    let r = s * 0.24;
    let mut path = PathBuilder::new();
    path.move_to(x + r, y);
    path.line_to(x + s - r, y);
    path.quad_to(x + s, y, x + s, y + r);
    path.line_to(x + s, y + s - r);
    path.quad_to(x + s, y + s, x + s - r, y + s);
    path.line_to(x + r, y + s);
    path.quad_to(x, y + s, x, y + s - r);
    path.line_to(x, y + r);
    path.quad_to(x, y, x + r, y);
    path.close();
    if let Some(path) = path.finish() {
        dst.fill_path(
            &path,
            &solid(0xffeca8, 40),
            tiny_skia::FillRule::Winding,
            Transform::identity(),
            None,
        );
        let stroke = tiny_skia::Stroke {
            width: (s / 42.).clamp(1., 3.),
            ..Default::default()
        };
        dst.stroke_path(
            &path,
            &solid(0xfff6df, 165),
            &stroke,
            Transform::identity(),
            None,
        );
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
    fn ends_remain_symmetric_and_convex_at_all_scales() {
        for height in [60, 95, 166, 213] {
            for radius in [6, 15, 30] {
                let mut p = Prefs::default();
                p.material.dock.radius = radius;
                p.material.dock.shadow = 0;
                p.material.dock.opacity = 50;
                let w = height * 5 + 3;
                let edges = Edges {
                    top: vec![0x809abc; w as usize],
                    bottom: vec![0x273756; w as usize],
                };
                let board = Plate::new(Plate::style(height as f32, &p), Some(&edges));
                let mut img = Pixmap::new(w, height).unwrap();
                board.blit(&mut img, 0., 0., w as f32);
                let mut last = height;
                for y in 0..height {
                    for x in 0..height {
                        let a = img.pixel(x, y).unwrap();
                        let b = img.pixel(w - 1 - x, y).unwrap();
                        assert!(
                            a.alpha().abs_diff(b.alpha()) <= 1,
                            "asymmetry h={height} x={x} y={y}"
                        );
                    }
                    let start = (0..height)
                        .find(|x| img.pixel(*x, y).unwrap().alpha() >= 32)
                        .unwrap();
                    if y <= height / 2 {
                        assert!(start <= last);
                    } else {
                        assert!(start >= last);
                    }
                    last = start;
                }
            }
        }
    }
    #[test]
    fn exit_uses_the_cached_sprite_and_honors_its_alpha() {
        let mut r = Renderer::new();
        let p = Prefs {
            icon_size: 40,
            ..Default::default()
        };
        let board = [0., 65., 120., 60.];
        let tile = Tile {
            key: "up".into(),
            x: 40.,
            y: 10.,
            size: 40.,
            ..Default::default()
        };
        r.paint(120, 125, board, std::slice::from_ref(&tile), &p);
        let mut prev = u64::MAX;
        for opacity in [1., 0.5, 0.] {
            let pixels = r.paint_motion(120, 125, board, &[], &p, &[(tile.clone(), opacity)]);
            let alpha: u64 = pixels[..120 * 50 * 4]
                .chunks_exact(4)
                .map(|px| px[3] as u64)
                .sum();
            assert!(alpha < prev);
            if opacity == 0. {
                assert_eq!(alpha, 0);
            }
            prev = alpha;
        }
    }
    #[test]
    fn manual_film_responds_on_both_sides_of_dock_opacity() {
        let mut p = Prefs {
            icon_size: 40,
            ..Default::default()
        };
        p.material.dock.opacity = 50;
        let mut renderer = Renderer::new();
        let tiles = [Tile {
            key: "up".into(),
            x: 40.,
            y: 10.,
            size: 40.,
            ..Default::default()
        }];
        let mut last = 0;
        for opacity in [5, 25, 50, 75, 100] {
            p.material.custom = Some(crate::glass::Finish {
                opacity,
                ..p.material.dock
            });
            let image = renderer.paint(120, 60, [0., 0., 120., 60.], &tiles, &p);
            let a = image[(40 * 120 + 60) * 4 + 3];
            assert!(a > last, "opacity={opacity}, alpha={a}, previous={last}");
            last = a;
        }
    }
    #[test]
    fn shared_glass_has_no_second_film_or_gradient() {
        for mode in 0..3 {
            let mut p = Prefs {
                icon_size: 44,
                ..Default::default()
            };
            p.material.mode = mode;
            let mut plain = Pixmap::new(SIDE, SIDE).unwrap();
            button(&mut plain, &p);
            let with_edge = with_shadow(&plain, Some(&p));
            for y in 50..150 {
                for x in 50..150 {
                    assert_eq!(with_edge.pixel(x + PAD, y + PAD).unwrap().alpha(), 0);
                }
            }
            assert!(plain.pixels().iter().any(|px| px.alpha() > 8));
            let mut custom = p.material.dock;
            custom.opacity = 75;
            p.material.custom = Some(custom);
            button(&mut plain, &p);
            assert!(plain.pixel(100, 100).unwrap().alpha() > 40);
        }
    }
    #[test]
    fn only_the_mark_is_recessed() {
        for white in [false, true] {
            let p = Prefs {
                white,
                icon_size: 44,
                ..Default::default()
            };
            let mut plain = Pixmap::new(SIDE, SIDE).unwrap();
            button(&mut plain, &p);
            let plain = with_shadow(&plain, Some(&p));
            for control in [false, true] {
                let mut marked = Pixmap::new(SIDE, SIDE).unwrap();
                mark(&mut marked, p.white, control);
                let marked = compose(&plain, &marked);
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

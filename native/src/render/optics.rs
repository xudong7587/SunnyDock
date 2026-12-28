//! Cached lighting for a continuous superellipse. The face stays transparent
//! to the real desktop. Only light transmitted by the shoulder and frost
//! comes from the narrow colour samples taken outside the plate.
use super::{depth, mix, over, sat};
use crate::backdrop::Edges;
use crate::glass::Finish;

// Smooth exp(-x) approximation within an 8-bit coverage step over
// the visible part of the glint. No transcendental calls per pixel.
pub(super) fn attenuation(x: f32) -> f32 {
    1. / (1. + x / 256.).powi(256)
}
pub(super) struct Lens {
    coverage: f32,
    pub film: f32,
    pub gloss: f32,
    pub rough: f32,
    pub refract: f32,
    pub sigma: f32,
    pub core: f32,
    pub scale: f32,
    pub mode: u8,
}
impl Lens {
    pub fn new(f: Finish, mode: u8, scale: f32) -> Self {
        let rough = f.roughness(mode);
        let sigma = if mode == 1 {
            21. * rough * rough
        } else {
            rough * (6. + 12. * rough)
        };
        Self {
            coverage: (1. - (-sigma * 0.57).exp()).max(if mode == 2 { 0.46 } else { 0. }),
            film: f.film(mode),
            gloss: (f.highlight as f32 * 0.01).sqrt(),
            rough,
            refract: f.refraction as f32 * 0.01,
            sigma,
            core: 0.045
                + 0.43 * rough * rough
                + match mode {
                    1 => 0.18,
                    2 => 0.1,
                    _ => 0.,
                },
            scale,
            mode,
        }
    }
    pub fn diffuse(&self, edges: &Edges) -> Edges {
        let n = (self.sigma * self.scale * 1.225).round() as usize;
        if n == 0 {
            return edges.clone();
        }
        edges.blurred(n).blurred(n)
    }
}

// Surface normals keep both ends convex. Vertical position alone made a
// dark stripe run through the centre of each side on dark backgrounds.
#[derive(Clone, Copy)]
pub(super) struct Ray {
    pub d: f32,
    nx: f32,
    ny: f32,
    q: f32,
    bend: f32,
}
impl Ray {
    pub fn new(x: f32, y: f32, w: f32, h: f32, r: f32, scale: f32) -> Self {
        let dx = r - x.min(w - x);
        let dy = r - y.min(h - y);
        let mut d = depth(x, y, w, h, r) / scale;
        let (nx, ny) = if dx > 0. && dy > 0. {
            let (norm, nx, ny) = super::corner(dx, dy);
            d *= (dx * nx + dy * ny) / norm.max(0.00001);
            (nx, ny)
        } else if dx > dy {
            (1., 0.)
        } else {
            (0., 1.)
        };
        let nx = if x < w * 0.5 { -nx } else { nx };
        let ny = if y < h * 0.5 { -ny } else { ny };
        let d = d.max(0.);
        let q = sat(1. - d / (11f32.min(h * 0.2 / scale)));
        let cos = (1. - q * q).max(0.).sqrt();
        let eta = 1. / 1.495;
        let slope = (1. - eta * eta * q * q).sqrt() - eta * cos;
        let bend = q * slope / (eta + cos * slope) * 0.74 + (1. - cos) * 0.26;
        Self { d, nx, ny, q, bend }
    }
    pub fn rim(self, p: &mut [u8], lens: &Lens, aa: f32) {
        if self.d > 11. {
            return;
        }
        let halo = |t: f32| 1. / (1. + t * t).powi(2);
        let line = halo((self.d - 0.22) / 0.37);
        let glint = attenuation(self.d * 1.60);
        let face = self.ny * self.ny;
        let horizon = if self.ny < 0. { 0.97 } else { 0.79 };
        let spec = 0.24 + (horizon - 0.24) * face;
        let focus = self.q * self.q * lens.refract;
        let prism = focus * (1. - 0.74 * lens.rough);
        let energy = lens.gloss * spec * (0.49 * line + 0.24 * glint)
            + 0.16 * prism * halo((self.d - 0.95 - 2.5 * lens.refract) / 1.6);
        let trough = 0.105 * focus * halo((self.d - 2.5) / 1.4);
        over(p, 0x17243a, aa * trough);
        over(
            p,
            mix(0xffffff, 0xc6e5ff, prism * (0.65 + 0.3 * self.ny)),
            aa * energy,
        );
    }
    pub fn transmitted(
        self,
        lens: &Lens,
        v: f32,
        offset: f32,
        height: f32,
        edges: Option<&Edges>,
    ) -> (u32, f32) {
        let distance =
            lens.scale * self.bend * lens.refract * if lens.mode == 1 { 9. } else { 14. };
        let t = sat(v - self.ny * distance / height);
        let color = if let Some(e) = edges {
            let i = (offset - self.nx * distance).clamp(0., (e.top.len() - 1) as f32) as usize;
            mix(e.top[i], e.bottom[i], t)
        } else {
            0x969fa9
        };
        let coverage = lens.coverage;
        let reach = self.q * self.q;
        let alpha =
            sat(coverage + reach * lens.refract * 1.8) * (lens.core + (0.81 - lens.core) * reach);
        (color, alpha)
    }
}
pub(super) fn spectrum(u: f32, v: f32) -> u32 {
    let bloom = |x: f32, y: f32| {
        let a = sat(1. - x * x - y * y);
        a * a * (3. - 2. * a)
    };
    let tint = mix(
        0xd2dae9,
        0x65eddc,
        0.76 * bloom((u - 0.44) / 0.50, (v - 1.20) / 1.62),
    );
    let tint = mix(
        tint,
        0xbb99ff,
        0.82 * bloom((u - 0.14) / 0.47, (v + 0.10) / 1.43),
    );
    let tint = mix(
        tint,
        0xf1aed9,
        0.74 * bloom((u - 0.90) / 0.46, (v - 0.18) / 1.64),
    );
    mix(
        tint,
        0x71b4ff,
        0.50 * bloom((u - 0.77) / 0.40, (v - 1.) / 1.0),
    )
}

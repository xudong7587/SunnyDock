//! Hot path for premultiplied sprites. The layout only needs square scale
//! and translation. Precompute horizontal taps once per sprite, use two
//! 8.8 channels per 32 bits and keep subpixel positions across frames.
use super::*;
const LANES: u64 = 0x00ff00ff00ff00ff;
const ROUND: u64 = 0x0080008000800080;
#[inline(always)]
fn expand(p: u32) -> u64 {
    let u = p as u64;
    (u | (u << 24)) & LANES
}
#[inline(always)]
fn pack(c: u64) -> u32 {
    (c | (c >> 24)) as u32
}
#[inline(always)]
fn lerp(a: u64, b: u64, k: u64) -> u64 {
    ((a * (256 - k) + b * k + ROUND) >> 8) & LANES
}
#[inline(always)]
fn compose(p: &mut tiny_skia::PremultipliedColorU8, src: u64) {
    let a = src >> 48;
    if a == 0 {
        return;
    }
    let value = if a == 255 {
        src
    } else {
        let bg = expand(u32::from_le_bytes([
            p.red(),
            p.green(),
            p.blue(),
            p.alpha(),
        ]));
        let mul = bg * (255 - a) + ROUND;
        src + (((mul + ((mul >> 8) & LANES)) >> 8) & LANES)
    };
    let [r, g, b, a] = pack(value).to_le_bytes();
    if let Some(c) = tiny_skia::PremultipliedColorU8::from_rgba(r, g, b, a) {
        *p = c;
    }
}
#[inline(always)]
fn pixel(p: tiny_skia::PremultipliedColorU8) -> u64 {
    expand(u32::from_le_bytes([
        p.red(),
        p.green(),
        p.blue(),
        p.alpha(),
    ]))
}
// Only scale premultiplied colour, leaving the original silhouette, shadow
// opacity and the glass behind each icon untouched.
#[inline(always)]
fn dim(pixel: u64, light: u16) -> u64 {
    const RGB: u64 = 0x000000ff00ff00ff;
    (pixel & !RGB) | ((((pixel & RGB) * light as u64 + ROUND) >> 8) & RGB)
}
pub(super) fn draw<const DIM: bool>(
    dst: &mut Pixmap,
    src: &Pixmap,
    x: f32,
    y: f32,
    size: f32,
    light: u16,
) {
    let (w, h) = (dst.width() as usize, dst.height() as usize);
    let sw = src.width() as usize;
    let left = x.floor().max(0.) as usize;
    let right = ((x + size).ceil().max(0.) as usize).min(w);
    let top = y.floor().max(0.) as usize;
    let bottom = ((y + size).ceil().max(0.) as usize).min(h);
    if right <= left || bottom <= top {
        return;
    }
    const CAP: usize = 1024;
    if right - left > CAP || sw < 2 || src.height() != src.width() {
        super::scaled(dst, src, x, y, size, size);
        return;
    }
    let step = sw as f32 / size;
    let tap = |p: f32| {
        let t = ((p + 0.5) * step - 0.5).clamp(0., (sw - 1) as f32);
        let k = (t as usize).min(sw - 2);
        (k, ((t - k as f32) * 256. + 0.5) as u64)
    };
    let mut taps = [(0usize, 0u64); CAP];
    for (j, t) in taps[..right - left].iter_mut().enumerate() {
        *t = tap((left + j) as f32 - x);
    }
    let src = src.pixels();
    let dst = dst.pixels_mut();
    for row in top..bottom {
        let (v, fy) = tap(row as f32 - y);
        let above = &src[v * sw..(v + 1) * sw];
        let below = &src[(v + 1) * sw..(v + 2) * sw];
        for (d, &(u, fx)) in dst[row * w + left..row * w + right].iter_mut().zip(&taps) {
            let a = lerp(pixel(above[u]), pixel(above[u + 1]), fx);
            let b = lerp(pixel(below[u]), pixel(below[u + 1]), fx);
            let px = lerp(a, b, fy);
            compose(d, if DIM { dim(px, light) } else { px });
        }
    }
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn dim_keeps_transparency_and_does_not_tint() {
        for a in 0..=255u8 {
            let p = expand(u32::from_le_bytes([a, a / 2, 0, a]));
            assert_eq!(dim(p, 256), p);
            let [r, g, b, alpha] = pack(dim(p, 171)).to_le_bytes();
            assert_eq!((b, alpha), (0, a));
            assert_eq!(r, ((a as u32 * 171 + 128) >> 8) as u8);
            assert_eq!(g, ((a as u32 / 2 * 171 + 128) >> 8) as u8);
        }
    }
    #[test]
    fn channels_match_reference() {
        for n in 0..=255u8 {
            let c = u32::from_le_bytes([n, n / 3, 255 - n, 255]);
            assert_eq!(pack(expand(c)), c);
            let mut px = tiny_skia::PremultipliedColorU8::from_rgba(199, 66, 1, 255).unwrap();
            compose(&mut px, expand(u32::from_le_bytes([n, 0, n / 4, n])));
            assert_eq!(px.alpha(), 255);
            assert_eq!(
                px.red() as u32,
                n as u32 + (199 * (255 - n as u32) + 127) / 255
            );
        }
    }
}

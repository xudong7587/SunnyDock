/// The settings and Studio mark from Settings.MakeLogo, in its 100-unit grid.
pub(super) fn settings(dst: &mut tiny_skia::Pixmap) {
    use super::{mix, over, sat};

    let side = dst.width() as usize;
    let scale = side as f32 / 100.0;
    let coverage = |d: f32| sat(0.5 + d * scale);
    let (blue_y, blue_x) = 64_f32.to_radians().sin_cos();
    let (bar_y, bar_x) = 85_f32.to_radians().sin_cos();
    for (i, pixel) in dst.data_mut().chunks_exact_mut(4).enumerate() {
        let x = (i % side) as f32 / scale + 0.5 / scale;
        let y = (i / side) as f32 / scale + 0.5 / scale;
        let dx = (x - 50.0).abs();
        let dy = (y - 50.0).abs();
        let edge = 25.0 - (dx - 24.0).max(0.0).hypot((dy - 24.0).max(0.0));
        if edge < -1.0 {
            continue;
        }
        let position = ((x - 1.0) * blue_x + (y - 1.0) * blue_y) / 98.0;
        over(pixel, mix(0x43c4ff, 0x4947de, position), coverage(edge));
        over(pixel, 0x9dd8ff, coverage(0.5 - edge.abs()));

        let sheen = 23.0
            - (dx - 24.0)
                .max(0.0)
                .hypot(((y - 32.0).abs() - 6.0).max(0.0));
        over(
            pixel,
            0xffffff,
            coverage(sheen) * sat((61.0 - y) / 58.0) * (87.0 / 255.0),
        );

        for (cx, h) in [(30.0, 30.0), (50.0, 55.0), (70.0, 39.0)] {
            let u = x - cx;
            if u.abs() > 8.0 {
                continue;
            }
            let capsule = |v: f32| 7.0 - u.hypot((v.abs() - h * 0.5 + 7.0).max(0.0));
            over(
                pixel,
                0x24279e,
                coverage(capsule(y - 53.0)) * (68.0 / 255.0),
            );
            let d = capsule(y - 50.0);
            let t = (u / 14.0 + 0.5) * bar_x + ((y - 50.0) / h + 0.5) * bar_y;
            over(pixel, mix(0xffffff, 0xdfeeff, t), coverage(d));
            over(pixel, 0xffffff, coverage(0.4 - d.abs()));
        }
    }
}

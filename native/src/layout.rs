use super::*;
mod motion;
fn num(v: &Value, default: f32) -> f32 {
    v.as_f64()
        .map(|x| x as f32)
        .unwrap_or(default)
        .clamp(0., 100.)
}
fn yes(v: &Value) -> bool {
    v.as_bool() == Some(true)
}
pub fn list(v: &Value) -> impl Iterator<Item = &str> {
    v.as_array().into_iter().flatten().filter_map(Value::as_str)
}
fn art(profile: &Path, c: &Value, key: &str) -> Option<PathBuf> {
    let file = c["art"][key].as_str()?;
    if !file.to_lowercase().ends_with(".png") || file.contains(['\\', '/', ':']) {
        return None;
    }
    Some(profile.join("icons").join(file))
}
pub struct Model {
    pub config: Value,
    pub ink: Vec<(String, bool)>,
    pub apps: Vec<App>,
    pub tiles: Vec<Tile>,
    pub prefs: Prefs,
    pub primary: bool,
    pub pitch: f32,
    pub icon: f32,
    pub gap: f32,
    pub scale: f32,
}
impl Model {
    pub fn new(profile: &Path, c: Value, apps: Vec<App>) -> Self {
        let (quota, reset) = quota::read(profile, &c);
        let prefs = Prefs {
            white: c["whiteDivider"].as_bool().unwrap_or(true),
            material: glass::Material::from_config(&c),
            icon_size: num(&c["iconSize"], 44.).clamp(20., 56.) as u8,
            clock: num(&c["clock"], 2.) as i32,
            date: num(&c["date"], 2.) as i32,
            quota,
            reset,
            divider: None,
            frames: c["frames"].as_bool().unwrap_or(true),
            quota_style: num(&c["quotaStyle"], 0.) as i32,
        };
        let mut tiles = vec![Tile {
            key: "win".into(),
            label: "开始".into(),
            art: art(profile, &c, "win"),
            ..Default::default()
        }];
        tiles.extend(apps.iter().map(|a| Tile {
            key: if a.own_settings {
                "sunnydock:settings".into()
            } else {
                a.key.clone()
            },
            label: a.label.clone(),
            art: a.art.clone(),
            fallback: a.fallback.clone(),
            running: !a.windows.is_empty(),
            active: a.active,
            ..Default::default()
        }));
        let tray = json(profile.join("native-tray.json")).unwrap_or_default();
        let items = tray.as_array().map(|a| a.as_slice()).unwrap_or_default();
        let tray_keys = items
            .iter()
            .filter_map(|v| v["key"].as_str())
            .filter(|k| k.starts_with("tray:"));
        for key in list(&c["rightOrder"])
            .chain(["up"])
            .chain(tray_keys)
            .chain(["cw", "control", "clock", "date"])
        {
            if list(&c["hiddenWidgets"]).any(|k| k == key) || tiles.iter().any(|t| t.key == key) {
                continue;
            }
            let mut icon = None;
            let label = match key {
                "up" => "隐藏图标",
                "cw" => "Codex 用量",
                "control" => "快速设置",
                "clock" => "时钟",
                "date" => "日历",
                k if k.starts_with("tray:") => {
                    let Some(item) = items.iter().find(|v| v["key"].as_str() == Some(k)) else {
                        continue;
                    };
                    icon = item["art"]
                        .as_str()
                        .map(PathBuf::from)
                        .filter(|p| p.parent() == Some(profile.join("native-tray").as_path()));
                    item["label"].as_str().unwrap_or("托盘")
                }
                _ => continue,
            };
            if yes(&c["widgetThemes"][key]) {
                icon = art(profile, &c, key).or(icon)
            }
            tiles.push(Tile {
                key: key.into(),
                label: label.into(),
                art: icon,
                ..Default::default()
            });
        }
        let icon = prefs.icon_size as f32;
        Self {
            icon,
            pitch: icon + num(&c["spacing"], 6.).min(32.),
            gap: num(&c["bottomGap"], 8.).min(24.),
            scale: (c["scale"].as_f64().unwrap_or(100.) as f32 / 100.).clamp(0.4, 4.),
            primary: yes(&c["primaryOnly"]),
            config: c,
            ink: vec![],
            apps,
            tiles,
            prefs,
        }
    }
    pub fn same(&self, b: &Self) -> bool {
        self.config == b.config
            && self.ink == b.ink
            && self.prefs.quota == b.prefs.quota
            && self.prefs.reset == b.prefs.reset
            && self.apps.len() == b.apps.len()
            && self.tiles.len() == b.tiles.len()
            && self.apps.iter().zip(&b.apps).all(|(a, b)| {
                a.windows == b.windows
                    && a.window_owners == b.window_owners
                    && a.path == b.path
                    && a.pinned == b.pinned
            })
            && self.tiles.iter().zip(&b.tiles).all(|(a, b)| {
                a.key == b.key
                    && a.label == b.label
                    && a.art == b.art
                    && a.active == b.active
                    && a.fallback.as_ref().map(Arc::as_ptr) == b.fallback.as_ref().map(Arc::as_ptr)
            })
    }
    // Optional automatic contrast. Sample a single point just outside each
    // plate, off the UI thread. Only the resulting boolean is retained.
    pub fn contrast(&mut self, previous: &[(String, bool)]) {
        if !self.config["whiteDivider"].is_null() {
            return;
        }
        unsafe {
            let dc = GetDC(null_mut());
            if dc.is_null() {
                return;
            }
            for s in screens(self.primary) {
                let l = Layout::new(self, &s);
                let x = l.x + l.prefs.divider.unwrap_or(l.w as f32 * 0.5) as i32;
                let color = GetPixel(dc, x, l.top() - 4);
                if color == 0xffffffff {
                    continue;
                }
                let y =
                    ((color & 255) * 30 + ((color >> 8) & 255) * 59 + ((color >> 16) & 255) * 11)
                        / 100;
                let old = previous
                    .iter()
                    .find(|(k, _)| *k == s.device)
                    .is_some_and(|(_, w)| *w);
                self.ink.push((s.device, y < if old { 149 } else { 123 }));
            }
            ReleaseDC(null_mut(), dc);
        }
    }
    pub fn app(&self, i: usize) -> Option<&App> {
        self.apps.get(i.checked_sub(1)?)
    }
}
pub struct Layout {
    pub tiles: Vec<Tile>,
    // Draw-only. The indices in tiles always match the current Model.
    pub exits: Vec<(Tile, f32)>,
    pub prefs: Prefs,
    pub board: [f32; 4],
    pub x: i32,
    pub y: i32,
    pub w: i32,
    pub h: i32,
    pub height: i32,
    k: f32,
    base: f32,
    pitch: f32,
    icon: f32,
    split: usize,
    weights: Vec<(f32, f32)>,
    motion: Option<motion::Transition>,
}
impl Layout {
    pub fn new(m: &Model, s: &Screen) -> Self {
        let n = m.tiles.len();
        let split = m.apps.len() + 1;
        let base = 12.5 + m.pitch * n as f32 + if n > split { 22.5 } else { 0. };
        let k = (m.scale * s.dpi)
            .min((s.w as f32 - 8.) / (base + 12.))
            .min((s.h as f32 * 0.5 - 2.) / (60. + m.gap));
        let w = (((base + 126.) * k).ceil() as i32).min(s.w);
        let h = (112. * k).ceil() as i32;
        let x = s.l + (s.w - w) / 2;
        let y = s.t + s.h - h;
        let height = ((60. + m.gap) * k).ceil() as i32;
        let mut l = Self {
            tiles: m.tiles.clone(),
            exits: Vec::new(),
            prefs: m.prefs.clone(),
            board: [0., (h - height) as f32, 0., 60. * k],
            x,
            y,
            w,
            h,
            height,
            k,
            base: base * k,
            pitch: m.pitch * k,
            icon: m.icon * k,
            split,
            weights: vec![(0., 0.); n],
            motion: None,
        };
        if let Some((_, white)) = m.ink.iter().find(|(k, _)| *k == s.device) {
            l.prefs.white = *white;
        }
        l.step(None, 1.);
        l
    }
    pub fn top(&self) -> i32 {
        self.y + self.board[1] as i32
    }
    pub fn start_center(&self) -> i32 {
        let [x, _, w, _] = self.target_bounds();
        x + ((w as f32 - self.base) * 0.5 + 6.25 * self.k + self.pitch / 2.).round() as i32
    }
    pub fn center(&self, i: usize) -> i32 {
        self.x + (self.tiles[i].x + self.tiles[i].size * 0.5).round() as i32
    }
    pub fn commit_app(&mut self, from: usize, to: usize) {
        let tile = self.tiles.remove(from);
        self.tiles.insert(to, tile);
        self.step(None, 0.);
    }
    // Drag previews move artwork only. Test against the unshifted slots,
    // never against a neighbour that is sliding away from the pointer.
    pub fn app_slot(&self, p: POINT, previous: Option<usize>) -> Option<usize> {
        if self.split <= 1 {
            return None;
        }
        let x = (p.x - self.x) as f32;
        let y = (p.y - self.y) as f32;
        let margin = (self.pitch - self.icon) * 0.5;
        let last = self.split - 1;
        let end = self.prefs.divider.unwrap_or(self.board[0] + self.board[2]);
        let top = self.tiles[1..self.split]
            .iter()
            .fold(self.board[1], |a, t| a.min(t.y));
        if x < self.tiles[1].x - margin
            || x >= end
            || y < top - 3. * self.k
            || y > self.board[1] + self.board[3]
        {
            return None;
        }
        let mut slot = (1..last)
            .find(|&i| x < self.tiles[i + 1].x - margin)
            .unwrap_or(last);
        if let Some(old) = previous.filter(|&i| (1..self.split).contains(&i)) {
            if old.abs_diff(slot) == 1 {
                let edge = self.tiles[old.max(slot)].x - margin;
                if (x - edge).abs() < self.pitch * 0.075 {
                    slot = old;
                }
            }
        }
        Some(slot)
    }
    // Use the animated positions, including during magnification and reflow.
    // Return the insertion slot plus its local indicator position.
    pub fn tray_slot(&self, p: POINT) -> Option<(usize, i32)> {
        let x = (p.x - self.x) as f32;
        let y = (p.y - self.y) as f32;
        let [left, top, width, height] = self.board;
        let divider = self.prefs.divider?;
        if x < divider
            || x > left + width
            || y > top + height
            || (y < top && !self.hit(p).is_some_and(|i| i >= self.split))
        {
            return None;
        }
        let right = &self.tiles[self.split..];
        let slot = right.iter().take_while(|t| x >= t.x + t.size * 0.5).count();
        let from = if slot == 0 {
            divider
        } else {
            right[slot - 1].x + right[slot - 1].size
        };
        let to = right.get(slot).map_or(left + width, |t| t.x);
        Some((slot, ((from + to) * 0.5).round() as i32))
    }
    pub fn hit(&self, p: POINT) -> Option<usize> {
        let x = (p.x - self.x) as f32;
        let y = (p.y - self.y) as f32;
        let margin = (self.pitch - self.icon) * 0.5 * (self.board[3] / (60. * self.k));
        self.tiles.iter().position(|t| {
            x >= t.x - margin
                && x < t.x + t.size + margin
                && y >= t.y.min(self.board[1])
                && y <= self.board[1] + self.board[3]
        })
    }
    pub fn step(&mut self, mouse: Option<i32>, dt: f32) -> bool {
        let remaining = self.advance(dt);
        let [x0, y0, width, height] = self.target_bounds();
        let left = (x0 - self.x) as f32;
        self.board[1] = (y0 - self.y + height - self.height) as f32;
        self.board[3] = 60. * self.k;
        let resize = self.motion.as_ref().map_or(0., |m| m.board[3] * remaining);
        let reach = 2.4 * self.pitch * (1. + resize / self.board[3]);
        let freq = if mouse.is_some() { 46. } else { 32. };
        let fall = (-freq * dt).exp();
        let mut sum = 0.;
        let mut moving = false;
        for (i, (w, v)) in self.weights.iter_mut().enumerate() {
            let mut center = left
                + (width as f32 - self.base) / 2.
                + 6.25 * self.k
                + (i as f32 + 0.5) * self.pitch
                + if i >= self.split { 22.5 * self.k } else { 0. };
            if let Some(flow) = &self.motion {
                center += flow.shift(i) * remaining;
            }
            let goal = mouse.map_or(0., |x| {
                let d = (((x - self.x) as f32 - center).abs() / reach).min(1.);
                0.5 + 0.5 * (d * std::f32::consts::PI).cos()
            });
            let delta = *w - goal;
            if delta.abs() < 0.00045 && v.abs() < 0.025 {
                *w = goal;
                *v = 0.;
            } else {
                let vel = *v + freq * delta;
                *w = (goal + (delta + vel * dt) * fall).clamp(0., 1.);
                *v = (*v - freq * vel * dt) * fall;
                moving = true;
            }
            sum += *w * self.icon;
        }
        let mut room = width as f32 - self.base - 8. * self.k;
        let mut magnification = 1.;
        if resize != 0. {
            magnification = 1. - remaining;
        } else if let Some(flow) = &self.motion {
            // Keep a magnified row inside the temporary viewport too.
            let center = left + width as f32 * 0.5 + flow.center_shift() * remaining;
            room = room.min(
                2. * center.min(self.w as f32 - center) - self.base - flow.board[2] * remaining,
            );
        }
        let gain = (room / sum.max(1.)).clamp(0., 0.46);
        self.board[2] = self.base + gain * sum * magnification;
        self.board[0] = left + (width as f32 - self.board[2]) / 2.;
        let mut x = self.board[0] + 6.25 * self.k;
        self.prefs.divider = None;
        for (i, t) in self.tiles.iter_mut().enumerate() {
            if i == self.split {
                self.prefs.divider = Some(x + 11.25 * self.k);
                x += 22.5 * self.k;
            }
            let weight = self.weights[i].0 * magnification;
            t.size = self.icon * (1. + weight * gain);
            t.x = x + (self.pitch - self.icon) / 2.;
            t.y = self.board[1] + (self.board[3] - self.icon) * 0.5
                - (t.size - self.icon)
                - 2. * self.k * weight;
            x += self.pitch + t.size - self.icon;
        }
        if let Some(flow) = &self.motion {
            flow.apply(
                &mut self.board,
                &mut self.prefs.divider,
                &mut self.tiles,
                remaining,
            );
            moving = true;
        }
        moving
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use serde_json::json;
    fn model(n: usize) -> Model {
        let apps = (0..n)
            .map(|i| App {
                key: format!("test-{i}"),
                ..Default::default()
            })
            .collect();
        Model::new(
            &std::env::temp_dir().join("SunnyDock.LayoutTest.Empty"),
            json!({
            "iconSize":44,"spacing":6,"scale":184,"bottomGap":8,"hiddenWidgets":["cw"],
            "rightOrder":["clock","control","date","up"],"clock":2,"date":2,
            "styles":[{"radius":15,"opacity":8,"shadow":12,"highlight":33}]}),
            apps,
        )
    }
    fn screen(width: i32) -> Screen {
        Screen {
            device: "test".into(),
            l: -width,
            t: -80,
            w: width,
            h: 1080,
            dpi: 1.25,
            primary: true,
        }
    }
    #[test]
    fn app_slots_respect_start_divider_and_hysteresis() {
        for width in [800, 1920, 3840] {
            let mut l = Layout::new(&model(12), &screen(width));
            assert_eq!(l.app_slot(at(&l, 0), None), None);
            assert_eq!(l.app_slot(at(&l, l.split), None), None);
            for i in 1..l.split {
                let p = at(&l, i);
                for _ in 0..32 {
                    l.step(Some(p.x), 0.008);
                }
                let cur = at(&l, i);
                assert_eq!(l.app_slot(cur, Some(i)), Some(i));
                assert_eq!(
                    l.app_slot(
                        POINT {
                            x: cur.x,
                            y: l.y - 60
                        },
                        Some(i)
                    ),
                    None
                );
                if i > 1 {
                    let boundary = l.x + (l.tiles[i].x - (l.pitch - l.icon) / 2.).round() as i32;
                    for dx in [-1, 0, 1] {
                        let pt = POINT {
                            x: boundary + dx,
                            y: l.top() + 10,
                        };
                        assert_eq!(l.app_slot(pt, Some(i - 1)), Some(i - 1));
                        assert_eq!(l.app_slot(pt, Some(i)), Some(i));
                    }
                }
            }
        }
        let l = Layout::new(&model(0), &screen(1920));
        assert!(l.app_slot(at(&l, 0), None).is_none());
    }
    #[test]
    fn tray_slots_use_live_bounds_on_negative_monitor() {
        let mut l = Layout::new(&model(3), &screen(1920));
        let x = l.center(l.split);
        for _ in 0..10 {
            l.step(Some(x), 0.016);
        }
        let point = |x| POINT { x, y: l.top() + 20 };
        assert!(l.tray_slot(point(l.center(1))).is_none());
        assert!(l.tray_slot(point(l.x + l.w)).is_none());
        assert!(l.tray_slot(POINT { x, y: l.y - 1 }).is_none());
        for i in l.split..l.tiles.len() {
            let x = l.center(i);
            assert_eq!(l.tray_slot(point(x - 2)).unwrap().0, i - l.split);
            assert_eq!(l.tray_slot(point(x + 2)).unwrap().0, i - l.split + 1);
        }
    }
    fn row(s: &Screen, entries: &[(usize, bool, usize)]) -> Layout {
        let apps = entries
            .iter()
            .map(|&(id, pinned, count)| App {
                key: format!("test-{id}"),
                pinned,
                windows: vec![1; count],
                ..Default::default()
            })
            .collect();
        let m = Model::new(
            &std::env::temp_dir().join("SunnyDock.LayoutTest.Empty"),
            model(0).config,
            apps,
        );
        Layout::new(&m, s)
    }
    fn at(l: &Layout, index: usize) -> POINT {
        let t = &l.tiles[index];
        POINT {
            x: l.center(index),
            y: l.y + (t.y + t.size * 0.5).round() as i32,
        }
    }
    fn divider(l: &Layout) -> f32 {
        l.x as f32 + l.prefs.divider.unwrap()
    }
    #[test]
    fn only_the_last_unpinned_window_removes_a_slot() {
        let s = screen(2560);
        let old = row(&s, &[(1, true, 1), (2, false, 2), (3, false, 1)]);
        let mut fewer = row(&s, &[(1, true, 0), (2, false, 1), (3, false, 1)]);
        assert!(!fewer.inherit(&old, None, true));
        assert!(fewer.exits.is_empty());
        assert!(!fewer.tiles[1].running && fewer.tiles[2].running);
        let mut new = row(&s, &[(1, true, 0), (3, false, 1)]);
        let target = row(&s, &[(1, true, 0), (3, false, 1)]);
        assert!(new.inherit(&fewer, None, true));
        assert_eq!(new.tiles.len(), target.tiles.len());
        assert_eq!(new.tiles[2].key, "test-3");
        assert_eq!(new.exits.len(), 1);
        assert_eq!(new.exits[0].0.key, "test-2");
        assert!(!new.exits[0].0.running && !new.exits[0].0.active);
        assert_eq!(new.hit(at(&fewer, 2)), None);
        assert_eq!(new.hit(at(&fewer, 3)), Some(2));
        assert_eq!(new.center(1), fewer.center(1));
        assert!((divider(&new) - divider(&fewer)).abs() < 0.01);
        let icon = &new.exits[0].0;
        let (size, top) = (icon.size, icon.y);
        assert!(new.step(None, 0.30));
        let (icon, alpha) = &new.exits[0];
        assert!(icon.size < size && icon.size > 0. && icon.y > top && *alpha == 1.);
        assert!(new.center(1) > fewer.center(1) && new.center(1) < target.center(1));
        assert!(new.center(2) < fewer.center(3) && new.center(2) > target.center(2));
        assert!(divider(&new) < divider(&fewer) && divider(&new) > divider(&target));
        assert!(new.step(None, 0.20));
        assert!(new.exits[0].1 > 0. && new.exits[0].1 < 1.);
        assert!(!new.step(None, 0.11));
        assert!(new.exits.is_empty() && new.motion.is_none());
        assert_eq!(new.board, target.board);
        assert_eq!(
            (new.x, new.y, new.w, new.h),
            (target.x, target.y, target.w, target.h)
        );
        assert_eq!(new.prefs.divider, target.prefs.divider);
        for i in 0..new.tiles.len() {
            assert_eq!(new.center(i), target.center(i));
            assert_eq!(new.hit(at(&new, i)), Some(i));
        }
    }
    #[test]
    fn refresh_and_reopen_do_not_replay_departures() {
        let s = screen(2560);
        let old = Layout::new(&model(4), &s);
        let mut first = Layout::new(&model(3), &s);
        first.inherit(&old, None, true);
        first.step(None, 0.25);
        let mut refresh = Layout::new(&model(3), &s);
        assert!(refresh.inherit(&first, None, true));
        assert_eq!(refresh.exits[0].0.size, first.exits[0].0.size);
        let mut second = Layout::new(&model(2), &s);
        assert!(second.inherit(&refresh, None, true));
        assert_eq!(second.exits.len(), 2);
        assert_eq!(second.center(1), first.center(1));
        second.step(None, 0.36);
        assert_eq!(second.exits.len(), 1);
        let leaving = &second.exits[0].0;
        assert_eq!(leaving.key, "test-2");
        let mut returned = Layout::new(&model(3), &s);
        assert!(returned.inherit(&second, None, true));
        assert!(returned.exits.is_empty());
        assert_eq!(returned.tiles[3].key, leaving.key);
        assert!((returned.tiles[3].size - leaving.size).abs() < 0.01);
        assert!(!returned.step(None, 0.35));
        assert_eq!(returned.board, Layout::new(&model(3), &s).board);
    }
    #[test]
    fn mass_exit_retains_hover_hit_boxes_and_respects_disabled_animation() {
        let s = screen(1280);
        let mut old = Layout::new(&model(25), &s);
        let hover = old.center(1);
        old.step(Some(hover), 0.5);
        let mut new = Layout::new(&model(6), &s);
        let mut instant = Layout::new(&model(6), &s);
        instant.inherit(&old, None, false);
        assert!(instant.motion.is_none() && instant.exits.is_empty());
        assert!(new.inherit(&old, Some(hover), true));
        assert_eq!(new.exits.len(), 19);
        assert!(new.w >= old.w && new.h >= old.h);
        assert_eq!(new.center(1), old.center(1));
        assert_eq!(new.hit(at(&old, 1)), Some(1));
        for _ in 0..39 {
            let x = new.center(1);
            new.step(Some(x), 1. / 60.);
            assert!(new.board[0] >= -0.01 && new.board[0] + new.board[2] <= new.w as f32 + 0.01);
            assert_eq!(new.hit(at(&new, 1)), Some(1));
            assert!(new.prefs.divider.unwrap() > new.tiles[6].x);
            assert!(new.prefs.divider.unwrap() < new.tiles[7].x);
        }
        assert!(new.motion.is_none() && new.exits.is_empty());
        assert!(new.tiles[1].size > instant.tiles[1].size);
    }
    #[test]
    fn releasing_hover_during_extreme_resize_keeps_every_frame_valid() {
        let s = screen(1280);
        let mut old = Layout::new(&model(75), &s);
        let hover = old.center(1);
        old.step(Some(hover), 0.5);
        let mut new = Layout::new(&model(1), &s);
        assert!(new.icon > 5. * old.icon);
        assert!(new.inherit(&old, Some(hover), true));
        let mut last_size = new.exits[0].0.size;
        for frame in 1..=90 {
            let mouse = (25..52).contains(&frame).then(|| new.center(1));
            let moving = new.step(mouse, 1. / 144.);
            if frame <= 86 {
                assert!(moving);
                let departing = &new.exits[0].0;
                assert!(departing.size > 0. && departing.size <= last_size);
                last_size = departing.size;
            }
            assert!(new.board[0] >= -0.01 && new.board[0] + new.board[2] <= new.w as f32 + 0.01);
            for (i, t) in new.tiles.iter().enumerate() {
                assert!(t.size > 0. && t.x >= 0. && t.y >= 0.);
                assert!(t.x + t.size <= new.w as f32 && t.y + t.size <= new.h as f32);
                assert_eq!(new.hit(at(&new, i)), Some(i), "frame {frame}, tile {i}");
            }
            let split = new.prefs.divider.unwrap();
            assert!(new.tiles[1].x + new.tiles[1].size < split && split < new.tiles[2].x);
        }
        assert!(new.motion.is_none() && new.exits.is_empty());
    }
    #[test]
    fn removing_all_widgets_clears_the_divider() {
        let s = screen(2560);
        let mut m = model(2);
        let old = Layout::new(&m, &s);
        m.tiles.truncate(m.apps.len() + 1);
        let mut new = Layout::new(&m, &s);
        assert!(new.inherit(&old, None, true));
        assert_eq!(new.exits.len(), 4);
        assert!(new.prefs.divider.is_none());
        assert!(!new.step(None, 1.));
        assert!(new.exits.is_empty() && new.prefs.divider.is_none());
    }
    #[test]
    fn scaled_layout_stays_on_monitor() {
        for (w, dpi, n) in [
            (2560, 1.5, 8),
            (1280, 1.25, 25),
            (3840, 2., 0),
            (1920, 1., 75),
        ] {
            let s = Screen {
                device: "test".into(),
                l: -w,
                t: -100,
                w,
                h: 1080,
                dpi,
                primary: true,
            };
            let m = model(n);
            let mut l = Layout::new(&m, &s);
            assert_eq!(l.tiles.len(), n + 5);
            assert_eq!(l.tiles[n + 1].key, "clock");
            assert!(l.x >= s.l && l.x + l.w <= s.l + s.w);
            assert_eq!(l.top() + l.height, s.t + s.h);
            for i in 0..l.tiles.len() {
                let x = l.center(i);
                l.step(Some(x), 0.5);
                assert!(l.board[0] >= 0. && l.board[2] <= l.w as f32);
                let t = &l.tiles[i];
                assert!(
                    t.x >= 0.
                        && t.y >= 0.
                        && t.x + t.size <= l.w as f32
                        && t.y + t.size <= l.h as f32
                );
                assert_eq!(
                    l.hit(POINT {
                        x: l.center(i),
                        y: l.y + (t.y + t.size / 2.) as i32
                    }),
                    Some(i)
                );
                l.step(None, 1.);
            }
        }
    }
    #[test]
    fn rendered_bgra_is_premultiplied_and_nonempty() {
        let s = Screen {
            device: "test".into(),
            l: 0,
            t: 0,
            w: 1280,
            h: 720,
            dpi: 1.,
            primary: true,
        };
        let l = Layout::new(&model(1), &s);
        let mut r = render::Renderer::new();
        let b = r.paint(l.w as _, l.h as _, l.board, &l.tiles, &l.prefs);
        assert_eq!(b.len(), (l.w * l.h * 4) as usize);
        assert!(b.chunks_exact(4).any(|c| c[3] > 240));
        assert!(b
            .chunks_exact(4)
            .all(|c| c[0] <= c[3] && c[1] <= c[3] && c[2] <= c[3]));
    }
}

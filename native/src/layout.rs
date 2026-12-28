use super::*;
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
        let mode = c["mode"].as_u64().unwrap_or(0).min(2) as usize;
        let s = &c["styles"][mode];
        let widget = if yes(&c["manualWidgetGlass"]) {
            &c["widgetGlass"]
        } else {
            &Value::Null
        };
        let opacity = num(&s["opacity"], 8.);
        let radius = num(&s["radius"], 15.).clamp(6., 30.);
        let highlight = num(&s["highlight"], 33.);
        let shadow = num(&s["shadow"], 12.);
        let bound = yes(&c["codexBound"]);
        let cache = profile.join("native-quota.txt");
        let fresh = cache
            .metadata()
            .and_then(|m| m.modified())
            .ok()
            .and_then(|v| v.elapsed().ok())
            .is_some_and(|age| age < Duration::from_secs(630));
        let sample = if bound && fresh {
            fs::read_to_string(profile.join("native-quota.txt")).unwrap_or_default()
        } else {
            String::new()
        };
        let (q, r) = sample.trim().split_once('|').unwrap_or(("", ""));
        let prefs = Prefs {
            white: c["whiteDivider"].as_bool().unwrap_or(true),
            mode: mode as i32,
            opacity,
            radius,
            shadow,
            highlight,
            clock: num(&c["clock"], 2.) as i32,
            date: num(&c["date"], 2.) as i32,
            quota: q.parse::<u8>().ok().filter(|x| *x <= 100),
            reset: r.chars().take(12).collect(),
            divider: None,
            frames: c["frames"].as_bool().unwrap_or(true),
            quota_style: num(&c["quotaStyle"], 0.) as i32,
            widget_radius: num(&widget["radius"], radius),
            widget_highlight: num(&widget["highlight"], highlight),
            widget_opacity: num(&widget["opacity"], opacity + 10.),
            widget_shadow: num(&widget["shadow"], shadow),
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
        let icon = num(&c["iconSize"], 44.).clamp(20., 56.);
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
        };
        if let Some((_, white)) = m.ink.iter().find(|(k, _)| *k == s.device) {
            l.prefs.white = *white;
        }
        l.step(None, 1.);
        l
    }
    pub fn inherit(&mut self, old: &Self, mouse: Option<i32>) {
        if self.weights.len() == old.weights.len()
            && self
                .tiles
                .iter()
                .zip(&old.tiles)
                .all(|(a, b)| a.key == b.key)
        {
            self.weights.clone_from(&old.weights);
            self.step(mouse, 0.);
        } else {
            self.step(mouse, 1.);
        }
    }
    pub fn top(&self) -> i32 {
        self.y + self.board[1] as i32
    }
    pub fn start_center(&self) -> i32 {
        self.x
            + ((self.w as f32 - self.base) * 0.5 + 6.25 * self.k + self.pitch / 2.).round() as i32
    }
    pub fn center(&self, i: usize) -> i32 {
        self.x + (self.tiles[i].x + self.tiles[i].size * 0.5).round() as i32
    }
    pub fn hit(&self, p: POINT) -> Option<usize> {
        let x = (p.x - self.x) as f32;
        let y = (p.y - self.y) as f32;
        self.tiles.iter().position(|t| {
            let margin = (self.pitch - self.icon) * 0.5;
            x >= t.x - margin
                && x < t.x + t.size + margin
                && y >= t.y.min(self.board[1])
                && y <= self.board[1] + self.board[3]
        })
    }
    pub fn step(&mut self, mouse: Option<i32>, dt: f32) -> bool {
        let freq = if mouse.is_some() { 46. } else { 32. };
        let fall = (-freq * dt).exp();
        let mut sum = 0.;
        let mut moving = false;
        for (i, (w, v)) in self.weights.iter_mut().enumerate() {
            let center = (self.w as f32 - self.base) / 2.
                + 6.25 * self.k
                + (i as f32 + 0.5) * self.pitch
                + if i >= self.split { 22.5 * self.k } else { 0. };
            let goal = mouse.map_or(0., |x| {
                let d = (((x - self.x) as f32 - center).abs() / (2.4 * self.pitch)).min(1.);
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
        let gain = ((self.w as f32 - self.base - 8. * self.k) / sum.max(1.)).clamp(0., 0.46);
        self.board[2] = self.base + gain * sum;
        self.board[0] = (self.w as f32 - self.board[2]) / 2.;
        let mut x = self.board[0] + 6.25 * self.k;
        self.prefs.divider = None;
        for (i, t) in self.tiles.iter_mut().enumerate() {
            if i == self.split {
                self.prefs.divider = Some(x + 11.25 * self.k);
                x += 22.5 * self.k;
            }
            let weight = self.weights[i].0;
            t.size = self.icon * (1. + weight * gain);
            t.x = x + (self.pitch - self.icon) / 2.;
            t.y = self.board[1] + (self.board[3] - self.icon) * 0.5
                - (t.size - self.icon)
                - 2. * self.k * weight;
            x += self.pitch + t.size - self.icon;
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

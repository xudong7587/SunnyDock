//! The profile and the interactive editor share the same validated material.
//! Two x64 message words contain values only. There are no cross-process
//! pointers or application scans on the slider path.
use super::*;
pub const PREVIEW: u32 = WM_APP + 23;

#[derive(Clone, Copy, Debug, Eq, PartialEq, Hash)]
pub struct Finish {
    pub opacity: u8,
    pub frost: u8,
    pub highlight: u8,
    pub shadow: u8,
    pub refraction: u8,
    pub radius: u8,
}
impl Default for Finish {
    fn default() -> Self {
        Self {
            opacity: 8,
            frost: 0,
            highlight: 33,
            shadow: 12,
            refraction: 10,
            radius: 15,
        }
    }
}
impl Finish {
    fn profile(v: &Value, fallback: Self) -> Self {
        let read = |k: &str, d: u8| v[k].as_i64().unwrap_or(d as i64).clamp(0, 100) as u8;
        Self {
            opacity: read("opacity", fallback.opacity),
            frost: read("frost", fallback.frost),
            highlight: read("highlight", fallback.highlight),
            shadow: read("shadow", fallback.shadow),
            refraction: read("refraction", fallback.refraction),
            radius: read("radius", fallback.radius).clamp(6, 30),
        }
    }
    fn unpack(b: [u8; 8]) -> Option<Self> {
        if b[..5].iter().any(|n| *n > 100) || !(6..=30).contains(&b[5]) {
            return None;
        }
        Some(Self {
            opacity: b[0],
            frost: b[1],
            highlight: b[2],
            shadow: b[3],
            refraction: b[4],
            radius: b[5],
        })
    }
    pub fn film(self, mode: u8) -> f32 {
        self.opacity as f32 * if mode == 1 { 0.0078 } else { 0.0053 }
    }
    pub fn roughness(self, mode: u8) -> f32 {
        self.frost.max(if mode == 1 { 72 } else { 0 }) as f32 * 0.01
    }
}

#[derive(Clone, Copy, Debug, Default, Eq, PartialEq, Hash)]
pub struct Material {
    pub mode: u8,
    pub dock: Finish,
    pub custom: Option<Finish>,
}
impl Material {
    pub fn from_config(c: &Value) -> Self {
        let mode = c["mode"].as_u64().unwrap_or(0).min(2) as u8;
        let dock = Finish::profile(&c["styles"][mode as usize], Finish::default());
        let custom = (c["manualWidgetGlass"] == true && c["widgetGlass"].is_object())
            .then(|| Finish::profile(&c["widgetGlass"], dock));
        Self { mode, dock, custom }
    }
    pub fn button(self) -> Finish {
        self.custom.unwrap_or(self.dock)
    }
}

#[derive(Clone, Copy)]
pub struct Preview {
    pub value: Material,
    saved: bool,
    since: Instant,
}
impl Preview {
    pub fn decode(w: WPARAM, l: LPARAM, now: Instant) -> Option<Self> {
        let d = (w as u64).to_le_bytes();
        let b = (l as u64).to_le_bytes();
        if d[7] != 0x53 || !matches!(b[7], 0x53 | 0x54) || d[6] > 2 || b[6] > 1 {
            return None;
        }
        let dock = Finish::unpack(d)?;
        let widget = Finish::unpack(b)?;
        Some(Self {
            value: Material {
                mode: d[6],
                dock,
                custom: (b[6] == 1).then_some(widget),
            },
            saved: b[7] == 0x54,
            since: now,
        })
    }
    // Scanner snapshots taken before the last save can arrive after it.
    // Only matching committed values acknowledge that save. A lost
    // mouse-up or an interrupted editor must not pin a preview forever.
    pub fn reconcile(slot: &mut Option<Self>, disk: Material, now: Instant) -> Material {
        if let Some(p) = *slot {
            let timeout = if p.saved { 4 } else { 90 };
            if (!p.saved || disk != p.value)
                && now.duration_since(p.since) < Duration::from_secs(timeout)
            {
                return p.value;
            }
            *slot = None;
        }
        disk
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn profile_follows_all_six_controls_without_overlays() {
        let mut c = serde_json::json!({"mode":2,"styles":[{}, {},{"opacity":92,"frost":21,"radius":19,"highlight":46,"refraction":62,"shadow":7}],"widgetGlass":{"opacity":47}});
        let base = Material::from_config(&c);
        assert_eq!(base.button(), base.dock);
        assert_eq!(base.custom, None);
        c["manualWidgetGlass"] = Value::Bool(true);
        assert_eq!(Material::from_config(&c).button().opacity, 47);
        c["widgetGlass"] = Value::Null;
        assert_eq!(Material::from_config(&c), base);
    }
    #[test]
    fn preview_is_atomic_until_the_scanner_catches_up() {
        let now = Instant::now();
        let dock = usize::from_le_bytes([45, 72, 30, 20, 10, 13, 1, 0x53]);
        let widget = isize::from_le_bytes([49, 89, 42, 13, 33, 9, 1, 0x53]);
        assert!(Preview::decode(0, widget, now).is_none());
        assert!(Preview::decode(dock, widget | 128, now).is_none());
        let mut slot = Preview::decode(dock, widget, now);
        let v = slot.unwrap().value;
        assert_eq!(v.dock.frost, 72);
        assert_eq!(v.button().refraction, 33);
        assert_eq!(
            Preview::reconcile(&mut slot, Material::default(), now + Duration::from_secs(5)),
            v
        );
        slot = Preview::decode(dock, widget + (1 << 56), now);
        assert_eq!(Preview::reconcile(&mut slot, Material::default(), now), v);
        assert_eq!(Preview::reconcile(&mut slot, v, now), v);
        assert!(slot.is_none());
        slot = Preview::decode(dock, widget + (1 << 56), now);
        assert_eq!(
            Preview::reconcile(&mut slot, Material::default(), now + Duration::from_secs(5)),
            Material::default()
        );
    }
}

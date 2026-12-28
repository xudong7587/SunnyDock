//! Support the same standalone Win shortcut as the original StartKey.cs.
//! A chord always passes through. The only per-key state is a two-bit
//! modifier mask, never any data about the other keys.
use super::*;
use std::cell::Cell;
use std::sync::atomic::{AtomicBool, Ordering};
pub static ENABLED: AtomicBool = AtomicBool::new(false);

#[derive(Clone, Copy, Default)]
struct Tap {
    held: u8,
    alone: bool,
}
impl Tap {
    fn update(&mut self, bit: u8, up: bool, blocked: bool) -> bool {
        if bit == 0 {
            self.alone = false;
            return false;
        }
        if !up {
            if self.held & bit == 0 {
                self.alone = self.held == 0 && !blocked
            }
            self.held |= bit;
            return false;
        }
        let invoke = self.held == bit && self.alone && !blocked;
        self.held &= !bit;
        self.alone = false;
        invoke
    }
}
thread_local! {
    static TAP:Cell<Tap>=Cell::new(Tap::default());
    static UI:Cell<u32>=const{Cell::new(0)};
}
unsafe extern "system" fn callback(code: i32, msg: WPARAM, data: LPARAM) -> LRESULT {
    if code == HC_ACTION as i32 {
        let input = &*(data as *const KBDLLHOOKSTRUCT);
        let bit = match input.vkCode as u16 {
            VK_LWIN => 1,
            VK_RWIN => 2,
            _ => 0,
        };
        let physical = if input.flags & LLKHF_INJECTED == 0 {
            bit
        } else {
            0
        };
        let blocked = !ENABLED.load(Ordering::Relaxed)
            || physical != 0
                && [VK_SHIFT, VK_CONTROL, VK_MENU]
                    .iter()
                    .any(|&k| GetAsyncKeyState(k as i32) < 0);
        let toggle = TAP.with(|cell| {
            let mut tap = cell.get();
            let toggle = tap.update(physical, input.flags & LLKHF_UP != 0, blocked);
            cell.set(tap);
            toggle
        });
        if toggle {
            // Leave the native shortcut intact if delivery is restricted.
            let mut keys: [INPUT; 3] = zeroed();
            for k in &mut keys {
                k.r#type = INPUT_KEYBOARD;
                k.Anonymous.ki.wVk = 0xe8;
            }
            keys[1].Anonymous.ki.dwFlags = KEYEVENTF_KEYUP;
            keys[2].Anonymous.ki = KEYBDINPUT {
                wVk: input.vkCode as u16,
                wScan: input.scanCode as u16,
                dwFlags: KEYEVENTF_KEYUP | KEYEVENTF_EXTENDEDKEY,
                ..zeroed()
            };
            if SendInput(3, keys.as_ptr(), size_of::<INPUT>() as i32) == 3 {
                PostThreadMessageW(UI.with(Cell::get), WM_APP + 21, 0, 0);
                return 1;
            }
        }
    }
    CallNextHookEx(null_mut(), code, msg, data)
}
pub fn install() {
    let ui = unsafe { GetCurrentThreadId() };
    std::thread::spawn(move || unsafe {
        UI.with(|v| v.set(ui));
        let hook = SetWindowsHookExW(WH_KEYBOARD_LL, Some(callback), GetModuleHandleW(null()), 0);
        if hook.is_null() {
            return;
        }
        let mut m: MSG = zeroed();
        while GetMessageW(&mut m, null_mut(), 0, 0) > 0 {
            DispatchMessageW(&m);
        }
        UnhookWindowsHookEx(hook);
    });
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn chords_do_not_open_start() {
        let mut tap = Tap::default();
        assert!(!tap.update(1, false, false));
        assert!(tap.update(1, true, false));
        assert!(!tap.update(1, false, false));
        assert!(!tap.update(0, false, false));
        assert!(!tap.update(1, true, false));
        assert!(!tap.update(2, false, true));
        assert!(!tap.update(2, true, false));
        assert!(!tap.update(2, false, false));
        assert!(!tap.update(1, false, false));
        assert!(!tap.update(2, true, false));
        assert!(!tap.update(1, true, false));
    }
}

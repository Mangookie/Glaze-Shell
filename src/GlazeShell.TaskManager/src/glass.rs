use raw_window_handle::{HasWindowHandle, RawWindowHandle};
use windows_sys::Win32::{Graphics::Dwm::*, UI::Controls::MARGINS};
pub fn apply(
    frame: &eframe::Frame,
    dark: bool,
    enabled: bool,
    base: eframe::egui::Color32,
    fg: eframe::egui::Color32,
) -> bool {
    let Ok(handle) = frame.window_handle() else {
        return false;
    };
    let RawWindowHandle::Win32(win) = handle.as_raw() else {
        return false;
    };
    let hwnd = win.hwnd.get() as _;
    let set = |key: u32, value: i32| unsafe {
        DwmSetWindowAttribute(hwnd, key, (&value as *const i32).cast(), 4) >= 0
    };
    set(20, dark as i32);
    set(33, 2);
    let bgr = |c: eframe::egui::Color32| i32::from_le_bytes([c.r(), c.g(), c.b(), 0]);
    set(35, bgr(base));
    set(36, bgr(fg));
    set(34, bgr(base));
    let ok = set(38, if enabled { 3 } else { 1 });
    let v = if ok && enabled { -1 } else { 0 };
    let margins = MARGINS {
        cxLeftWidth: v,
        cxRightWidth: v,
        cyTopHeight: v,
        cyBottomHeight: v,
    };
    unsafe { DwmExtendFrameIntoClientArea(hwnd, &margins) >= 0 && ok && enabled }
}

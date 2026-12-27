use eframe::egui::*;
use std::{
    collections::HashMap,
    ptr::null_mut,
    sync::mpsc::{self, Receiver, SyncSender},
};
use windows_sys::Win32::{
    Graphics::Gdi::*,
    UI::{Shell::ExtractIconExW, WindowsAndMessaging::*},
};
pub struct Icons {
    cache: HashMap<String, Option<TextureHandle>>,
    ask: SyncSender<String>,
    ready: Receiver<(String, ColorImage)>,
}
impl Icons {
    pub fn new(ctx: Context) -> Self {
        let (ask, queue) = mpsc::sync_channel::<String>(64);
        let (done, ready) = mpsc::channel();
        std::thread::spawn(move || {
            while let Ok(path) = queue.recv() {
                if let Some(image) = load(&path) {
                    if done.send((path, image)).is_err() {
                        break;
                    }
                    ctx.request_repaint_after(std::time::Duration::from_millis(32));
                }
            }
        });
        Self {
            cache: HashMap::new(),
            ask,
            ready,
        }
    }
    pub fn paint(&mut self, ui: &Ui, path: &str, r: Rect) {
        while let Ok((key, data)) = self.ready.try_recv() {
            if let Some(t) = self.cache.get_mut(&key) {
                *t = Some(ui.ctx().load_texture("app", data, TextureOptions::LINEAR));
            }
        }
        if let Some(Some(t)) = self.cache.get(path) {
            ui.painter().image(
                t.id(),
                r,
                Rect::from_min_max(Pos2::ZERO, pos2(1., 1.)),
                Color32::WHITE,
            );
            return;
        }
        if !path.is_empty()
            && !path.starts_with("\\\\")
            && !self.cache.contains_key(path)
            && self.ask.try_send(path.to_owned()).is_ok()
        {
            if self.cache.len() >= 1024 {
                self.cache.clear();
            }
            self.cache.insert(path.to_owned(), None);
        }
        let s = Stroke::new(1.4_f32, ui.visuals().weak_text_color());
        ui.painter()
            .rect_stroke(r.shrink2(vec2(1., 2.)), 3, s, StrokeKind::Inside);
        ui.painter().hline(r.x_range().shrink(2.), r.top() + 7., s);
    }
}
fn load(path: &str) -> Option<ColorImage> {
    let name: Vec<_> = path.encode_utf16().chain([0]).collect();
    unsafe {
        let mut icon = null_mut();
        ExtractIconExW(name.as_ptr(), 0, &mut icon, null_mut(), 1);
        if icon.is_null() {
            return None;
        }
        let dc = CreateCompatibleDC(null_mut());
        let mut info: BITMAPINFO = std::mem::zeroed();
        info.bmiHeader.biSize = std::mem::size_of::<BITMAPINFOHEADER>() as u32;
        info.bmiHeader.biWidth = 32;
        info.bmiHeader.biHeight = -32;
        info.bmiHeader.biPlanes = 1;
        info.bmiHeader.biBitCount = 32;
        let mut bits = null_mut();
        let bmp = CreateDIBSection(dc, &info, DIB_RGB_COLORS, &mut bits, null_mut(), 0);
        let mut image = None;
        if !dc.is_null() && !bmp.is_null() && !bits.is_null() {
            let old = SelectObject(dc, bmp);
            std::ptr::write_bytes(bits.cast::<u8>(), 0, 4096);
            if DrawIconEx(dc, 0, 0, icon, 32, 32, 0, null_mut(), DI_NORMAL) != 0 {
                GdiFlush();
                let bytes = std::slice::from_raw_parts_mut(bits.cast::<u8>(), 4096);
                for px in bytes.chunks_exact_mut(4) {
                    px.swap(0, 2);
                }
                if bytes.chunks_exact(4).any(|p| p[3] != 0) {
                    image = Some(ColorImage::from_rgba_premultiplied([32, 32], bytes));
                }
            }
            SelectObject(dc, old);
        }
        if !bmp.is_null() {
            DeleteObject(bmp);
        }
        if !dc.is_null() {
            DeleteDC(dc);
        }
        DestroyIcon(icon);
        image
    }
}

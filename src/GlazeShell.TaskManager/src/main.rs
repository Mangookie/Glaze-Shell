#![windows_subsystem = "windows"]
mod archive;
mod aurora;
mod icons;
use aurora::*;
mod details;
mod glass;
mod gpu;
mod growth;
mod locks;
mod manage;
mod monitor;
use eframe::egui::{self as eg, *};
use monitor::*;
use std::{
    collections::VecDeque,
    sync::mpsc::{self, Receiver},
};
include!(concat!(env!("OUT_DIR"), "/palette.rs"));
const TITLE: &str = "Glaze • Диспетчер задач";

fn window_size(settings: &serde_json::Value, available: [f32; 2]) -> ([f32; 2], [f32; 2]) {
    let dimension = |name: &str, default: i64, min: i64, max: i64, limit: f32| {
        let value = settings[name].as_i64().unwrap_or(default).clamp(min, max);
        ((value as f32).min(limit), (min as f32).min(limit))
    };
    let (w, min_w) = dimension("taskManagerWidth", 1150, 940, 2560, available[0]);
    let (h, min_h) = dimension("taskManagerHeight", 740, 620, 1440, available[1]);
    ([w, h], [min_w, min_h])
}

fn launch_bounds() -> ([f32; 2], [f32; 2]) {
    use windows_sys::Win32::{Foundation::RECT, UI::WindowsAndMessaging::*};
    let settings = std::env::var_os("LOCALAPPDATA")
        .and_then(|root| {
            std::fs::read(std::path::PathBuf::from(root).join("GlazeShell/settings.json")).ok()
        })
        .and_then(|bytes| serde_json::from_slice(&bytes).ok())
        .unwrap_or_default();
    let mut available = [2560., 1440.];
    unsafe {
        let mut area = std::mem::zeroed::<RECT>();
        let mut frame = std::mem::zeroed::<RECT>();
        if SystemParametersInfoW(SPI_GETWORKAREA, 0, (&mut area as *mut RECT).cast(), 0) != 0
            && AdjustWindowRectEx(&mut frame, WS_OVERLAPPEDWINDOW, 0, 0) != 0
        {
            let width = area.right - area.left - (frame.right - frame.left);
            let height = area.bottom - area.top - (frame.bottom - frame.top);
            if width > 0 && height > 0 {
                available = [width as f32, height as f32];
            }
        }
    }
    window_size(&settings, available)
}

fn main() -> eframe::Result<()> {
    use windows_sys::Win32::UI::WindowsAndMessaging::*;
    unsafe {
        let title = TITLE.encode_utf16().chain([0]).collect::<Vec<_>>();
        let hwnd = FindWindowW(std::ptr::null(), title.as_ptr());
        if !hwnd.is_null() {
            if IsHungAppWindow(hwnd) != 0 {
                std::process::exit(2);
            }
            if IsIconic(hwnd) != 0 {
                ShowWindow(hwnd, SW_RESTORE);
            }
            SetForegroundWindow(hwnd);
            return Ok(());
        }
    }
    let (tx, rx) = mpsc::sync_channel(1);
    let repaint = std::sync::Arc::new(std::sync::OnceLock::<Context>::new());
    let notify = repaint.clone();
    std::thread::spawn(move || {
        collect(tx, || {
            if let Some(ctx) = notify.get() {
                ctx.request_repaint();
            }
        })
    });
    let icon =
        eframe::icon_data::from_png_bytes(include_bytes!("../../../docs/assets/logo-tile.png"))
            .unwrap();
    let logo =
        ColorImage::from_rgba_unmultiplied([icon.width as usize, icon.height as usize], &icon.rgba);
    let (size, minimum) = launch_bounds();
    let options = eframe::NativeOptions {
        viewport: ViewportBuilder::default()
            .with_icon(icon)
            .with_transparent(true)
            .with_inner_size(size)
            .with_min_inner_size(minimum),
        ..Default::default()
    };
    eframe::run_native(
        TITLE,
        options,
        Box::new(move |cc| {
            let ctx = cc.egui_ctx.clone();
            let mut fonts = FontDefinitions::default();
            let dir =
                std::path::PathBuf::from(std::env::var_os("SystemRoot").unwrap()).join("Fonts");
            for file in ["segoeui.ttf", "SegUIVar.ttf"] {
                if let Ok(data) = std::fs::read(dir.join(file)) {
                    fonts
                        .font_data
                        .insert(file.into(), FontData::from_owned(data).into());
                    fonts
                        .families
                        .get_mut(&FontFamily::Proportional)
                        .unwrap()
                        .insert(0, file.into());
                }
            }
            let mut bold = fonts.families[&FontFamily::Proportional].clone();
            if let Ok(data) = std::fs::read(dir.join("seguisb.ttf")) {
                fonts
                    .font_data
                    .insert("Semibold".into(), FontData::from_owned(data).into());
                bold.insert(0, "Semibold".into());
            }
            fonts
                .families
                .insert(FontFamily::Name("Semibold".into()), bold);
            ctx.set_fonts(fonts);
            let logo = ctx.load_texture(
                "Glaze",
                logo,
                TextureOptions::LINEAR.with_mipmap_mode(Some(TextureFilter::Linear)),
            );
            let icons = icons::Icons::new(ctx.clone());
            let _ = repaint.set(ctx);
            Ok(Box::new(Tasks {
                rx,
                logo,
                icons,
                s: Sample::default(),
                page: 0,
                sort: 2,
                desc: true,
                query: String::new(),
                paused: false,
                selected: None,
                confirm: None,
                status: String::new(),
                history: VecDeque::new(),
                pending: None,
                detail: String::new(),
                order: vec![],
                grouped: false,
                groups: vec![],
                tools: Default::default(),
                glass: None,
            }))
        }),
    )
}
struct Tasks {
    logo: TextureHandle,
    icons: icons::Icons,
    rx: Receiver<Sample>,
    s: Sample,
    page: usize,
    sort: usize,
    desc: bool,
    query: String,
    paused: bool,
    selected: Option<(u32, u64)>,
    confirm: Option<Row>,
    status: String,
    history: VecDeque<[f32; 6]>,
    tools: manage::Tools,
    glass: Option<(Color32, Color32, bool, bool)>,
    pending: Option<Receiver<String>>,
    detail: String,
    order: Vec<usize>,
    grouped: bool,
    groups: Vec<Row>,
}
fn rgb(c: u32) -> Color32 {
    Color32::from_rgb((c >> 16) as u8, (c >> 8) as u8, c as u8)
}
fn theme(ctx: &Context, s: &serde_json::Value) -> Color32 {
    let dark = match s["themeMode"].as_str() {
        Some("dark") => true,
        Some("light") => false,
        _ => ctx.system_theme() != Some(Theme::Light),
    };
    let accent = rgb(s["accentId"].as_str().and_then(palette).unwrap_or(if dark {
        0xb4a4ff
    } else {
        0x6c4dff
    }));
    let token = |key: &str, fallback: Color32| {
        s[key]
            .as_u64()
            .filter(|v| *v <= 0xffffff)
            .map(|v| rgb(v as u32))
            .unwrap_or(fallback)
    };
    let mut v = if dark {
        Visuals::dark()
    } else {
        Visuals::light()
    };
    let base = rgb(if dark { 0x121522 } else { 0xeff2fa });
    let tint = s["baseColorId"]
        .as_str()
        .and_then(palette)
        .map(rgb)
        .unwrap_or(accent);
    v.panel_fill = token("background", mix(base, tint, 0.12));
    let fg = token("primary", rgb(if dark { 0xf6f7ff } else { 0x191d2d }));
    let accent = if (accent.r() as i32 * 3 + accent.g() as i32 * 6 + accent.b() as i32
        - (if dark { 200 } else { 2400 }))
    .abs()
        < 920
    {
        mix(accent, fg, 0.54)
    } else {
        accent
    };
    let accent = token("ink", accent);
    v.hyperlink_color = token("accent", accent);
    v.extreme_bg_color = token("surface", mix(v.panel_fill, fg, 0.05));
    v.window_fill = v.extreme_bg_color;
    v.widgets.noninteractive.fg_stroke.color = token("secondary", mix(fg, v.panel_fill, 0.2));
    v.widgets.inactive.bg_fill = token("elevated", mix(v.panel_fill, fg, 0.1));
    v.widgets.open.bg_fill = v.widgets.inactive.bg_fill;
    v.widgets.hovered.bg_fill = mix(v.widgets.inactive.bg_fill, accent, 0.16);
    v.widgets.active.bg_fill = mix(v.widgets.inactive.bg_fill, accent, 0.28);
    v.widgets.active.weak_bg_fill = v.widgets.active.bg_fill;
    v.selection.stroke = Stroke::new(1.5_f32, accent);
    v.widgets.inactive.weak_bg_fill = v.widgets.inactive.bg_fill;
    for w in [
        &mut v.widgets.inactive,
        &mut v.widgets.hovered,
        &mut v.widgets.active,
        &mut v.widgets.open,
    ] {
        w.corner_radius = CornerRadius::same(12);
    }
    v.widgets.hovered.weak_bg_fill = accent.gamma_multiply(0.24);
    v.widgets.hovered.bg_stroke = Stroke::new(1_f32, accent.gamma_multiply(0.5));
    v.override_text_color = Some(fg);
    v.selection.bg_fill = accent.gamma_multiply(0.16);
    ctx.set_visuals(v);
    ctx.style_mut(|v| {
        v.animation_time = if s["reduceMotion"] == true { 0. } else { 0.12 };
        v.spacing.button_padding = vec2(10., 6.);
        v.text_styles
            .insert(TextStyle::Body, FontId::proportional(14.));
        v.text_styles
            .insert(TextStyle::Button, FontId::proportional(14.));
        v.text_styles
            .insert(TextStyle::Small, FontId::proportional(12.));
    });
    accent
}
fn indices(rows: &[Row], q: &str, key: usize, desc: bool) -> Vec<usize> {
    let q = q.trim().to_lowercase();
    let mut ids: Vec<_> = (0..rows.len())
        .filter(|&i| {
            let r = &rows[i];
            q.is_empty()
                || r.name.to_lowercase().contains(&q)
                || r.pid.to_string().contains(&q)
                || r.path.to_lowercase().contains(&q)
        })
        .collect();
    ids.sort_unstable_by(|&i, &j| {
        let (a, b) = (&rows[i], &rows[j]);
        let cmp = match key {
            0 => a.name.cmp(&b.name),
            1 => a.pid.cmp(&b.pid),
            2 => a.cpu.total_cmp(&b.cpu),
            3 => a.mem.cmp(&b.mem),
            _ => a.io.cmp(&b.io),
        };
        (if desc { cmp.reverse() } else { cmp }).then(a.pid.cmp(&b.pid))
    });
    ids
}
impl Tasks {
    fn reorder(&mut self) {
        if self.grouped {
            let mut groups = std::collections::BTreeMap::new();
            for i in indices(&self.s.rows, &self.query, 1, false) {
                let r = &self.s.rows[i];
                let group = groups.entry(&r.name).or_insert_with(|| Row {
                    name: r.name.clone(),
                    ..Default::default()
                });
                group.pid += 1;
                group.cpu += r.cpu;
                group.mem += r.mem;
                group.io += r.io;
            }
            self.groups = groups.into_values().collect();
            self.order = indices(&self.groups, "", self.sort, self.desc);
        } else {
            self.order = indices(&self.s.rows, &self.query, self.sort, self.desc)
        }
    }
    fn refresh(&mut self, ctx: &Context) {
        self.detail.clear();
        self.pending = Some(details::load(self.page, ctx.clone()))
    }
    fn processes(&mut self, ui: &mut Ui) {
        ui.horizontal(|ui| {
            if ui
                .add(
                    TextEdit::singleline(&mut self.query)
                        .hint_text("Поиск по имени, PID или пути")
                        .margin(vec2(14., 8.))
                        .desired_width(310.),
                )
                .changed()
            {
                self.reorder()
            }
            if ui.checkbox(&mut self.grouped, "По имени").changed() {
                self.selected = None;
                self.reorder();
            }
            ui.with_layout(Layout::right_to_left(Align::Center), |ui| {
                ui.label(
                    RichText::new(format!("Всего  {}", self.order.len()))
                        .font(semibold(13.))
                        .color(ui.visuals().widgets.noninteractive.fg_stroke.color),
                );
            });
        });
        if let Some(r) = self
            .s
            .rows
            .iter()
            .find(|r| Some((r.pid, r.start)) == self.selected)
        {
            ui.horizontal_wrapped(|ui| {
                ui.strong(&r.name);
                ui.label(format!("PID {}   •   Родитель {}", r.pid, r.parent));
                if ui.button("Папка").clicked() && !r.path.is_empty() {
                    let _ = std::process::Command::new("explorer.exe")
                        .arg(format!("/select,{}", r.path))
                        .spawn();
                }
                ui.menu_button("Приоритет", |ui| {
                    for (label, v) in [
                        ("Низкий", 64),
                        ("Ниже обычного", 16384),
                        ("Обычный", 32),
                        ("Выше обычного", 32768),
                        ("Высокий", 128),
                    ] {
                        if ui.button(label).clicked() {
                            self.status = action(r, Some(v))
                                .err()
                                .unwrap_or_else(|| "Приоритет изменён".into());
                            ui.close_menu();
                        }
                    }
                });
                if ui.button("Завершить").clicked() {
                    self.confirm = Some(r.clone());
                }
            });
            ui.add(Label::new(&r.path).truncate()).on_hover_text(&r.cmd);
        }
        ui.add_space(8.);
        let widths = [
            (ui.available_width() - 470.).max(140.),
            65.,
            85.,
            110.,
            135.,
        ];
        ui.horizontal(|ui| {
            for (i, t) in [
                "Имя",
                if self.grouped { "Кол." } else { "PID" },
                "ЦП, %",
                "ОЗУ, МБ",
                "I/O, КБ/с",
            ]
            .iter()
            .enumerate()
            {
                let arrow = if i != self.sort {
                    ""
                } else if self.desc {
                    " ↓"
                } else {
                    " ↑"
                };
                if ui
                    .add_sized(
                        [widths[i], 30.],
                        Button::new(RichText::new(format!("{t}{arrow}")).font(semibold(13.))).fill(
                            if self.sort == i {
                                ui.visuals().selection.bg_fill
                            } else {
                                Color32::TRANSPARENT
                            },
                        ),
                    )
                    .clicked()
                {
                    self.desc = if self.sort == i { !self.desc } else { i >= 2 };
                    self.sort = i;
                    self.reorder();
                }
            }
        });
        let mut drill = None;
        ScrollArea::vertical().show_rows(ui, 36., self.order.len(), |ui, range| {
            for j in range {
                let r = if self.grouped {
                    &self.groups[self.order[j]]
                } else {
                    &self.s.rows[self.order[j]]
                };
                let id = (r.pid, r.start);
                let (rect, res) =
                    ui.allocate_exact_size(vec2(ui.available_width(), 36.), Sense::click());
                let p = ui.painter();
                let active = self.selected == Some(id);
                let fg = ui.visuals().text_color();
                if j > 0 {
                    p.hline(
                        rect.x_range().shrink(10.),
                        rect.top() - 1.,
                        Stroke::new(1_f32, fg.gamma_multiply(0.06)),
                    );
                }
                if active || res.hovered() {
                    p.rect_filled(
                        rect,
                        10,
                        if active {
                            ui.visuals().selection.bg_fill
                        } else {
                            fg.gamma_multiply(if res.hovered() { 0.09 } else { 0.029 })
                        },
                    );
                }
                if active {
                    p.rect_stroke(
                        rect,
                        10,
                        ui.visuals().widgets.hovered.bg_stroke,
                        StrokeKind::Inside,
                    );
                }
                let icon_rect =
                    Rect::from_center_size(rect.left_center() + vec2(20., 0.), vec2(20., 20.));
                if r.pid == std::process::id() && !self.grouped {
                    p.image(
                        self.logo.id(),
                        icon_rect,
                        Rect::from_min_max(Pos2::ZERO, pos2(1., 1.)),
                        Color32::WHITE,
                    );
                } else {
                    self.icons.paint(ui, &r.path, icon_rect);
                }
                let label = Rect::from_min_max(
                    rect.min + vec2(40., 0.),
                    pos2(rect.left() + widths[0] - 4., rect.bottom()),
                );
                p.with_clip_rect(label.intersect(ui.clip_rect())).text(
                    label.left_center(),
                    Align2::LEFT_CENTER,
                    &r.name,
                    if active {
                        semibold(14.)
                    } else {
                        FontId::proportional(14.)
                    },
                    fg,
                );
                let mut x = rect.left() + widths[0];
                for (k, v) in [
                    r.pid.to_string(),
                    format!("{:.1}", r.cpu),
                    format!("{:.1}", r.mem as f64 / 1048576.),
                    format!("{:.1}", r.io as f64 / 1024.),
                ]
                .iter()
                .enumerate()
                {
                    x += ui.spacing().item_spacing.x;
                    p.text(
                        pos2(x + widths[k + 1] / 2., rect.center().y),
                        Align2::CENTER_CENTER,
                        v,
                        FontId::proportional(14.),
                        fg,
                    );
                    x += widths[k + 1];
                }
                if res.on_hover_text(&r.path).clicked() {
                    if self.grouped {
                        drill = Some(r.name.clone())
                    } else {
                        self.selected = Some(id);
                    }
                    self.status.clear();
                }
            }
        });
        if let Some(name) = drill {
            self.grouped = false;
            self.query = name;
            self.reorder();
        }
    }
}

impl Tasks {
    fn dashboard(&mut self, ui: &mut Ui, ctx: &Context, accent: Color32, edge: Color32) {
        ui.horizontal(|ui| {
            let (r, _) = ui.allocate_exact_size(vec2(44., 44.), Sense::hover());
            for k in (1..=12).rev() {
                ui.painter().circle_filled(
                    r.center(),
                    22. + k as f32 * 3.,
                    accent.gamma_multiply(0.007),
                );
            }
            ui.painter().rect_filled(r, 16, accent.gamma_multiply(0.14));
            symbol(ui.painter(), r.center() - vec2(10., 10.), self.page, accent);
            ui.add_space(4.);
            ui.vertical(|ui| {
                ui.label(RichText::new(details::PAGES[self.page]).font(semibold(23.)));
                ui.label(
                    RichText::new(
                        [
                            "Приложения и фоновые процессы",
                            "Загрузка ядер и памяти",
                            "Сетевые адаптеры",
                            "Порты и активные подключения",
                            "Системные и прикладные службы",
                            "Запуск при входе в Windows",
                            "Сеансы Windows",
                            "Устройства и накопители",
                            "Нагрузка за сеанс и архив",
                            "Поиск приложений, использующих файл",
                        ][self.page],
                    )
                    .size(12.)
                    .color(ui.visuals().widgets.noninteractive.fg_stroke.color),
                );
            });
            if (3..=7).contains(&self.page)
                && ui
                    .add_enabled(self.pending.is_none(), Button::new("Обновить"))
                    .clicked()
            {
                self.refresh(ctx)
            }
        });
        ui.add_space(16.);
        let latest = self.history.back().copied().unwrap_or_default();
        let brand = ui.visuals().hyperlink_color;
        let graph_bg = mix(ui.visuals().extreme_bg_color, brand, 0.055);
        let strip = Frame::new()
            .fill(graph_bg)
            .stroke(Stroke::new(1_f32, edge))
            .corner_radius(18)
            .inner_margin(8)
            .show(ui, |ui| {
                ui.columns(6, |cols| {
                    for (i, u) in cols.iter_mut().enumerate() {
                        let color = mix(accent, brand, 0.3);
                        if i > 0 {
                            let r = u.max_rect();
                            u.painter().vline(
                                r.left() - 4.,
                                r.top() + 10. ..=r.top() + 78.,
                                Stroke::new(1_f32, edge),
                            );
                        }
                        Frame::new().inner_margin(8).show(u, |u| {
                            u.set_min_width((u.available_width() - 2.).max(40.));
                            u.label(
                                RichText::new(
                                    [
                                        "Процессор",
                                        "Память",
                                        "Ввод / вывод",
                                        "Приём",
                                        "Отдача",
                                        "Графика",
                                    ][i],
                                )
                                .color(u.visuals().widgets.noninteractive.fg_stroke.color)
                                .size(12.),
                            );
                            let value = if i == 5 && self.s.gpu.is_none() {
                                "—".into()
                            } else {
                                format!(
                                    "{:.1} {}",
                                    latest[i],
                                    if i < 2 || i == 5 { "%" } else { "МБ/с" }
                                )
                            };
                            u.label(RichText::new(value).font(semibold(18.)))
                                .on_hover_text(if i == 5 {
                                    "Самый загруженный движок GPU по данным Windows"
                                } else {
                                    "Последние 60 замеров"
                                });
                            let (rect, _) = u.allocate_exact_size(
                                vec2(u.available_width(), 31.),
                                Sense::hover(),
                            );
                            let max = if i < 2 || i == 5 {
                                100.
                            } else {
                                self.history
                                    .iter()
                                    .rev()
                                    .take(60)
                                    .map(|p| p[i])
                                    .fold(1., f32::max)
                            };
                            if i != 5 || self.s.gpu.is_some() {
                                let points: Vec<Pos2> = self
                                    .history
                                    .iter()
                                    .rev()
                                    .take(60)
                                    .enumerate()
                                    .map(|(k, p)| {
                                        pos2(
                                            rect.right()
                                                - rect.width() * k as f32
                                                    / self
                                                        .history
                                                        .len()
                                                        .clamp(2, 60)
                                                        .saturating_sub(1)
                                                        as f32,
                                            rect.bottom()
                                                - rect.height() * (p[i] / max).clamp(0., 1.),
                                        )
                                    })
                                    .collect();
                                let mut mesh = Mesh::default();
                                for (idx, p) in points.iter().enumerate() {
                                    mesh.colored_vertex(*p, color.gamma_multiply(0.32));
                                    mesh.colored_vertex(
                                        pos2(p.x, rect.bottom()),
                                        color.gamma_multiply(0.015),
                                    );
                                    if idx > 0 {
                                        let n = idx as u32 * 2;
                                        mesh.add_triangle(n - 2, n - 1, n);
                                        mesh.add_triangle(n, n - 1, n + 1);
                                    }
                                }
                                u.painter().add(Shape::mesh(mesh));
                                u.painter()
                                    .add(Shape::line(points, Stroke::new(2_f32, color)));
                            }
                        });
                    }
                });
            });
        glint(ui.painter(), strip.response.rect);
        ui.add_space(16.);
        if !self.status.is_empty() {
            ui.label(&self.status);
        }
        if !self.s.alerts.is_empty() {
            ui.collapsing(
                format!("Устойчивый рост памяти • {}", self.s.alerts.len()),
                |ui| {
                    for a in &self.s.alerts {
                        ui.label(a);
                    }
                },
            );
        }
        Frame::new()
            .corner_radius(18)
            .stroke(Stroke::new(1_f32, edge))
            .fill(ui.visuals().extreme_bg_color)
            .inner_margin(12)
            .show(ui, |ui| {
                ui.set_min_size(ui.available_size());
                self.content(ui, ctx, accent)
            });
    }
    fn content(&mut self, ui: &mut Ui, ctx: &Context, accent: Color32) {
        match self.page {
            0 => self.processes(ui),
            1 => {
                ui.heading(format!(
                    "ОЗУ   {:.1} / {:.1} ГБ",
                    self.s.used as f64 / 1073741824.,
                    self.s.total as f64 / 1073741824.
                ));
                ScrollArea::vertical().show(ui, |ui| {
                    for (i, c) in self.s.cores.iter().enumerate() {
                        ui.add(
                            ProgressBar::new(*c / 100.)
                                .text(format!("ЦП {i}     {c:.1} %"))
                                .fill(accent.gamma_multiply(0.5)),
                        );
                    }
                });
            }
            2 => {
                ScrollArea::vertical().show(ui, |ui| {
                    for (n, r, t) in &self.s.adapters {
                        ui.strong(n);
                        ui.label(format!(
                            "Приём   {:.1} КБ/с       Отдача   {:.1} КБ/с",
                            *r as f64 / 1024.,
                            *t as f64 / 1024.
                        ));
                        ui.separator();
                    }
                });
            }
            8 => {
                if let Some(e) = &self.s.archive_error {
                    ui.label(e);
                }
                ui.horizontal(|ui| {
                    ui.selectable_value(&mut self.tools.archive, false, "Сеанс");
                    let refresh = ui
                        .selectable_value(&mut self.tools.archive, true, "Архив • UTC")
                        .clicked();
                    if self.tools.archive
                        && (ui
                            .add(Slider::new(&mut self.tools.day, 0..=29).text("дней назад"))
                            .changed()
                            || refresh
                            || ui.button("Обновить").clicked())
                    {
                        self.tools.archived = archive::read(self.tools.day);
                    }
                });
                ui.label("ЦП и память в %, скорости в МБ/с");
                if self.tools.archive {
                    ui.monospace("UTC       CPU     RAM       I/O         RX          TX        GPU    Лидер по ЦП");
                    if self.tools.archived.is_empty() {
                        ui.label("Нет замеров за эти сутки");
                    }
                    ScrollArea::both().show_rows(
                        ui,
                        20.,
                        self.tools.archived.len(),
                        |ui, range| {
                            for k in range {
                                ui.monospace(&self.tools.archived[k]);
                            }
                        },
                    );
                } else {
                    ScrollArea::vertical().show_rows(ui,20.,self.history.len(),|ui,range|{for k in range{let p=self.history[self.history.len()-1-k];ui.monospace(format!("-{k:4}    CPU {:5.1}    RAM {:5.1}    I/O {:7.2}    RX {:7.2}    TX {:7.2}",p[0],p[1],p[2],p[3],p[4]));}});
                }
            }
            _ => {
                if self.pending.is_some() {
                    ui.spinner();
                } else if self.tools.ui(ui, self.page, &self.detail) {
                    self.refresh(ctx)
                }
            }
        }
    }
}
impl eframe::App for Tasks {
    fn clear_color(&self, _: &Visuals) -> [f32; 4] {
        [0.; 4]
    }
    fn update(&mut self, ctx: &Context, frame: &mut eframe::Frame) {
        if let Ok(s) = self.rx.try_recv() {
            if self.paused {
                self.s.settings = s.settings;
            } else {
                self.history.push_back([
                    s.cpu,
                    100. * s.used as f32 / s.total.max(1) as f32,
                    s.io as f32 / 1048576.,
                    s.rx as f32 / 1048576.,
                    s.tx as f32 / 1048576.,
                    s.gpu.unwrap_or(0.),
                ]);
                if self.history.len() > 3600 {
                    self.history.pop_front();
                }
                self.s = s;
                self.reorder();
            }
        }
        match self.pending.as_ref().map(|p| p.try_recv()) {
            Some(Ok(data)) => {
                self.detail = data;
                self.pending = None;
            }
            Some(Err(mpsc::TryRecvError::Disconnected)) => {
                self.detail = "Не удалось загрузить данные".into();
                self.pending = None;
            }
            _ => {}
        }
        let accent = theme(ctx, &self.s.settings);
        let visuals = ctx.style().visuals.clone();
        let base = visuals.panel_fill;
        let fg = visuals.text_color();
        let enabled = self.s.settings["transparencyEnabled"] != false;
        if self
            .glass
            .is_none_or(|(b, f, e, _)| b != base || f != fg || e != enabled)
        {
            self.glass = Some((
                base,
                fg,
                enabled,
                glass::apply(frame, visuals.dark_mode, enabled, base, fg),
            ));
        }
        let alpha = if self.glass.unwrap().3 {
            self.s.settings["opacity"]
                .as_u64()
                .map(|a| a.clamp(204, 255) as f32 / 255.)
                .unwrap_or(0.93)
        } else {
            1.
        };
        let edge = visuals
            .widgets
            .noninteractive
            .fg_stroke
            .color
            .gamma_multiply(0.18);
        let panel = Frame::new()
            .fill(base.gamma_multiply(alpha))
            .inner_margin(16)
            .stroke(Stroke::new(1_f32, edge));
        SidePanel::left("nav")
            .frame(
                panel
                    .inner_margin(12)
                    .fill(visuals.extreme_bg_color.gamma_multiply(alpha)),
            )
            .exact_width(208.)
            .resizable(false)
            .show(ctx, |ui| {
                ui.add_space(10.);
                ui.horizontal(|ui| {
                    ui.image((self.logo.id(), vec2(44., 44.)));
                    ui.vertical(|ui| {
                        ui.horizontal(|ui| {
                            ui.spacing_mut().item_spacing.x = 4.;
                            ui.label(RichText::new("Glaze").font(semibold(18.)));
                            ui.label(RichText::new("Shell").size(18.).color(accent));
                        });
                        ui.small("Диспетчер задач");
                    });
                });
                ui.add_space(20.);
                for (i, page) in details::PAGES.iter().enumerate() {
                    if i == 3 || i == 8 {
                        ui.add_space(6.);
                        ui.separator();
                        ui.add_space(6.);
                    }
                    if nav(ui, i, page, self.page == i, accent).clicked() && self.page != i {
                        self.page = i;
                        self.tools.enter(i);
                        self.status.clear();
                        self.pending = None;
                        if (3..=7).contains(&i) {
                            self.refresh(ctx)
                        }
                    }
                }
                ui.add_space((ui.available_height() - 40.).max(4.));
                ui.separator();
                ui.add_space(8.);
                ui.checkbox(&mut self.paused, "Пауза отображения");
            });
        CentralPanel::default().frame(panel).show(ctx, |ui| {
            glint(ui.painter(), ui.max_rect().expand(16.));
            self.dashboard(ui, ctx, accent, edge);
        });
        if let Some(r) = self.confirm.clone() {
            eg::Modal::new(Id::new("stop")).show(ctx, |ui| {
                ui.heading(format!("Завершить {} (PID {})?", r.name, r.pid));
                ui.label("Несохранённые данные могут быть потеряны.");
                ui.horizontal(|ui| {
                    if ui.button("Отмена").clicked() {
                        self.confirm = None;
                    }
                    if ui.button("Завершить процесс").clicked() {
                        self.status = action(&r, None)
                            .err()
                            .unwrap_or_else(|| "Процесс завершён".into());
                        self.confirm = None;
                    }
                });
            });
        }
    }
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn launch_size_respects_preferences_and_work_area() {
        let area = [1920., 1020.];
        assert_eq!(window_size(&serde_json::Value::Null, area).0, [1150., 740.]);
        let pref = serde_json::json!({"taskManagerWidth":1300,"taskManagerHeight":860});
        assert_eq!(window_size(&pref, area).0, [1300., 860.]);
        assert_eq!(
            window_size(&pref, [900., 600.]),
            ([900., 600.], [900., 600.])
        );
        let invalid = serde_json::json!({"taskManagerWidth":-1,"taskManagerHeight":9999});
        assert_eq!(window_size(&invalid, area).0, [940., 1020.]);
    }
    #[test]
    fn owned_process_actions() {
        use std::os::windows::process::CommandExt;
        let mut child = std::process::Command::new(
            std::path::PathBuf::from(std::env::var_os("SystemRoot").unwrap())
                .join("System32/ping.exe"),
        )
        .args(["-n", "8", "127.0.0.1"])
        .creation_flags(0x08000000)
        .spawn()
        .unwrap();
        let mut sys = sysinfo::System::new();
        let pid = sysinfo::Pid::from_u32(child.id());
        sys.refresh_processes(sysinfo::ProcessesToUpdate::Some(&[pid]), true);
        let mut row = Row {
            pid: child.id(),
            start: sys.process(pid).unwrap().start_time(),
            ..Default::default()
        };
        row.start += 1;
        assert!(action(&row, None).is_err());
        assert!(child.try_wait().unwrap().is_none());
        row.start -= 1;
        action(&row, Some(16384)).unwrap();
        action(&row, None).unwrap();
        assert!(!child.wait().unwrap().success());
    }
    #[test]
    fn live_sample() {
        let (tx, rx) = mpsc::sync_channel(1);
        let start = std::time::Instant::now();
        std::thread::spawn(move || collect(tx, || {}));
        let s = rx.recv_timeout(std::time::Duration::from_secs(15)).unwrap();
        let elapsed = start.elapsed();
        assert!(s.total > 0);
        assert!(s.rows.iter().any(|r| r.pid == std::process::id()));
        let timer = std::time::Instant::now();
        for i in 0..100 {
            std::hint::black_box(indices(&s.rows, "", i % 5, true));
        }
        println!(
            "{} processes, first sample {:?}, 100 sorts {:?}",
            s.rows.len(),
            elapsed,
            timer.elapsed()
        );
    }
    #[test]
    fn shared_palette_controls_surfaces_and_accent() {
        let ctx = Context::default();
        for mode in ["light", "dark"] {
            let settings = serde_json::json!({"themeMode":mode,"background":0x123456,"surface":0x234567,"accent":0x345678,"ink":0x456789,"primary":0x56789a,"reduceMotion":true});
            assert_eq!(theme(&ctx, &settings), rgb(0x456789));
            let style = ctx.style();
            assert_eq!(style.visuals.panel_fill, rgb(0x123456));
            assert_eq!(style.visuals.extreme_bg_color, rgb(0x234567));
            assert_eq!(style.visuals.hyperlink_color, rgb(0x345678));
            assert_eq!(style.visuals.text_color(), rgb(0x56789a));
            assert_eq!(style.animation_time, 0.);
        }
    }
    #[test]
    fn filter_sort() {
        let rows = [
            Row {
                pid: 21,
                name: "Тест".into(),
                mem: 2,
                ..Default::default()
            },
            Row {
                pid: 3,
                mem: 10,
                ..Default::default()
            },
        ];
        assert_eq!(indices(&rows, "тест", 0, false), [0]);
        assert_eq!(indices(&rows, "3", 1, false), [1]);
        assert_eq!(indices(&rows, "", 3, true), [1, 0]);
    }
    #[test]
    fn protect() {
        assert!(action(&Row::default(), None).is_err());
        assert!(action(
            &Row {
                pid: std::process::id(),
                start: 1,
                ..Default::default()
            },
            None
        )
        .is_err());
    }
    #[test]
    fn colors() {
        assert_eq!(palette("cobalt"), Some(0x4c6fff));
        assert_eq!(palette("unknown"), None);
    }
}

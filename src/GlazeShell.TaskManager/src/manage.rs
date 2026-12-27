use eframe::egui::*;
use std::path::PathBuf;
use std::sync::mpsc::{channel, Receiver};
use windows_sys::Win32::System::Services::*;
fn service(name: &str, start: bool) -> Result<(), std::io::Error> {
    let n: Vec<_> = name.encode_utf16().chain([0]).collect();
    unsafe {
        let scm = OpenSCManagerW(std::ptr::null(), std::ptr::null(), SC_MANAGER_CONNECT);
        if scm.is_null() {
            return Err(std::io::Error::last_os_error());
        }
        let svc = OpenServiceW(
            scm,
            n.as_ptr(),
            if start { SERVICE_START } else { SERVICE_STOP },
        );
        let result = if svc.is_null() {
            Err(std::io::Error::last_os_error())
        } else {
            let ok = if start {
                StartServiceW(svc, 0, std::ptr::null())
            } else {
                ControlService(svc, SERVICE_CONTROL_STOP, &mut std::mem::zeroed())
            };
            let r = if ok == 0 {
                Err(std::io::Error::last_os_error())
            } else {
                Ok(())
            };
            CloseServiceHandle(svc);
            r
        };
        CloseServiceHandle(scm);
        result
    }
}
fn startup(enabled: bool) -> Option<PathBuf> {
    Some(if enabled {
        PathBuf::from(std::env::var_os("APPDATA")?)
            .join("Microsoft/Windows/Start Menu/Programs/Startup")
    } else {
        PathBuf::from(std::env::var_os("LOCALAPPDATA")?).join("GlazeShell/DisabledStartup")
    })
}
fn links() -> Vec<(String, bool)> {
    let mut list = vec![];
    for active in [true, false] {
        if let Some(dir) = startup(active) {
            for item in std::fs::read_dir(dir).into_iter().flatten().flatten() {
                if item
                    .path()
                    .extension()
                    .is_some_and(|e| e.eq_ignore_ascii_case("lnk"))
                    && item.file_type().is_ok_and(|t| t.is_file())
                {
                    list.push((item.file_name().to_string_lossy().into_owned(), active));
                }
            }
        }
    }
    list
}
fn toggle(name: &str, active: bool) -> std::io::Result<()> {
    let from = startup(active)
        .ok_or(std::io::ErrorKind::NotFound)?
        .join(name);
    let to = startup(!active).ok_or(std::io::ErrorKind::NotFound)?;
    std::fs::create_dir_all(&to)?;
    let target = to.join(name);
    if target.try_exists()? {
        return Err(std::io::ErrorKind::AlreadyExists.into());
    }
    std::fs::rename(from, target)
}
#[derive(Default)]
pub struct Tools {
    pub file: String,
    pub result: String,
    rx: Option<Receiver<String>>,
    pub filter: String,
    pub day: u64,
    pub archived: Vec<String>,
    pub archive: bool,
    links: Vec<(String, bool)>,
    confirm: Option<(String, bool, bool)>,
}
impl Tools {
    pub fn enter(&mut self, page: usize) {
        self.filter.clear();
        self.result.clear();
        if page == 5 {
            self.links = links();
        }
        if page == 8 {
            self.archived = crate::archive::read(self.day)
        }
    }
    pub fn ui(&mut self, ui: &mut Ui, page: usize, data: &str) -> bool {
        let mut refresh = false;
        if let Some(Ok(s)) = self.rx.as_ref().map(|r| r.try_recv()) {
            self.result = s;
            self.rx = None;
            refresh = page == 4;
        }
        if self.rx.is_some() {
            ui.spinner();
        }
        if !self.result.is_empty() {
            ui.label(&self.result);
        }
        if page == 9 {
            ui.label(
                "Какие процессы используют файл? Перетащите файл в окно или введите полный путь.",
            );
            if let Some(p) = ui
                .ctx()
                .input(|i| i.raw.dropped_files.first().and_then(|f| f.path.clone()))
            {
                self.file = p.display().to_string();
            }
            ui.horizontal(|ui| {
                ui.add(TextEdit::singleline(&mut self.file).desired_width(460.));
                if ui
                    .add_enabled(self.rx.is_none(), Button::new("Проверить"))
                    .clicked()
                {
                    let file = self.file.trim().trim_matches('"').to_owned();
                    let (tx, rx) = channel();
                    self.rx = Some(rx);
                    let ctx = ui.ctx().clone();
                    std::thread::spawn(move || {
                        let _ = tx.send(crate::locks::lookup(&file));
                        ctx.request_repaint();
                    });
                }
            });
            return false;
        }
        ui.add(
            TextEdit::singleline(&mut self.filter)
                .hint_text("Фильтр по строкам")
                .desired_width(340.),
        );
        if page == 5 {
            ui.horizontal(|ui| {
                ui.strong("Ярлыки текущего пользователя");
                if ui.button("Все приложения Windows ↗").clicked() {
                    let _ = std::process::Command::new("explorer.exe")
                        .arg("ms-settings:startupapps")
                        .spawn();
                }
            });
            ScrollArea::vertical()
                .id_salt("links")
                .max_height(120.)
                .show(ui, |ui| {
                    for (name, on) in &self.links {
                        ui.horizontal(|ui| {
                            if ui
                                .button(if *on {
                                    "Отключить"
                                } else {
                                    "Включить"
                                })
                                .clicked()
                            {
                                self.confirm = Some((name.clone(), !*on, false));
                            }
                            ui.label(name);
                        });
                    }
                });
        }
        let q = self.filter.to_lowercase();
        let lines: Vec<_> = data
            .lines()
            .filter(|l| q.is_empty() || l.to_lowercase().contains(&q))
            .collect();
        ScrollArea::both()
            .id_salt(page)
            .show_rows(ui, 30., lines.len(), |ui, range| {
                for i in range {
                    let l = lines[i];
                    if page == 4 {
                        if let Some((name, rest)) = l.split_once('\t') {
                            let (status, title) = rest.split_once('\t').unwrap_or((rest, ""));
                            ui.horizontal(|ui| {
                                let start = status == "Stopped";
                                if ui
                                    .add_enabled(
                                        self.rx.is_none() && (start || status == "Running"),
                                        Button::new(if start {
                                            "Запустить"
                                        } else {
                                            "Остановить"
                                        }),
                                    )
                                    .clicked()
                                {
                                    self.confirm = Some((name.into(), start, true));
                                }
                                ui.label(format!("{name}    ·    {status}    ·    {title}"));
                            });
                            continue;
                        }
                    }
                    ui.monospace(l);
                }
            });
        if let Some((name, start, svc)) = self.confirm.clone() {
            Modal::new(Id::new("manage")).show(ui.ctx(), |ui| {
                ui.heading(format!(
                    "{} «{}»?",
                    match (svc, start) {
                        (true, true) => "Запустить службу",
                        (true, false) => "Остановить службу",
                        (false, true) => "Включить автозапуск",
                        _ => "Отключить автозапуск",
                    },
                    name
                ));
                if svc && !start {
                    ui.label("Зависимые функции Windows могут стать недоступны.");
                }
                ui.horizontal(|ui| {
                    if ui.button("Отмена").clicked() {
                        self.confirm = None;
                    }
                    if ui.button("Подтвердить").clicked() {
                        self.confirm = None;
                        if svc {
                            let (tx, rx) = channel();
                            self.rx = Some(rx);
                            let ctx = ui.ctx().clone();
                            std::thread::spawn(move || {
                                let r = service(&name, start);
                                let _ = tx.send(
                                    r.err()
                                        .map(|e| e.to_string())
                                        .unwrap_or_else(|| "Команда принята".into()),
                                );
                                ctx.request_repaint();
                            });
                        } else {
                            self.result = toggle(&name, !start)
                                .err()
                                .map(|e| e.to_string())
                                .unwrap_or_default();
                            self.links = links();
                        }
                    }
                });
            });
        }
        refresh
    }
}

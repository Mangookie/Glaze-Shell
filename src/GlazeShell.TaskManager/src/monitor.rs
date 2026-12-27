use std::{
    sync::mpsc::SyncSender,
    thread,
    time::{Duration, Instant},
};
use sysinfo::{Networks, ProcessesToUpdate, System};
use windows_sys::Win32::{Foundation::*, System::Threading::*};

#[derive(Clone, Default)]
pub struct Row {
    pub pid: u32,
    pub start: u64,
    pub parent: u32,
    pub name: String,
    pub path: String,
    pub cmd: String,
    pub cpu: f32,
    pub mem: u64,
    pub io: u64,
}

#[derive(Default)]
pub struct Sample {
    pub alerts: Vec<String>,
    pub gpu: Option<f32>,
    pub archive_error: Option<String>,
    pub rows: Vec<Row>,
    pub cpu: f32,
    pub used: u64,
    pub total: u64,
    pub rx: u64,
    pub tx: u64,
    pub io: u64,
    pub cores: Vec<f32>,
    pub adapters: Vec<(String, u64, u64)>,
    pub settings: serde_json::Value,
}

pub fn collect(send: SyncSender<Sample>, repaint: impl Fn()) {
    let mut sys = System::new();
    let mut net = Networks::new();
    let mut last = Instant::now();
    let mut first = true;
    let mut gpu = None;
    let mut saved = None::<Instant>;
    let mut growth = crate::growth::Growth::default();
    let mut archive_error = None;
    let path = std::path::PathBuf::from(std::env::var_os("LOCALAPPDATA").unwrap_or_default())
        .join("GlazeShell/settings.json");
    let palette = path.with_file_name("task-palette.json");
    let mut settings = serde_json::Value::Null;
    let mut previous = None;
    loop {
        if !first {
            sys.refresh_cpu_usage();
        }
        sys.refresh_memory();
        sys.refresh_processes_specifics(
            ProcessesToUpdate::All,
            true,
            sysinfo::ProcessRefreshKind::nothing()
                .with_cpu()
                .with_memory()
                .with_disk_usage()
                .with_exe(sysinfo::UpdateKind::OnlyIfNotSet)
                .with_cmd(if first {
                    sysinfo::UpdateKind::Never
                } else {
                    sysinfo::UpdateKind::OnlyIfNotSet
                }),
        );
        net.refresh(true);
        let dt = last.elapsed().as_secs_f64().max(0.001);
        last = Instant::now();
        let rate = |v: u64| if first { 0 } else { (v as f64 / dt) as u64 };
        let current = if palette.is_file() { &palette } else { &path };
        let stamp = std::fs::metadata(current).and_then(|m| m.modified()).ok();
        if previous != stamp || settings.is_null() {
            if let Some(value) = std::fs::read(current)
                .ok()
                .and_then(|b| serde_json::from_slice::<serde_json::Value>(&b).ok())
            {
                settings = value;
                previous = stamp;
            }
        }
        let mut s = Sample {
            cpu: sys.global_cpu_usage(),
            used: sys.used_memory(),
            total: sys.total_memory(),
            cores: sys.cpus().iter().map(|c| c.cpu_usage()).collect(),
            settings: settings.clone(),
            ..Default::default()
        };
        for (name, n) in &net {
            let (rx, tx) = (rate(n.received()), rate(n.transmitted()));
            s.rx += rx;
            s.tx += tx;
            s.adapters.push((name.clone(), rx, tx));
        }
        for (pid, p) in sys.processes() {
            let d = p.disk_usage();
            let io = rate(d.read_bytes + d.written_bytes);
            s.io += io;
            s.rows.push(Row {
                pid: pid.as_u32(),
                parent: p.parent().map(|v| v.as_u32()).unwrap_or(0),
                start: p.start_time(),
                name: p.name().to_string_lossy().into_owned(),
                path: p.exe().map(|v| v.display().to_string()).unwrap_or_default(),
                cmd: p
                    .cmd()
                    .iter()
                    .map(|v| v.to_string_lossy())
                    .collect::<Vec<_>>()
                    .join(" "),
                cpu: p.cpu_usage() / sys.cpus().len().max(1) as f32,
                mem: p.memory(),
                io,
            });
        }
        if !first {
            s.gpu = gpu.as_ref().and_then(crate::gpu::Gpu::sample);
            if saved.is_none_or(|t| t.elapsed().as_secs() >= 60) {
                growth.record(&s.rows);
                archive_error = crate::archive::save(&s).err().map(|e| e.to_string());
                saved = Some(Instant::now());
            }
            s.archive_error = archive_error.clone();
            s.alerts = growth.alerts.clone();
        }
        if send.send(s).is_err() {
            break;
        }
        repaint();
        if first {
            gpu = crate::gpu::Gpu::open();
        }
        thread::sleep(Duration::from_millis(if first { 350 } else { 1000 }));
        first = false;
    }
}

pub fn action(row: &Row, priority: Option<u32>) -> Result<(), String> {
    if row.pid <= 4 || row.pid == std::process::id() || row.start == 0 {
        return Err("Действие недоступно".into());
    }
    unsafe {
        let h = OpenProcess(
            PROCESS_QUERY_LIMITED_INFORMATION
                | if priority.is_some() {
                    PROCESS_SET_INFORMATION
                } else {
                    PROCESS_TERMINATE
                },
            0,
            row.pid,
        );
        if h.is_null() {
            return Err(std::io::Error::last_os_error().to_string());
        }
        let result = (|| {
            let mut times = [std::mem::zeroed::<FILETIME>(); 4];
            let t = times.as_mut_ptr();
            if GetProcessTimes(h, t, t.add(1), t.add(2), t.add(3)) == 0 {
                return Err(std::io::Error::last_os_error().to_string());
            }
            let ticks = ((times[0].dwHighDateTime as u64) << 32) | times[0].dwLowDateTime as u64;
            if ticks / 10_000_000 != row.start + 11644473600 {
                return Err("Процесс уже сменился".into());
            }
            let mut critical = 0;
            if IsProcessCritical(h, &mut critical) == 0 || critical != 0 {
                return Err("Не удалось исключить системный процесс".into());
            }
            let ok = match priority {
                Some(v) => SetPriorityClass(h, v),
                None => TerminateProcess(h, 1),
            };
            if ok == 0 {
                Err(std::io::Error::last_os_error().to_string())
            } else {
                Ok(())
            }
        })();
        CloseHandle(h);
        result
    }
}

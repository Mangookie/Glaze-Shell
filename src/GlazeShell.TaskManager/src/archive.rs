use crate::monitor::Sample;
use std::{
    fs,
    io::Write,
    path::PathBuf,
    time::{SystemTime, UNIX_EPOCH},
};
fn now() -> u64 {
    SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .unwrap_or_default()
        .as_secs()
}
fn dir() -> Option<PathBuf> {
    Some(PathBuf::from(std::env::var_os("LOCALAPPDATA")?).join("GlazeShell/TaskHistory"))
}
pub fn save(s: &Sample) -> std::io::Result<()> {
    let Some(path) = dir() else { return Ok(()) };
    fs::create_dir_all(&path)?;
    let t = now();
    let day = t / 86400;
    for entry in fs::read_dir(&path)?.flatten() {
        let p = entry.path();
        if p.extension().is_some_and(|e| e == "tsv")
            && p.file_stem()
                .and_then(|v| v.to_str())
                .and_then(|v| v.parse::<u64>().ok())
                .is_some_and(|v| v < day.saturating_sub(29))
        {
            fs::remove_file(p)?;
        }
    }
    let top = s
        .rows
        .iter()
        .filter(|r| r.pid > 4)
        .max_by(|a, b| a.cpu.total_cmp(&b.cpu));
    let name = top
        .map(|r| r.name.replace(['\t', '\n', '\r'], " "))
        .unwrap_or_default();
    let mut file = fs::OpenOptions::new()
        .append(true)
        .create(true)
        .open(path.join(format!("{day}.tsv")))?;
    writeln!(
        file,
        "{:02}:{:02}\t{:5.1}\t{:5.1}\t{:7.2}\t{:7.2}\t{:7.2}\t{}\t{}",
        t / 3600 % 24,
        t / 60 % 60,
        s.cpu,
        100. * s.used as f64 / s.total.max(1) as f64,
        s.io as f64 / 1048576.,
        s.rx as f64 / 1048576.,
        s.tx as f64 / 1048576.,
        s.gpu
            .map(|v| format!("{v:.1}"))
            .unwrap_or_else(|| "—".into()),
        name
    )
}
pub fn read(days: u64) -> Vec<String> {
    let Some(p) = dir() else { return vec![] };
    fs::read_to_string(p.join(format!("{}.tsv", now() / 86400 - days.min(29))))
        .unwrap_or_default()
        .lines()
        .rev()
        .take(2000)
        .map(|l| l.replace('\t', "    "))
        .collect()
}

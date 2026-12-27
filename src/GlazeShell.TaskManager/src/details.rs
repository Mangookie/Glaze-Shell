use std::{
    os::windows::process::CommandExt,
    process::Command,
    sync::mpsc::{channel, Receiver},
};
pub const PAGES: [&str; 10] = [
    "Процессы",
    "Нагрузка",
    "Сеть",
    "Соединения",
    "Службы",
    "Автозагрузка",
    "Пользователи",
    "Оборудование",
    "История",
    "Блокировки",
];
pub fn load(page: usize, ctx: eframe::egui::Context) -> Receiver<String> {
    let (tx, rx) = channel();
    std::thread::spawn(move || {
        let query=match page{
 3=>"Get-NetTCPConnection | Sort-Object OwningProcess | Format-Table OwningProcess,State,LocalAddress,LocalPort,RemoteAddress,RemotePort -AutoSize; Get-NetUDPEndpoint | Format-Table OwningProcess,LocalAddress,LocalPort -AutoSize",
 4=>r#"Get-Service | Sort-Object Status,Name | ForEach-Object { "$($_.Name)`t$($_.Status)`t$($_.DisplayName)" }"#,
 5=>"Get-CimInstance Win32_StartupCommand | Format-Table Name,Command,Location,User -AutoSize",
 6=>"quser.exe; Get-Process | Group-Object SessionId | Select-Object @{n='Session';e={$_.Name}},Count,@{n='RAM (MB)';e={[math]::Round(($_.Group | Measure-Object WorkingSet64 -Sum).Sum/1MB)}} | Format-Table -AutoSize",
 7=>"Get-CimInstance Win32_Processor | Format-List Name,NumberOfCores,NumberOfLogicalProcessors,MaxClockSpeed; Get-CimInstance Win32_VideoController | Format-List Name,DriverVersion; Get-PhysicalDisk | Format-Table FriendlyName,MediaType,HealthStatus,Size -AutoSize; Get-PhysicalDisk | Get-StorageReliabilityCounter | Format-Table DeviceId,Temperature,Wear,PowerOnHours -AutoSize",
 _=>return};
        let output=Command::new(std::path::PathBuf::from(std::env::var_os("SystemRoot").unwrap()).join("System32/WindowsPowerShell/v1.0/powershell.exe"))
 .creation_flags(0x08000000).args(["-NoProfile","-NonInteractive","-Command",&format!("[Console]::OutputEncoding=[Text.Encoding]::UTF8; & {{ {query} }} | Out-String -Width 280")]).output();
        let result = match output {
            Ok(o) => format!(
                "{}{}",
                String::from_utf8_lossy(&o.stdout),
                String::from_utf8_lossy(&o.stderr)
            ),
            Err(e) => e.to_string(),
        };
        let _ = tx.send(result);
        ctx.request_repaint();
    });
    rx
}

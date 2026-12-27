use std::ptr::null;
use windows_sys::Win32::{Foundation::ERROR_MORE_DATA, System::RestartManager::*};
pub fn lookup(path: &str) -> String {
    if !std::path::Path::new(path).is_file() {
        return "Укажите существующий файл".into();
    }
    let path: Vec<_> = path.encode_utf16().chain([0]).collect();
    unsafe {
        let mut session = 0;
        let mut key = [0u16; 33];
        let rc = RmStartSession(&mut session, 0, key.as_mut_ptr());
        if rc != 0 {
            return std::io::Error::from_raw_os_error(rc as i32).to_string();
        }
        let mut code = RmRegisterResources(session, 1, &path.as_ptr(), 0, null(), 0, null());
        let mut entries = Vec::<RM_PROCESS_INFO>::new();
        if code == 0 {
            for _ in 0..4 {
                let mut count = entries.len() as u32;
                let (mut needed, mut reasons) = (0, 0);
                code = RmGetList(
                    session,
                    &mut needed,
                    &mut count,
                    if count == 0 {
                        std::ptr::null_mut()
                    } else {
                        entries.as_mut_ptr()
                    },
                    &mut reasons,
                );
                if code == ERROR_MORE_DATA {
                    entries.resize(needed as usize, std::mem::zeroed());
                    continue;
                }
                entries.truncate(count as usize);
                break;
            }
        }
        RmEndSession(session);
        if code != 0 {
            return std::io::Error::from_raw_os_error(code as i32).to_string();
        }
        if entries.is_empty() {
            return "Restart Manager не обнаружил приложений, использующих файл".into();
        }
        entries
            .iter()
            .map(|e| {
                format!(
                    "PID {:6}    {}",
                    e.Process.dwProcessId,
                    String::from_utf16_lossy(
                        e.strAppName.split(|v| *v == 0).next().unwrap_or_default()
                    )
                )
            })
            .collect::<Vec<_>>()
            .join("\n")
    }
}

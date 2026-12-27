use std::collections::BTreeMap;
use windows_sys::Win32::System::Performance::*;

pub struct Gpu {
    query: isize,
    counter: isize,
}
impl Drop for Gpu {
    fn drop(&mut self) {
        unsafe {
            PdhCloseQuery(self.query);
        }
    }
}
impl Gpu {
    pub fn open() -> Option<Self> {
        unsafe {
            let mut g = Self {
                query: 0,
                counter: 0,
            };
            if PdhOpenQueryW(std::ptr::null(), 0, &mut g.query) != 0 {
                return None;
            }
            let path = windows_sys::core::w!(r"\GPU Engine(*)\Utilization Percentage");
            if PdhAddEnglishCounterW(g.query, path, 0, &mut g.counter) != 0 {
                return None;
            }
            PdhCollectQueryData(g.query);
            Some(g)
        }
    }
    pub fn sample(&self) -> Option<f32> {
        unsafe {
            if PdhCollectQueryData(self.query) != 0 {
                return None;
            }
            let (mut bytes, mut count) = (0, 0);
            if PdhGetFormattedCounterArrayW(
                self.counter,
                PDH_FMT_DOUBLE,
                &mut bytes,
                &mut count,
                std::ptr::null_mut(),
            ) != PDH_MORE_DATA
                || bytes > 32 * 1024 * 1024
            {
                return None;
            }
            let mut data = vec![0u64; (bytes as usize).div_ceil(8)];
            let ptr = data.as_mut_ptr().cast::<PDH_FMT_COUNTERVALUE_ITEM_W>();
            if PdhGetFormattedCounterArrayW(
                self.counter,
                PDH_FMT_DOUBLE,
                &mut bytes,
                &mut count,
                ptr,
            ) != 0
            {
                return None;
            }
            let mut sums = BTreeMap::<String, f64>::new();
            for item in std::slice::from_raw_parts(ptr, count as usize) {
                if item.FmtValue.CStatus > 1 || item.szName.is_null() {
                    continue;
                }
                let mut len = 0;
                while *item.szName.add(len) != 0 {
                    len += 1
                }
                let name = String::from_utf16_lossy(std::slice::from_raw_parts(item.szName, len));
                let Some((_, engine)) = name.split_once("_luid_") else {
                    continue;
                };
                *sums.entry(engine.to_owned()).or_default() += item.FmtValue.Anonymous.doubleValue;
            }
            sums.into_values()
                .reduce(f64::max)
                .map(|v| v.clamp(0., 100.) as f32)
        }
    }
}

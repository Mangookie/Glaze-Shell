use crate::monitor::Row;
use std::collections::{HashMap, VecDeque};
#[derive(Default)]
pub struct Growth {
    samples: HashMap<(u32, u64), VecDeque<u64>>,
    pub alerts: Vec<String>,
}
impl Growth {
    pub fn record(&mut self, rows: &[Row]) {
        self.alerts.clear();
        let mut next = HashMap::with_capacity(rows.len());
        for r in rows {
            if r.pid <= 4 || r.start == 0 {
                continue;
            }
            let id = (r.pid, r.start);
            let mut values = self.samples.remove(&id).unwrap_or_default();
            values.push_back(r.mem);
            if values.len() > 6 {
                values.pop_front();
            }
            let delta = r.mem.saturating_sub(values[0]);
            if values.len() == 6
                && delta >= 128 * 1024 * 1024
                && values.iter().zip(values.iter().skip(1)).all(|(a, b)| b > a)
            {
                self.alerts.push(format!(
                    "{}    PID {}    +{} МБ за 5 интервалов",
                    r.name,
                    r.pid,
                    delta / 1048576
                ));
            }
            next.insert(id, values);
        }
        self.samples = next;
    }
}
#[test]
fn growth_resets_after_restart() {
    let mut g = Growth::default();
    for i in 0..6 {
        g.record(&[Row {
            pid: 42,
            start: 1,
            mem: i * 32 * 1048576,
            ..Default::default()
        }]);
    }
    assert_eq!(g.alerts.len(), 1);
    g.record(&[Row {
        pid: 42,
        start: 2,
        mem: 512 * 1048576,
        ..Default::default()
    }]);
    assert!(g.alerts.is_empty());
}

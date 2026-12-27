fn main() {
    let file = "../GlazeShell.Core/Models/AccentPalette.cs";
    println!("cargo:rerun-if-changed={file}");
    let mut out = String::from("pub fn palette(id:&str)->Option<u32>{Some(match id {");
    for l in std::fs::read_to_string(file)
        .unwrap()
        .lines()
        .filter(|l| l.trim().starts_with("new(\""))
    {
        let tokens: Vec<_> = l.split('"').collect();
        if let [_, id, _, _, _, hex, ..] = tokens.as_slice() {
            let color = u32::from_str_radix(hex.trim_start_matches('#'), 16).unwrap();
            out.push_str(&format!("{id:?}=>{color},"));
        }
    }
    out.push_str("_=>return None})}");
    std::fs::write(
        std::path::PathBuf::from(std::env::var_os("OUT_DIR").unwrap()).join("palette.rs"),
        out,
    )
    .unwrap();
}

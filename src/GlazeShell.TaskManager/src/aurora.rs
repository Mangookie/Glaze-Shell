use eframe::egui::*;
pub fn mix(a: Color32, b: Color32, t: f32) -> Color32 {
    let f = |x: u8, y: u8| (x as f32 * (1. - t) + y as f32 * t).round() as u8;
    Color32::from_rgb(f(a.r(), b.r()), f(a.g(), b.g()), f(a.b(), b.b()))
}
pub fn semibold(size: f32) -> FontId {
    FontId::new(size, FontFamily::Name("Semibold".into()))
}
pub fn glint(p: &Painter, r: Rect) {
    for i in 0..48 {
        let x = i as f32 / 48.;
        p.hline(
            r.left() + r.width() * x..=r.left() + r.width() * (x + 1. / 48.),
            r.top() + 1.,
            Stroke::new(
                1_f32,
                Color32::from_white_alpha((110. * (x * std::f32::consts::PI).sin().powi(2)) as u8),
            ),
        );
    }
}
pub fn nav(ui: &mut Ui, i: usize, label: &str, active: bool, accent: Color32) -> Response {
    let (r, res) = ui.allocate_exact_size(vec2(ui.available_width(), 38.), Sense::click());
    let p = ui.painter();
    let fg = ui.visuals().text_color();
    if active || res.hovered() || res.has_focus() {
        p.rect_filled(
            r,
            12,
            accent.gamma_multiply(if active { 0.16 } else { 0.08 }),
        );
        if active || res.has_focus() {
            p.rect_stroke(
                r,
                12,
                Stroke::new(1_f32, accent.gamma_multiply(0.52)),
                StrokeKind::Inside,
            );
            glint(p, r);
        }
    }
    if active {
        p.rect_filled(
            Rect::from_center_size(r.left_center() + vec2(2., 0.), vec2(3., 16.)),
            2,
            accent,
        );
    }
    let o = r.left_center() + vec2(12., -10.);
    symbol(
        p,
        o,
        i,
        if active {
            accent
        } else {
            fg.gamma_multiply(0.84)
        },
    );
    p.text(
        r.left_center() + vec2(44., 0.),
        Align2::LEFT_CENTER,
        label,
        if active {
            semibold(14.)
        } else {
            FontId::proportional(14.)
        },
        fg,
    );
    res.on_hover_cursor(CursorIcon::PointingHand)
}
pub fn symbol(p: &Painter, o: Pos2, i: usize, c: Color32) {
    let s = Stroke::new(1.65_f32, c);
    let xy = |x: f32, y: f32| o + vec2(x, y);
    let line = |pts: &[(f32, f32)]| {
        p.add(Shape::line(
            pts.iter().map(|(x, y)| xy(*x, *y)).collect(),
            s,
        ));
    };
    let circle = |x, y, r| {
        p.circle_stroke(xy(x, y), r, s);
    };
    let rect = |x, y, w, h| {
        p.rect_stroke(
            Rect::from_min_size(xy(x, y), vec2(w, h)),
            2.5,
            s,
            StrokeKind::Inside,
        );
    };
    match i {
        0 => {
            rect(1., 2., 18., 16.);
            line(&[(5., 13.), (5., 10.)]);
            line(&[(10., 13.), (10., 6.)]);
            line(&[(15., 13.), (15., 9.)]);
        }
        1 => line(&[
            (1., 11.),
            (5., 11.),
            (8., 3.),
            (12., 17.),
            (15., 9.),
            (19., 9.),
        ]),
        2 => {
            circle(10., 10., 8.);
            line(&[(2., 10.), (18., 10.)]);
            line(&[
                (10., 2.),
                (7., 6.),
                (7., 14.),
                (10., 18.),
                (13., 14.),
                (13., 6.),
                (10., 2.),
            ]);
        }
        3 => {
            circle(10., 4., 2.5);
            circle(4., 16., 2.5);
            circle(16., 16., 2.5);
            line(&[(10., 7.), (10., 10.)]);
            line(&[(4., 13.), (4., 10.), (16., 10.), (16., 13.)]);
        }
        4 => {
            for (y, x) in [(6., 7.), (14., 13.)] {
                circle(x, y, 2.6);
                line(&[(2., y), (x - 3., y)]);
                line(&[(x + 3., y), (18., y)]);
            }
        }
        5 => {
            line(&[(10., 2.), (10., 10.)]);
            p.add(Shape::line(
                (0..=24)
                    .map(|k| {
                        let a = k as f32 * 0.2 - 0.83;
                        xy(10. + 7.5 * a.cos(), 10.5 + 7.5 * a.sin())
                    })
                    .collect(),
                s,
            ));
        }
        6 => {
            circle(10., 6., 3.7);
            line(&[
                (3., 17.),
                (4., 14.),
                (7., 12.),
                (13., 12.),
                (16., 14.),
                (17., 17.),
            ]);
        }
        7 => {
            rect(4., 4., 12., 12.);
            rect(8., 8., 4., 4.);
            for k in [7., 13.] {
                for (a, b) in [(1., 4.), (16., 19.)] {
                    line(&[(k, a), (k, b)]);
                    line(&[(a, k), (b, k)]);
                }
            }
        }
        8 => {
            circle(10., 10., 8.);
            line(&[(10., 5.), (10., 10.), (14., 12.)]);
        }
        _ => {
            rect(3., 8., 14., 11.);
            line(&[
                (6., 8.),
                (6., 5.),
                (8., 2.),
                (12., 2.),
                (14., 5.),
                (14., 8.),
            ]);
            line(&[(10., 12.), (10., 15.)]);
        }
    }
}

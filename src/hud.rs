//! In-game UI: menu screen, driving HUD and toast messages.

use crate::bus::{BusRoot, BusState};
use crate::pack::{LoadedPack, PackResource};
use crate::road::STOP_COUNT;
use bevy::prelude::*;
use bevy::text::JustifyText;

/// A transient message (top center).
#[derive(Event)]
pub struct Toast(pub String);

#[derive(Component)]
pub struct MenuRoot;

#[derive(Component)]
pub struct HudRoot;

#[derive(Component)]
pub struct SpeedText;

#[derive(Component)]
pub struct MoneyText;

#[derive(Component)]
pub struct StopText;

#[derive(Component)]
pub struct ToastText;

#[derive(Component)]
pub struct PackStatusText;

#[derive(Resource, Default, Clone)]
pub struct ToastQueue {
    pub items: Vec<(String, f32)>, // (text, remaining seconds)
}

pub fn spawn_menu_ui(mut commands: Commands, font: Res<crate::UiFont>) {
    commands
        .spawn((
            MenuRoot,
            NodeBundle {
                style: Style {
                    width: Val::Percent(100.0),
                    height: Val::Percent(100.0),
                    flex_direction: FlexDirection::Column,
                    align_items: AlignItems::Center,
                    justify_content: JustifyContent::Center,
                    ..default()
                },
                background_color: Color::srgba(0.02, 0.05, 0.12, 0.45).into(),
                ..default()
            },
        ))
        .with_children(|c| {
            c.spawn(TextBundle::from_section(
                "BUS SIMULATOR",
                TextStyle {
                    font: font.0.clone(),
                    font_size: 64.0,
                    color: Color::srgb(1.0, 0.85, 0.2),
                    ..default()
                },
            ));
            c.spawn(TextBundle::from_section(
                "INDONESIAN ROADS",
                TextStyle {
                    font: font.0.clone(),
                    font_size: 28.0,
                    color: Color::srgb(0.7, 0.85, 1.0),
                    ..default()
                },
            ));
            c.spawn(NodeBundle {
                style: Style { height: Val::Px(36.0), ..default() },
                ..default()
            });
            c.spawn((
                PackStatusText,
                TextBundle::from_section(
                    "checking asset pack…",
                    TextStyle {
                    font: font.0.clone(),
                        font_size: 22.0,
                        color: Color::srgb(0.8, 0.95, 0.8),
                        ..default()
                    },
                ),
            ));
            c.spawn(NodeBundle {
                style: Style { height: Val::Px(28.0), ..default() },
                ..default()
            });
            c.spawn(TextBundle::from_sections(vec![
                TextSection::new("PRESS ", default()),
                TextSection::new(
                    "ENTER",
                    TextStyle {
                    font: font.0.clone(),
                        color: Color::srgb(1.0, 0.85, 0.2),
                        ..default()
                    },
                ),
                TextSection::new(" TO DRIVE", default()),
            ]));
            c.spawn(NodeBundle {
                style: Style { height: Val::Px(30.0), ..default() },
                ..default()
            });
            c.spawn(TextBundle::from_section(
                "W/S/A/D or arrows — drive  |  SPACE handbrake  |  H horn",
                TextStyle {
                    font: font.0.clone(),
                    font_size: 18.0,
                    color: Color::srgb(0.85, 0.9, 0.95),
                    ..default()
                },
            ));
            c.spawn(TextBundle::from_section(
                "C camera  |  R back to road  |  M mute  |  ESC menu",
                TextStyle {
                    font: font.0.clone(),
                    font_size: 18.0,
                    color: Color::srgb(0.85, 0.9, 0.95),
                    ..default()
                },
            ));
            c.spawn(NodeBundle {
                style: Style { height: Val::Px(40.0), ..default() },
                ..default()
            });
            c.spawn(TextBundle::from_section(
                "Upload your .bspk asset pack (from your own Bussid XAPK) to drive the real buses.\nFan-made original remake — no copyrighted assets are shipped.",
                TextStyle {
                    font: font.0.clone(),
                    font_size: 15.0,
                    color: Color::srgb(0.6, 0.7, 0.8),
                    ..default()
                },
            ));
        });
}

pub fn despawn_ui<T: Component>(mut commands: Commands, q: Query<Entity, With<T>>) {
    for e in &q {
        commands.entity(e).despawn_recursive();
    }
}

pub fn spawn_hud(mut commands: Commands, font: Res<crate::UiFont>) {
    commands
        .spawn((
            HudRoot,
            NodeBundle {
                style: Style {
                    width: Val::Percent(100.0),
                    height: Val::Percent(100.0),
                    ..default()
                },
                ..default()
            },
        ))
        .with_children(|c| {
            // top-left: speed + fuel
            c.spawn((
                SpeedText,
                TextBundle {
                    style: Style {
                        position_type: PositionType::Absolute,
                        left: Val::Px(18.0),
                        top: Val::Px(14.0),
                        ..default()
                    },
                    text: Text::from_sections(vec![
                        TextSection::new("0", TextStyle {
                    font: font.0.clone(),
                            font_size: 46.0,
                            color: Color::srgb(1.0, 1.0, 1.0),
                            ..default()
                        }),
                        TextSection::new(" km/h   BBM ", TextStyle {
                    font: font.0.clone(),
                            font_size: 20.0,
                            color: Color::srgb(0.8, 0.9, 1.0),
                            ..default()
                        }),
                        TextSection::new("100%", TextStyle {
                    font: font.0.clone(),
                            font_size: 26.0,
                            color: Color::srgb(0.4, 0.95, 0.5),
                            ..default()
                        }),
                    ]),
                    ..default()
                },
            ));
            // top-right: money + passengers
            c.spawn((
                MoneyText,
                TextBundle {
                    style: Style {
                        position_type: PositionType::Absolute,
                        right: Val::Px(18.0),
                        top: Val::Px(14.0),
                        ..default()
                    },
                    text: Text::from_sections(vec![
                        TextSection::new("Rp 0", TextStyle {
                    font: font.0.clone(),
                            font_size: 32.0,
                            color: Color::srgb(1.0, 0.9, 0.3),
                            ..default()
                        }),
                        TextSection::new("\n0 penumpang", TextStyle {
                    font: font.0.clone(),
                            font_size: 18.0,
                            color: Color::srgb(0.85, 0.9, 1.0),
                            ..default()
                        }),
                    ]),
                    ..default()
                },
            ));
            // bottom-center: next stop
            c.spawn((
                StopText,
                TextBundle {
                    style: Style {
                        position_type: PositionType::Absolute,
                        left: Val::Px(0.0),
                        right: Val::Px(0.0),
                        bottom: Val::Px(18.0),
                        margin: UiRect::horizontal(Val::Auto),
                        ..default()
                    },
                    text: Text::from_section(
                        "",
                        TextStyle {
                    font: font.0.clone(),
                            font_size: 24.0,
                            color: Color::srgb(0.9, 0.95, 1.0),
                            ..default()
                        },
                    ),
                                        ..default()
                },
            ));
            // toasts
            c.spawn((
                ToastText,
                TextBundle {
                    style: Style {
                        position_type: PositionType::Absolute,
                        left: Val::Px(0.0),
                        right: Val::Px(0.0),
                        top: Val::Px(76.0),
                        margin: UiRect::horizontal(Val::Auto),
                        ..default()
                    },
                    text: Text::from_section(
                        "",
                        TextStyle {
                    font: font.0.clone(),
                            font_size: 26.0,
                            color: Color::srgb(1.0, 0.95, 0.6),
                            ..default()
                        },
                    ),
                                        ..default()
                },
            ));
        });
}

pub fn update_menu_status(
    pack: Res<PackResource>,
    mut q: Query<&mut Text, With<PackStatusText>>,
) {
    let Ok(mut text) = q.get_single_mut() else { return };
    let line = match pack.0.as_ref() {
        Some(p) => format!(
            "ASSET PACK LOADED: {} — bus: {}",
            p.manifest.name.to_uppercase(),
            p.bus_name().to_uppercase()
        ),
        None => "no asset pack — driving the default bus (upload a .bspk to use your own)".to_string(),
    };
    text.sections[0].value = line;
}

pub fn update_hud(
    time: Res<Time>,
    pack: Res<PackResource>,
    state: Res<BusState>,
    bus_q: Query<&Transform, With<BusRoot>>,
    mut q_speed: Query<&mut Text, With<SpeedText>>,
    mut q_money: Query<&mut Text, (With<MoneyText>, Without<SpeedText>)>,
    mut q_stop: Query<&mut Text, (With<StopText>, Without<SpeedText>, Without<MoneyText>)>,
    mut toasts: EventReader<Toast>,
    mut toast_q: Query<
        &mut Text,
        (
            With<ToastText>,
            Without<SpeedText>,
            Without<MoneyText>,
            Without<StopText>,
        ),
    >,
    mut queue: ResMut<ToastQueue>,
) {
    if let Ok(mut t) = q_speed.get_single_mut() {
        t.sections[0].value = format!("{}", (state.speed * 3.6).abs().round() as i32);
        t.sections[2].value = format!("{}%", state.fuel.round() as i32);
        t.sections[2].style.color = if state.fuel < 25.0 {
            Color::srgb(1.0, 0.35, 0.25)
        } else {
            Color::srgb(0.4, 0.95, 0.5)
        };
    }
    if let Ok(mut t) = q_money.get_single_mut() {
        t.sections[0].value = format!("Rp {}", fmt_rp(state.money));
        t.sections[1].value = format!("\n{} penumpang", state.passengers);
    }
    let bus_z = bus_q.get_single().map(|t| t.translation.z).unwrap_or(0.0);
    if let Ok(mut t) = q_stop.get_single_mut() {
        let stop_z = 125.0 + state.next_stop as f32 * crate::road::STOP_SPACING;
        let dist = stop_z - bus_z;
        let name = pack.0
            .as_ref()
            .map(|p| p.stop_name(state.next_stop))
            .unwrap_or_else(|| format!("Halte {}", state.next_stop + 1));
        if state.dwell > 0.0 {
            t.sections[0].value = "Menunggu penumpang naik…".into();
        } else if dist >= 0.0 {
            t.sections[0].value = format!("Next: {} — {} m", name, dist.round() as i32);
        } else {
            t.sections[0].value = format!("Melewati {} — halte berikutnya {} m", name, (-dist).round() as i32);
        }
    }

    for t in toasts.read() {
        queue.items.push((t.0.clone(), 3.0));
    }
    let dt = time.delta_seconds();
    queue.items.retain_mut(|(_, life)| {
        *life -= dt;
        *life > 0.0
    });
    if let Ok(mut t) = toast_q.get_single_mut() {
        let text = queue
            .items
            .iter()
            .map(|(m, _)| m.as_str())
            .collect::<Vec<_>>()
            .join("\n");
        t.sections[0].value = text;
    }
}

pub fn fmt_rp(v: i64) -> String {
    let mut s = String::new();
    let digits = v.to_string();
    for (i, ch) in digits.chars().enumerate() {
        if i > 0 && (digits.len() - i) % 3 == 0 {
            s.push('.');
        }
        s.push(ch);
    }
    s
}

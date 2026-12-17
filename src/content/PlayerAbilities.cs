using Godot;
using static Slotforge.Rarity;
using static Slotforge.TriggerSpec;

namespace Slotforge;

/// <summary>
/// Every ability the slot machine can deal the player. Each line is: id, name, school, rarity, trigger, cooldown,
/// energy cost, description, script. The trigger decides how Forge activates it.
/// </summary>
public static class PlayerAbilities
{
	private const Element Ph = Element.Physical;
	private const Element Fi = Element.Fire;
	private const Element Co = Element.Cold;
	private const Element Li = Element.Lightning;
	private const Element Po = Element.Poison;
	private const Element Ra = Element.Radiant;
	private const Element Sh = Element.Shadow;
	private const Element Ar = Element.Arcane;

	private static AbilityDef A(
		string id, string name, Element school, Rarity rarity, TriggerSpec trigger, float cd, int cost, string desc,
		System.Action<Ctx>? cast = null, string pool = "player")
		=> AbilityLibrary.Add(id, name, school, rarity, trigger, cd, cost, desc, cast, pool);

	private static Actor? CursorTarget(Ctx c) => c.Nearest(3.5f, from: c.AimPoint) ?? c.Nearest(9f);

	public static void Define()
	{
		Innate();
		Fire();
		Cold();
		Lightning();
		Poison();
		Martial();
		Radiant();
		Shadow();
		Arcane();
		Passives();
	}

	private static void Innate()
	{
		A("slash", "Slash", Ph, Common, Press, 0.42f, 0, "A sweeping melee strike: 14 Physical.",
			c => c.Cone(2.0f, 55f, Ph, 14f), "innate").Martial().G("sword");

		A("dash", "Dash", Ph, Common, Press, 2.5f, 0, "Dash a short way, untouchable for a moment. Builds Momentum.",
			c =>
			{
				Vector2 dir = c.Caster is Player p && p.MoveDir.LengthSquared() > 0.01f ? p.MoveDir : c.Aim;
				c.Caster.StartDash(dir, 3.6f, 0.3f);
				c.Self("momentum");
			}, "innate").Martial().Tag("mobility").G("boot").NoCc();
	}

	private static void Fire()
	{
		A("firebolt", "Firebolt", Fi, Common, Auto, 1.1f, 0, "Hurls a bolt at the nearest enemy: 12 Fire and 1 Burning.",
			c => c.Bolt(Fi, 12f, onHit: t => c.Status(t, "burning"))).Rng(7f);

		A("fireball", "Fireball", Fi, Uncommon, Press, 5f, 25, "Explodes on impact: 30 Fire and 2 Burning in an area. Ignites oil and gas.",
			c => c.Bolt(Fi, 0f, speed: 9.5f, size: 9f, life: 1.1f,
				onEnd: p =>
				{
					c.W.Fx.Burst(p, 1.6f * c.Area, El.Col(Fi));
					c.W.Shake(3f);
					c.Nova(p, 1.6f, Fi, 30f, t => c.Status(t, "burning", 2));
				}));

		A("flamewave", "Flame Wave", Fi, Rare, Press, 7f, 30, "A cone of flame: 22 Fire and 2 Burning. Sets the ground alight.",
			c =>
			{
				c.Cone(3.6f, 35f, Fi, 22f, t => c.Status(t, "burning", 2));
				c.W.Surfaces.Touch(c.Pos + (c.Aim * 1.8f), 1.9f, Fi, c.Caster);
				c.Surface(c.Pos + (c.Aim * 2.3f), 1.0f, SurfaceType.Fire, 3f);
			});

		A("oil_flask", "Oil Flask", Fi, Common, Press, 6f, 15, "Coats an area, and everyone in it, with oil. One spark makes a Conflagration.",
			c => c.Bolt(Ph, 0f, speed: 10f, size: 6f, life: 0.9f,
				onEnd: p =>
				{
					c.Surface(p, 1.9f, SurfaceType.Oil, 10f);
					c.Nova(p, 1.9f, Ph, 0f, t => c.Status(t, "oiled"), touch: false);
				})).G("flask");

		A("tar_sprayer", "Tar Sprayer", Fi, Uncommon, Auto, 7f, 0, "Now and then, sprays oil under the nearest enemy.",
			c =>
			{
				if (c.Nearest(6f) is { } t)
				{
					c.Surface(t.WPos, 1.2f, SurfaceType.Oil, 9f);
					c.Status(t, "oiled");
				}
			}).Rng(6f).G("flask");

		A("fire_dancer", "Fire Dancer", Fi, Uncommon, While("burning"), 0f, 0, "While you are Burning: you are Hasted and trail fire behind you.")
			.Sustain(0.5f, c => c.Self("hasted"), c =>
			{
				c.Self("hasted");
				c.Surface(c.Pos - (c.Caster.Facing * 1.0f), 0.6f, SurfaceType.Fire, 2.5f);
			});

		A("backdraft", "Backdraft", Fi, Rare, Nearby("status.burning"), 2.5f, 0, "When a nearby enemy is Burning, it erupts: 10 Fire around it, and the fire spreads.",
			c =>
			{
				if (c.Live is { } t)
				{
					c.Nova(t.WPos, 1.3f, Fi, 10f, e =>
					{
						if (e != t)
						{
							c.Status(e, "burning");
						}
					});
				}
			}).Rng(6f);

		A("heat_sink", "Heat Sink", Fi, Common, On("event.status.applied.burning"), 0.5f, 0, "Whenever you apply Burning, gain Heat (+6 Fire Power per stack).",
			c => c.Self("heat"));

		A("meltdown", "Meltdown", Fi, Epic, Press, 12f, 40, "Spend all Heat in a blast around you: 15 Fire plus 8 per Heat, and 3 Burning.",
			c =>
			{
				int heat = c.Caster.Stacks("heat");
				Combat.RemoveStatus(c.Caster, "heat");
				c.W.Shake(6f);
				c.W.Fx.Burst(c.Pos, 2.6f * c.Area, El.Col(Fi));
				c.Nova(c.Pos, 2.6f, Fi, 15f + (8f * heat), t => c.Status(t, "burning", 3));
			});

		A("phoenix", "Phoenix Cloak", Fi, Legendary, On("event.health.low"), 45f, 0, "At low health: heal 40%, shed every debuff, become Enraged and scorch everything nearby for 40 Fire.",
			c =>
			{
				Combat.Cleanse(c.Caster);
				Combat.Heal(c.Caster, c.Caster.Stat(S.MaxHealth) * 0.4f);
				c.Self("enraged");
				c.W.Shake(8f);
				c.W.Fx.Burst(c.Pos, 3f, El.Col(Fi));
				c.Nova(c.Pos, 3f, Fi, 40f, t => c.Status(t, "burning", 2));
			}).NoCc();

		A("ember_orbit", "Ember Orbit", Fi, Rare, Auto, 0.7f, 0, "Embers circle you, searing enemies that come close for 6 Fire.",
			c =>
			{
				c.W.Fx.Orbit(c.Caster, El.Col(Fi));

				foreach (Actor e in c.Enemies(c.Pos, 1.8f * c.Area))
				{
					c.Hit(e, Fi, 6f);
				}
			}).Rng(1.9f);

		A("pyroclasm", "Pyroclasm", Fi, Epic, CastSchool(Fi), 3f, 0, "After you cast a Fire ability, a second explosion hits the nearest enemy: 15 Fire in an area.",
			c =>
			{
				if (c.Nearest(8f) is { } t)
				{
					Vector2 at = t.WPos;
					c.Delay(0.25f, () =>
					{
						c.W.Fx.Burst(at, 1.2f, El.Col(Fi));
						c.Nova(at, 1.2f, Fi, 15f);
					});
				}
			});

		A("wildfire", "Wildfire", Fi, Uncommon, On("event.kill"), 1f, 0, "When a Burning enemy dies, the fire leaps to enemies near it (2 Burning).",
			c =>
			{
				foreach (Actor e in c.Enemies(c.TargetPos, 2.6f))
				{
					c.W.Fx.Bolt(c.TargetPos, e.WPos, El.Col(Fi));
					c.Status(e, "burning", 2);
				}
			}).When(c => c.Target is { } v && v.DeathStacks.ContainsKey("burning"));

		A("ignite_blade", "Ignite Blade", Fi, Common, Press, 12f, 15, "Flame Coating for 10s: your Physical hits also deal Fire and Burn.",
			c => c.Self("coat_fire")).G("sword");
	}

	private static void Cold()
	{
		A("frost_shard", "Frost Shard", Co, Common, Auto, 1.3f, 0, "Launches a shard at the nearest enemy: 10 Cold and 1 Chilled.",
			c => c.Bolt(Co, 10f, onHit: t => c.Status(t, "chilled"))).Rng(7f);

		A("ice_lance", "Ice Lance", Co, Uncommon, Press, 4f, 20, "A piercing lance: 26 Cold and 2 Chilled along a line. Flash-freezes Wet targets.",
			c => c.Bolt(Co, 26f, speed: 15f, pierce: 6, size: 7f, onHit: t => c.Status(t, "chilled", 2)));

		A("frost_nova", "Frost Nova", Co, Rare, Press, 9f, 30, "A ring of frost: 14 Cold and 2 Chilled. Turns water to ice.",
			c => c.Nova(c.Pos, 2.7f, Co, 14f, t => c.Status(t, "chilled", 2)));

		A("blizzard", "Blizzard", Co, Epic, Press, 14f, 45, "A storm at your cursor for 4s: 6 Cold and 1 Chilled every half second, icing the ground.",
			c =>
			{
				Vector2 at = c.AimPoint;
				c.Surface(at, 2.2f, SurfaceType.Ice, 6f);
				c.Zone(at, 2.8f, 4f, 0.5f, Co, (p, r) =>
				{
					foreach (Actor e in c.Enemies(p, r))
					{
						c.Hit(e, Co, 6f);
						c.Status(e, "chilled");
					}
				});
			});

		A("tidal_orb", "Tidal Orb", Co, Common, Press, 4f, 15, "A burst of water: enemies become Wet and the ground floods. Sets up Freeze and Conduct.",
			c => c.Bolt(Co, 0f, speed: 10f, size: 8f, life: 1.0f,
				onEnd: p =>
				{
					c.Surface(p, 1.8f, SurfaceType.Water, 10f);
					c.W.Fx.Burst(p, 1.9f * c.Area, new Color("4aa8ff"));
					c.Nova(p, 1.9f, Co, 0f, t => c.Status(t, "wet"), touch: false);
				})).G("drop");

		A("cold_blooded", "Cold Blooded", Co, Uncommon, While("chilled"), 0f, 0, "While you are Chilled: gain Stoneskin, and Chilled enemies near you take 5 Cold each second.")
			.Sustain(1f, c => c.Self("stoneskin"), c =>
			{
				c.Self("stoneskin");

				foreach (Actor e in c.Enemies(c.Pos, 3f))
				{
					if (e.Has("chilled"))
					{
						c.Hit(e, Co, 5f);
					}
				}
			});

		A("ice_pick", "Ice Pick", Co, Rare, Nearby("status.frozen"), 1.5f, 0, "When a nearby enemy is Frozen, hurl a pick at it for 18 Physical, Shattering it.",
			c =>
			{
				if (c.Live is { } t)
				{
					c.Bolt(Ph, 18f, speed: 17f, dir: (t.WPos - c.Pos).Normalized());
				}
			}).Rng(7f).G("pick");

		A("ice_slick", "Ice Slick", Co, Uncommon, CastTag("mobility"), 2f, 0, "After a dash or blink, the ground you left freezes and enemies there are Chilled.",
			c =>
			{
				c.Surface(c.Pos, 1.3f, SurfaceType.Ice, 5f);
				c.Nova(c.Pos, 1.6f, Co, 4f, t => c.Status(t, "chilled"));
			});

		A("deep_freeze", "Deep Freeze", Co, Uncommon, On("event.status.applied.chilled"), 3f, 0, "When you Chill an enemy, Chill it once more.",
			c =>
			{
				if (c.Live is { } t)
				{
					c.Status(t, "chilled");
				}
			});

		A("absolute_zero", "Absolute Zero", Co, Legendary, On("event.reaction.shatter"), 4f, 0, "When you Shatter an enemy, everything near it is Chilled three times over.",
			c =>
			{
				c.W.Fx.Ring(c.TargetPos, 3f, El.Col(Co));

				foreach (Actor e in c.Enemies(c.TargetPos, 3f))
				{
					c.Status(e, "chilled", 3);
				}
			});

		A("rime_blade", "Rime Blade", Co, Common, Press, 12f, 15, "Frost Coating for 10s: your Physical hits also deal Cold and Chill.",
			c => c.Self("coat_cold")).G("sword");
	}

	private static void Lightning()
	{
		A("spark", "Spark", Li, Common, Auto, 0.9f, 0, "Zaps the nearest enemy for 8 Lightning. Conducts through Wet targets.",
			c =>
			{
				if (c.Nearest(6.5f) is { } t)
				{
					c.Zap(t, Li, 8f);
				}
			}).Rng(6.5f);

		A("chain_lightning", "Chain Lightning", Li, Rare, Press, 6f, 30, "Lightning leaps between up to 6 enemies: 22 Lightning, Shocking each.",
			c =>
			{
				if (CursorTarget(c) is { } t)
				{
					c.Chain(t, 5, 4f, Li, 22f, 0.85f, e => c.Status(e, "shocked"));
				}
			});

		A("thunderclap", "Thunderclap", Li, Uncommon, Press, 7f, 25, "A shockwave: 16 Lightning, 2 Resonance and a hard shove.",
			c =>
			{
				c.W.Shake(4f);
				c.Nova(c.Pos, 2.3f, Li, 16f, t =>
				{
					c.Status(t, "resonance", 2);
					Combat.Knockback(t, c.Pos, 7f);
				});
			});

		A("storm_call", "Storm Call", Li, Epic, Press, 15f, 45, "Rain floods an area for 6s and soaks everyone in it, while lightning strikes a random enemy there every 0.6s for 14.",
			c =>
			{
				Vector2 at = c.AimPoint;
				c.Surface(at, 2.6f, SurfaceType.Water, 8f);
				c.Zone(at, 3f, 6f, 0.6f, Li, (p, r) =>
				{
					System.Collections.Generic.List<Actor> es = c.Enemies(p, r);

					foreach (Actor e in es)
					{
						if (!e.Has("electrified"))
						{
							c.Status(e, "wet");
						}
					}

					if (es.Count > 0)
					{
						Actor t = es[c.W.Rng.Next(es.Count)];
						c.Zap(t, Li, 14f, t.WPos + new Vector2(-4f, -4f));
					}
				});
			});

		A("monsoon", "Monsoon Aura", Li, Uncommon, Auto, 6f, 0, "Every few seconds a squall soaks the enemies around you (Wet).",
			c =>
			{
				c.W.Fx.Ring(c.Pos, 2.8f * c.Area, new Color("4aa8ff"));

				foreach (Actor e in c.Enemies(c.Pos, 2.8f * c.Area))
				{
					c.Status(e, "wet");
				}
			}).Rng(2.8f).G("drop");

		A("static_field", "Static Field", Li, Uncommon, On("event.damage.taken"), 0.4f, 0, "Taking damage builds Static Charge.",
			c => c.Self("charge")).NoCc();

		A("capacitor", "Capacitor", Li, Common, CastKind("button"), 0.3f, 0, "Every button ability you cast builds Static Charge. At 5, your next hit Discharges chain lightning.",
			c => c.Self("charge"));

		A("livewire", "Livewire", Li, Rare, While("charge"), 0f, 0, "While you hold Static Charge: each second, zap the nearest enemy for 3 Lightning per stack.")
			.Sustain(1f, null, c =>
			{
				if (c.Nearest(6f) is { } t)
				{
					c.Zap(t, Li, 3f * c.Caster.Stacks("charge"));
				}
			});

		A("conductor", "Conductor", Li, Rare, Nearby("status.wet"), 2f, 0, "When a nearby enemy is Wet, lightning arcs to it for 12, and Conducts.",
			c =>
			{
				if (c.Live is { } t)
				{
					c.Zap(t, Li, 12f);
				}
			}).Rng(6.5f);

		A("surge", "Surge", Li, Epic, On("event.reaction.conduct"), 3f, 0, "When you Conduct, become Hasted and regain 10 Energy.",
			c =>
			{
				c.Self("hasted");
				c.Energy(10f);
			});

		A("ball_lightning", "Ball Lightning", Li, Epic, Auto, 6f, 0, "A slow orb drifts through the enemy, zapping everything near it for 7 Lightning.",
			c =>
			{
				Projectile p = c.Bolt(Li, 0f, speed: 3.2f, life: 3.5f, size: 11f);
				p.NoCollide = true;
				p.TickEvery = 0.35f;
				p.OnTick = pos =>
				{
					foreach (Actor e in c.Enemies(pos, 1.7f))
					{
						c.Zap(e, Li, 7f, pos);
					}
				};
			}).Rng(8f);

		A("charged_blade", "Charged Blade", Li, Common, Press, 12f, 15, "Storm Coating for 10s: your Physical hits also deal Lightning and Shock.",
			c => c.Self("coat_lightning")).G("sword");
	}

	private static void Poison()
	{
		A("venom_dart", "Venom Dart", Po, Common, Auto, 1.0f, 0, "A dart at the nearest enemy: 6 Poison and 2 Poisoned.",
			c => c.Bolt(Po, 6f, speed: 13f, onHit: t => c.Status(t, "poisoned", 2))).Rng(7f);

		A("acid_flask", "Acid Flask", Po, Uncommon, Press, 6f, 20, "Splashes acid: 12 Poison and 2 Corroded, eating through armor.",
			c => c.Bolt(Po, 0f, speed: 10f, size: 6f, life: 0.9f,
				onEnd: p =>
				{
					c.W.Fx.Burst(p, 1.6f * c.Area, El.Col(Po));
					c.Nova(p, 1.6f, Po, 12f, t => c.Status(t, "corroded", 2));
				})).G("flask");

		A("miasma", "Miasma", Po, Rare, Press, 10f, 30, "A lingering cloud at your cursor; enemies in it gain 3 Poisoned at once. Explodes if ignited.",
			c =>
			{
				c.Surface(c.AimPoint, 2.4f, SurfaceType.Poison, 8f);
				c.Nova(c.AimPoint, 2.4f, Po, 0f, t => c.Status(t, "poisoned", 3), touch: false);
			});

		A("toxic_blood", "Toxic Blood", Po, Uncommon, On("event.damage.taken"), 1f, 0, "Whoever hurts you is Poisoned twice.",
			c =>
			{
				if (c.Live is { } t)
				{
					c.Status(t, "poisoned", 2);
				}
			}).NoCc();

		A("antibody", "Antibody", Po, Uncommon, Gain("poisoned"), 6f, 0, "When you are Poisoned: purge it, Regenerate, and release a nova that Poisons enemies three times.",
			c =>
			{
				Combat.RemoveStatus(c.Caster, "poisoned");
				c.Self("regen", 2);
				c.Nova(c.Pos, 2.2f, Po, 4f, t => c.Status(t, "poisoned", 3));
			}).NoCc();

		A("epidemic", "Epidemic", Po, Rare, On("event.kill"), 0.5f, 0, "When a Poisoned enemy dies, its poison jumps to the enemies near it.",
			c =>
			{
				int n = c.Target!.DeathStacks["poisoned"];

				foreach (Actor e in c.Enemies(c.TargetPos, 2.6f))
				{
					c.W.Fx.Bolt(c.TargetPos, e.WPos, El.Col(Po));
					c.Status(e, "poisoned", n);
				}
			}).When(c => c.Target is { } v && v.DeathStacks.ContainsKey("poisoned"));

		A("virulence", "Virulence", Po, Rare, Nearby("status.poisoned"), 3f, 0, "When a nearby enemy is Poisoned, the venom surges: 3 Poison per stack at once.",
			c =>
			{
				if (c.Live is { } t)
				{
					c.Hit(t, Po, 3f * t.Stacks("poisoned"), Dmg.NoCrit);
				}
			}).Rng(7f);

		A("envenom", "Envenom", Po, Common, Press, 12f, 15, "Venom Coating for 10s: your Physical hits also deal Poison damage and apply Poisoned.",
			c => c.Self("coat_poison")).G("sword");
	}

	private static void Martial()
	{
		A("knives", "Fan of Knives", Ph, Common, Auto, 1.4f, 0, "Three knives at the nearest enemy: 6 Physical and 1 Bleeding each.",
			c =>
			{
				for (int i = -1; i <= 1; i++)
				{
					c.Bolt(Ph, 6f, speed: 14f, dir: c.Aim.Rotated(i * 0.22f), onHit: t => c.Status(t, "bleeding"), size: 3.5f);
				}
			}).Rng(6f).Martial();

		A("whirlwind", "Whirlwind", Ph, Uncommon, Press, 6f, 25, "Spin three times: 12 Physical and 1 Bleeding to everything around you each time.",
			c =>
			{
				for (int i = 0; i < 3; i++)
				{
					c.Delay(i * 0.18f, () => c.Nova(c.Pos, 2.0f, Ph, 12f, t => c.Status(t, "bleeding"), touch: false));
				}
			}).Martial();

		A("shield_bash", "Shield Bash", Ph, Common, Press, 5f, 15, "A short heavy blow: 16 Physical, Stuns, and grants 10 Ward.",
			c =>
			{
				c.Cone(1.9f, 45f, Ph, 16f, t => c.Status(t, "stunned"));
				c.Ward(10f);
			}).Martial().G("shield");

		A("coup", "Coup de Grace", Ph, Rare, Nearby(T.Incapacitated), 2f, 0, "When a nearby enemy is helpless (Stunned, Frozen, Prone or Electrified), strike it for 24 Physical.",
			c =>
			{
				if (c.Live is { } t)
				{
					c.W.Fx.Slash(t.WPos, El.Col(Ph));
					c.Hit(t, Ph, 24f);
				}
			}).Rng(5f).Martial();

		A("bloodthirst", "Bloodthirst", Ph, Uncommon, On("event.kill"), 0.2f, 0, "Kills heal you for 3 and grant Bloodlust (lifesteal).",
			c =>
			{
				c.Heal(3f);
				c.Self("bloodlust");
			}).Martial().NoCc();

		A("riposte", "Riposte", Ph, Rare, On("event.damage.taken.physical"), 1.5f, 0, "When struck by a Physical attack from close by, counter for 18 Physical and knock the attacker Prone.",
			c =>
			{
				Actor t = c.Live!;
				c.W.Fx.Slash(t.WPos, Colors.White);
				c.Hit(t, Ph, 18f);
				c.Status(t, "prone");
			}).When(c => c.Live is { } t && t.WPos.DistanceTo(c.Pos) < 3f).Martial();

		A("blood_frenzy", "Blood Frenzy", Ph, Uncommon, While("bleeding"), 0f, 0, "While you are Bleeding: you are Enraged (+40 Power, +20% damage taken).")
			.Sustain(2f, c => c.Self("enraged"), c => c.Self("enraged")).Martial();

		A("landing_strike", "Landing Strike", Ph, Uncommon, CastTag("mobility"), 1f, 0, "After a dash or blink, slam the ground where you land: 14 Physical plus 4 per Momentum.",
			c => c.Delay(0.3f, () => c.Nova(c.Pos, 1.7f, Ph, 14f + (4f * c.Caster.Stacks("momentum")), touch: false))).Martial();

		A("sunder", "Sunder", Ph, Common, On("event.crit"), 1f, 0, "Critical hits Corrode armor and cause 2 Bleeding.",
			c =>
			{
				if (c.Live is { } t)
				{
					c.Status(t, "corroded");
					c.Status(t, "bleeding", 2);
				}
			}).Martial();

		A("grit", "Grit", Ph, Common, On("event.damage.taken"), 0.3f, 0, "Taking damage builds Fury (+6 Physical Power per stack).",
			c => c.Self("fury")).Martial().NoCc();
	}

	private static void Radiant()
	{
		A("smite", "Smite", Ra, Uncommon, Auto, 2.2f, 0, "A pillar of light on the nearest enemy: 16 Radiant and 2 Dazzled.",
			c =>
			{
				if (c.Nearest(7f) is { } t)
				{
					c.W.Fx.Pillar(t.WPos, El.Col(Ra));
					c.Hit(t, Ra, 16f);
					c.Status(t, "dazzled", 2);
				}
			}).Rng(7f);

		A("sunburst", "Sunburst", Ra, Rare, Press, 9f, 35, "A blinding flare: 18 Radiant, Blinded and 3 Dazzled to everything near you. Heals you for 10.",
			c =>
			{
				c.W.Fx.Burst(c.Pos, 3f * c.Area, El.Col(Ra));
				c.Nova(c.Pos, 3f, Ra, 18f, t =>
				{
					c.Status(t, "blinded");
					c.Status(t, "dazzled", 3);
				});
				c.Heal(10f);
			});

		A("sanctuary", "Sanctuary", Ra, Uncommon, Press, 14f, 25, "Become Warded, Blessed and Regenerating.",
			c =>
			{
				c.Self("warded");
				c.Self("blessed");
				c.Self("regen", 2);
				c.W.Fx.Ring(c.Pos, 1.2f, El.Col(Ra));
			}).G("shield");

		A("judgement", "Judgement", Ra, Rare, Nearby("status.dazzled"), 2.5f, 0, "When a nearby enemy is Dazzled, strike it for 6 Radiant plus 3 per stack.",
			c =>
			{
				if (c.Live is { } t)
				{
					c.W.Fx.Pillar(t.WPos, El.Col(Ra));
					c.Hit(t, Ra, 6f + (3f * t.Stacks("dazzled")));
				}
			}).Rng(7f);

		A("aegis", "Aegis Reflex", Ra, Epic, On("event.health.low"), 30f, 0, "At low health: gain 60 Ward and become Warded.",
			c =>
			{
				c.Ward(60f);
				c.Self("warded");
			}).NoCc().G("shield");

		A("zeal", "Zeal", Ra, Common, CastSchool(Ra), 1f, 0, "After you cast a Radiant ability, become Blessed.",
			c => c.Self("blessed"));

		A("halo", "Halo", Ra, Rare, While("blessed"), 0f, 0, "While you are Blessed: each second, enemies near you take 4 Radiant and are Dazzled.")
			.Sustain(1f, null, c => c.Nova(c.Pos, 2.2f, Ra, 4f, t => c.Status(t, "dazzled")));

		A("second_wind", "Second Wind", Ra, Common, On("event.round.start"), 1f, 0, "At the start of each round, heal 20% of your max health.",
			c => Combat.Heal(c.Caster, c.Caster.Stat(S.MaxHealth) * 0.2f * c.Scale)).NoCc();
	}

	private static void Shadow()
	{
		A("shadow_bolt", "Shadow Bolt", Sh, Common, Auto, 1.5f, 0, "A bolt at the nearest enemy: 11 Shadow. Heals you for 2.",
			c => c.Bolt(Sh, 11f, onHit: t => Combat.Heal(c.Caster, 2f, quiet: true))).Rng(7f);

		A("hex", "Hex", Sh, Uncommon, Press, 6f, 20, "Curse the enemy nearest your cursor: 10 Shadow, Hexed and Marked.",
			c =>
			{
				if (CursorTarget(c) is { } t)
				{
					c.Zap(t, Sh, 10f);
					c.Status(t, "hexed");
					c.Status(t, "marked");
				}
			});

		A("doom", "Doom", Sh, Rare, Press, 10f, 30, "Doom the enemy nearest your cursor (45 Shadow when it runs out) and Fear everything around it.",
			c =>
			{
				if (CursorTarget(c) is { } t)
				{
					c.Status(t, "doomed");
					c.W.Fx.Ring(t.WPos, 2f, El.Col(Sh));

					foreach (Actor e in c.Enemies(t.WPos, 2f))
					{
						if (e != t)
						{
							c.Status(e, "feared");
						}
					}
				}
			});

		A("shadowstep", "Shadowstep", Sh, Rare, Press, 7f, 20, "Vanish and reappear at your cursor, Shrouded. The spot you left erupts for 10 Shadow.",
			c =>
			{
				Vector2 from = c.Pos;
				c.Caster.BlinkTo(c.ClampToArena(from, from + (c.AimPoint - from).LimitLength(5.5f)));
				c.Nova(from, 1.6f, Sh, 10f);
				c.Self("shrouded");
			}).Tag("mobility").G("boot");

		A("soul_harvest", "Soul Harvest", Sh, Uncommon, On("event.kill"), 0.2f, 0, "Kills restore 2 Health and 5 Energy.",
			c =>
			{
				c.Heal(2f);
				c.Energy(5f);
			}).NoCc();

		A("feast", "Feast on Misery", Sh, Rare, Nearby("status.hexed"), 2f, 0, "When a nearby enemy is Hexed, drain it: 8 Shadow, healing you for 4.",
			c =>
			{
				if (c.Live is { } t)
				{
					c.Zap(t, Sh, 8f);
					c.Heal(4f);
				}
			}).Rng(7f);

		A("umbral_engine", "Umbral Engine", Sh, Epic, On("event.reaction.eclipse"), 3f, 0, "When you cause an Eclipse, every enemy near it is Doomed.",
			c =>
			{
				foreach (Actor e in c.Enemies(c.TargetPos, 2.5f))
				{
					c.Status(e, "doomed");
				}
			});

		A("ambush", "Ambush", Sh, Uncommon, While("shrouded"), 0f, 0, "While you are Shrouded: gain Momentum each half second. When it ends, become Enraged.")
			.Sustain(0.5f, null, c => c.Self("momentum"), c => c.Self("enraged"));
	}

	private static void Arcane()
	{
		A("missiles", "Magic Missile", Ar, Common, Auto, 1.6f, 0, "Three seeking missiles: 5 Arcane each, building Unstable (detonates at 5 stacks).",
			c =>
			{
				System.Collections.Generic.List<Actor> ts = c.Enemies(c.Pos, 7.5f);

				for (int i = 0; i < 3 && ts.Count > 0; i++)
				{
					Projectile p = c.Bolt(Ar, 5f, speed: 9f, dir: c.Aim.Rotated((i - 1) * 0.7f),
						onHit: e => c.Status(e, "unstable"), life: 2.2f, size: 4f);
					p.Homing = true;
					p.HomingTarget = ts[i % ts.Count];
				}
			}).Rng(7.5f);

		A("barrage", "Arcane Barrage", Ar, Uncommon, Press, 5f, 25, "Six bolts in a spread: 8 Arcane and 1 Unstable each.",
			c =>
			{
				for (int i = 0; i < 6; i++)
				{
					c.Bolt(Ar, 8f, speed: 13f, dir: c.Aim.Rotated((i - 2.5f) * 0.12f), onHit: t => c.Status(t, "unstable"), size: 4f);
				}
			});

		A("blink", "Blink", Ar, Common, Press, 5f, 10, "Teleport to your cursor.",
			c => c.Caster.BlinkTo(c.ClampToArena(c.Pos, c.Pos + (c.AimPoint - c.Pos).LimitLength(6f))))
			.Tag("mobility").G("boot");

		A("time_warp", "Time Warp", Ar, Epic, Press, 20f, 40, "Become Hasted and Slow every enemy near you. (Haste ends in Lethargy.)",
			c =>
			{
				c.Self("hasted");
				c.Nova(c.Pos, 4.5f, Ar, 0f, t => c.Status(t, "slowed"));
			});

		A("gravity_well", "Gravity Well", Ar, Rare, Press, 11f, 35, "Drag enemies toward your cursor: 10 Arcane, Slowed and 1 Unstable.",
			c =>
			{
				Vector2 at = c.AimPoint;
				c.W.Fx.Burst(at, 3f * c.Area, El.Col(Ar));

				foreach (Actor e in c.Enemies(at, 3.2f * c.Area))
				{
					Combat.Knockback(e, (e.WPos * 2f) - at, 8f);
					c.Hit(e, Ar, 10f);
					c.Status(e, "slowed");
					c.Status(e, "unstable");
				}
			});

		A("spell_shield", "Spell Shield", Ar, Common, CastKind("button"), 4f, 0, "Casting a button ability grants 8 Ward.",
			c => c.Ward(8f)).G("shield");

		A("attunement", "Attunement", Ar, Common, CastSchool(Ar), 0.5f, 0, "Arcane casts build Focus (+4 Power per stack, lost when hit).",
			c => c.Self("focus"));

		A("echo", "Echo", Ar, Legendary, CastKind("button"), 8f, 0, "After you cast a button spell, it is cast a second time for free.",
			c =>
			{
				var player = (Player)c.Caster;
				(AbilityDef def, int level) = player.LastButtonCast!.Value;
				c.Delay(0.35f, () =>
				{
					c.W.Fx.Callout(c.Pos, "ECHO", El.Col(Ar));
					def.Cast?.Invoke(AbilityLibrary.MakeCtx(def, player, null, level, 0f));
				});
			}).When(c => c.Caster is Player p && p.LastButtonWasSpell && p.LastButtonCast is not null);

		A("unravel", "Unravel", Ar, Rare, Nearby("status.unstable"), 2f, 0, "When a nearby enemy is Unstable, add 2 more stacks and leave it Exposed.",
			c =>
			{
				if (c.Live is { } t)
				{
					c.Zap(t, Ar, 4f);
					c.Status(t, "exposed");
					c.Status(t, "unstable", 2);
				}
			}).Rng(7f);

		A("prismatic", "Prismatic Mind", Ar, Epic, On("event.reaction"), 1f, 0, "Any reaction you cause restores 5 Energy and builds Focus.",
			c =>
			{
				c.Energy(5f);
				c.Self("focus");
			}).NoCc();
	}

	private static void Passives()
	{
		A("pyromania", "Pyromania", Fi, Uncommon, Passive, 0f, 0, "+20 Fire Power and +15 Status Potency per level.")
			.Mods(new Mod(S.PowerOf(Fi), 20), new Mod(S.StatusPotency, 15));
		A("permafrost", "Permafrost", Co, Uncommon, Passive, 0f, 0, "+20 Cold Power and +25 Cold resistance per level.")
			.Mods(new Mod(S.PowerOf(Co), 20), new Mod(S.ResistOf(Co), 25));
		A("stormborn", "Stormborn", Li, Uncommon, Passive, 0f, 0, "+20 Lightning Power and +8% move speed per level.")
			.Mods(new Mod(S.PowerOf(Li), 20), new Mod(S.MoveSpeed, 8));
		A("toxicologist", "Toxicologist", Po, Uncommon, Passive, 0f, 0, "+20 Poison Power and +20 Status Potency per level.")
			.Mods(new Mod(S.PowerOf(Po), 20), new Mod(S.StatusPotency, 20));
		A("zealot", "Zealot", Ra, Uncommon, Passive, 0f, 0, "+20 Radiant Power and +2 health regeneration per level.")
			.Mods(new Mod(S.PowerOf(Ra), 20), new Mod(S.HealthRegen, 2));
		A("nightblade", "Nightblade", Sh, Uncommon, Passive, 0f, 0, "+20 Shadow Power and +8% crit chance per level.")
			.Mods(new Mod(S.PowerOf(Sh), 20), new Mod(S.CritChance, 8));
		A("vampirism", "Vampirism", Sh, Uncommon, Passive, 0f, 0, "+6% lifesteal per level.")
			.Mods(new Mod(S.Lifesteal, 6));
		A("glass_cannon", "Glass Cannon", Ar, Rare, Passive, 0f, 0, "+35 Power per level, but -20% max health.")
			.Mods(new Mod(S.Power, 35), new Mod(S.MaxHealth, -0.2f, true));
		A("wide_reach", "Wide Reach", Ar, Uncommon, Passive, 0f, 0, "+25% area of effect per level.")
			.Mods(new Mod(S.AreaSize, 25));
		A("energy_well", "Energy Well", Ar, Common, Passive, 0f, 0, "+40 max Energy and +3 Energy regeneration per level.")
			.Mods(new Mod(S.MaxEnergy, 40), new Mod(S.EnergyRegen, 3));
		A("thick_skin", "Thick Skin", Ph, Common, Passive, 0f, 0, "+25 Armor and +20 max health per level.")
			.Mods(new Mod(S.Armor, 25), new Mod(S.MaxHealth, 20)).G("shield");
		A("quickdraw", "Quickdraw", Ph, Common, Passive, 0f, 0, "Cooldowns are 12% shorter per level.")
			.Mods(new Mod(S.CooldownReduction, 12));
		A("loaded_dice", "Loaded Dice", Ra, Rare, Passive, 0f, 0, "+30 Luck (better slot rolls) and +5% crit chance per level.")
			.Mods(new Mod(S.Luck, 30), new Mod(S.CritChance, 5)).G("dice");
	}
}

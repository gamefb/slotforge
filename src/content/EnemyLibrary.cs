using System.Collections.Generic;
using Godot;
using static Slotforge.Rarity;

namespace Slotforge;

public sealed class EnemyDef
{
	public string Id = string.Empty;
	public string Name = string.Empty;
	public string Shape = "grunt";
	public Color Color = Colors.Gray;
	public int Health = 40;
	public int Armor;
	public float Speed = 2.4f;
	public float Radius = 0.34f;
	public float PreferredRange = 1.1f;
	public float Scale = 1f;
	public int Gold = 4;
	public List<string> Abilities = [];
	public List<string> BaseTags = [];
	public List<Mod> Mods = [];
	public System.Action<Enemy, Actor?>? OnDeath;
	public string? SpawnStatus;

	public EnemyDef Res(Element e, int value)
	{
		Mods.Add(new Mod(S.ResistOf(e), value));
		return this;
	}

	public EnemyDef Tags(params string[] tags)
	{
		BaseTags.AddRange(tags);
		return this;
	}

	public EnemyDef Uses(params string[] abilities)
	{
		Abilities.AddRange(abilities);
		return this;
	}
}

/// <summary>Enemy types, the abilities their AI uses (same Forge ability pipeline as the player), and the rounds.</summary>
public static class EnemyLibrary
{
	public static readonly Dictionary<string, EnemyDef> Defs = [];

	private const Element Ph = Element.Physical;
	private const Element Fi = Element.Fire;
	private const Element Co = Element.Cold;
	private const Element Li = Element.Lightning;
	private const Element Po = Element.Poison;
	private const Element Sh = Element.Shadow;

	/// <summary>The demo level's rounds. After the last one the list loops with tougher enemies.</summary>
	public static readonly (string Title, (string Id, int Count)[] Spawns)[] Rounds =
	[
		("The Opening Bet", [("grunt", 5), ("archer", 2)]),
		("Oil and Embers", [("imp", 3), ("beetle", 2), ("grunt", 3)]),
		("Cold Snap", [("wisp", 4), ("slime", 3), ("archer", 2), ("shaman", 1)]),
		("Storm Front", [("shaman", 2), ("brute", 2), ("hexer", 2), ("imp", 3)]),
		("The House Always Wins", [("brute", 2), ("hexer", 3), ("slime", 3), ("wisp", 3), ("beetle", 2), ("shaman", 2)]),
		("The Croupier", [("croupier", 1), ("grunt", 3), ("archer", 2)]),
	];

	private static AbilityDef E(string id, string name, Element school, float cd, float range, string desc, System.Action<Ctx> cast)
	{
		return AbilityLibrary.Add(id, name, school, Common, TriggerSpec.Ai, cd, 0, desc, cast, "enemy").Rng(range);
	}

	private static EnemyDef D(string id, string name, string shape, string color, int health, float speed, float preferredRange)
	{
		var d = new EnemyDef
		{
			Id = id, Name = name, Shape = shape, Color = new Color(color), Health = health, Speed = speed,
			PreferredRange = preferredRange,
		};
		Defs.Add(id, d);
		return d;
	}

	/// <summary>A melee swing with a short wind-up the player can step out of.</summary>
	private static void Swing(Ctx c, float windup, float reach, Element el, float dmg, System.Action<Actor>? onHit = null)
	{
		Actor? t = c.Live;

		if (t is null)
		{
			return;
		}

		c.Caster.Windup(windup);
		c.Delay(windup, () =>
		{
			if (!c.Caster.Dead && !c.Caster.HasTag(T.Incapacitated) && !t.Dead && t.WPos.DistanceTo(c.Pos) <= reach)
			{
				c.W.Fx.Slash(t.WPos, El.Col(el));

				if (c.Hit(t, el, dmg) > 0)
				{
					onHit?.Invoke(t);
				}
			}
		});
	}

	public static void Define()
	{
		if (Defs.Count > 0)
		{
			return;
		}

		// ---- Abilities ----------------------------------------------------------------------------------------
		E("e_melee", "Cudgel", Ph, 1.2f, 1.5f, "Melee swing.",
			c => Swing(c, 0.35f, 1.9f, Ph, 8f, t => { if (c.W.Rng.Next(5) == 0) { c.Status(t, "bleeding"); } })).Martial();

		E("e_arrow", "Bone Arrow", Ph, 1.9f, 7.5f, "Ranged shot.",
			c => c.Bolt(Ph, 7f, speed: 9f, size: 3.5f)).Martial();

		E("e_firebolt", "Cinder Spit", Fi, 1.7f, 6.5f, "Fire bolt that Burns.",
			c => c.Bolt(Fi, 6f, speed: 8.5f, onHit: t => c.Status(t, "burning")));

		E("e_frostbolt", "Frost Breath", Co, 1.8f, 6.5f, "Cold bolt that Chills.",
			c => c.Bolt(Co, 5f, speed: 8.5f, onHit: t => c.Status(t, "chilled")));

		E("e_slam", "Bog Slam", Po, 1.6f, 1.5f, "Poisonous body slam.",
			c => Swing(c, 0.45f, 1.9f, Po, 6f, t => c.Status(t, "poisoned", 2))).Martial();

		E("e_bite", "Mandibles", Ph, 1.3f, 1.4f, "Bite.",
			c => Swing(c, 0.3f, 1.8f, Ph, 5f)).Martial();

		E("e_oilspit", "Tar Spit", Fi, 4.5f, 5.5f, "Spits oil at the player's feet.",
			c =>
			{
				Vector2 at = c.TargetPos;
				c.W.Fx.Telegraph(at, 1.3f, 0.6f, new Color("8a6a3a"));
				c.Delay(0.6f, () =>
				{
					c.Surface(at, 1.3f, SurfaceType.Oil, 9f);

					foreach (Actor t in c.Enemies(at, 1.3f))
					{
						c.Status(t, "oiled");
					}
				});
			});

		E("e_zap", "Storm Bolt", Li, 2.2f, 6.5f, "Telegraphed lightning strike.",
			c =>
			{
				Vector2 at = c.TargetPos;
				c.W.Fx.Telegraph(at, 0.9f, 0.55f, El.Col(Li));
				c.Delay(0.55f, () =>
				{
					c.W.Fx.Bolt(at + new Vector2(-4f, -4f), at, El.Col(Li));
					c.W.Surfaces.Touch(at, 0.9f, Li, c.Caster);

					foreach (Actor t in c.Enemies(at, 0.9f))
					{
						c.Hit(t, Li, 9f);
						c.Status(t, "shocked");
					}
				});
			});

		E("e_rain", "Call Rain", Li, 9f, 7f, "Floods the ground around the player.",
			c =>
			{
				Vector2 at = c.TargetPos;
				c.W.Fx.Telegraph(at, 2.0f, 0.8f, new Color("4aa8ff"));
				c.Delay(0.8f, () =>
				{
					c.Surface(at, 2.0f, SurfaceType.Water, 9f);

					foreach (Actor t in c.Enemies(at, 2.0f))
					{
						c.Status(t, "wet");
					}
				});
			});

		E("e_haste", "War Drums", Ph, 12f, 99f, "Hastes nearby allies.",
			c =>
			{
				c.W.Fx.Ring(c.Pos, 4f, new Color("ffd0a0"));

				foreach (Actor a in c.W.ActorsIn(c.Caster.Team, c.Pos, 4f))
				{
					Combat.ApplyStatus(c.Caster, a, "hasted");
				}
			});

		E("e_bruteslam", "Ground Slam", Ph, 2.8f, 2.0f, "Heavy telegraphed slam that knocks Prone.",
			c =>
			{
				Vector2 at = c.Pos;
				c.Caster.Windup(0.7f);
				c.W.Fx.Telegraph(at, 2.0f, 0.7f, new Color("ff5a3a"));
				c.Delay(0.7f, () =>
				{
					if (c.Caster.Dead || c.Caster.HasTag(T.Incapacitated))
					{
						return;
					}

					c.W.Shake(5f);
					c.W.Fx.Ring(at, 2.0f, new Color("ff5a3a"));

					foreach (Actor t in c.Enemies(at, 2.0f))
					{
						if (c.Hit(t, Ph, 18f) > 0)
						{
							c.Status(t, "prone");
							Combat.Knockback(t, at, 6f);
						}
					}
				});
			}).Martial();

		E("e_hex", "Evil Eye", Sh, 7f, 7f, "Hexes and Weakens the player.",
			c =>
			{
				if (c.Live is { } t)
				{
					c.W.Fx.Bolt(c.Pos, t.WPos, El.Col(Sh));
					c.Status(t, "hexed");
					c.Status(t, "weakened");
				}
			});

		E("e_shadowbolt", "Gloom Bolt", Sh, 1.9f, 6.5f, "Shadow bolt.",
			c => c.Bolt(Sh, 7f, speed: 8.5f));

		// The Croupier
		E("b_cards", "Razor Cards", Ph, 1.8f, 10f, "Throws a fan of cards; the middle one causes Bleeding.",
			c =>
			{
				for (int i = -1; i <= 1; i++)
				{
					bool middle = i == 0;
					c.Bolt(Ph, 7f, speed: 9.5f, dir: c.Aim.Rotated(i * 0.24f), size: 4f, onHit: t =>
					{
						if (middle)
						{
							c.Status(t, "bleeding");
						}
					});
				}
			}).Martial();

		E("b_spin", "Spin the Wheel", Fi, 6.5f, 99f, "Spins an elemental wheel and drops the result on the player.",
			c =>
			{
				Vector2 at = c.TargetPos;
				int roll = c.W.Rng.Next(4);
				Element el = roll switch { 0 => Fi, 1 => Co, 2 => Li, _ => Po };
				c.W.Fx.Callout(c.Pos, "WHEEL: " + el.ToString().ToUpperInvariant(), El.Col(el));
				c.W.Fx.Telegraph(at, 2.6f, 1.0f, El.Col(el));

				if (roll == 2)
				{
					c.Surface(at, 2.4f, SurfaceType.Water, 6f);
				}

				c.Delay(1.0f, () =>
				{
					c.W.Shake(5f);
					c.W.Fx.Burst(at, 2.6f, El.Col(el));

					switch (roll)
					{
						case 0:
							c.Surface(at, 1.8f, SurfaceType.Fire, 4f);
							c.Nova(at, 2.6f, Fi, 20f, t => c.Status(t, "burning", 2));
							break;
						case 1:
							c.Surface(at, 2.2f, SurfaceType.Ice, 6f);
							c.Nova(at, 2.6f, Co, 15f, t => c.Status(t, "chilled", 2));
							break;
						case 2:
							c.Nova(at, 2.6f, Li, 16f);
							break;
						default:
							c.Surface(at, 2.2f, SurfaceType.Poison, 6f);
							c.Nova(at, 2.6f, Po, 8f, t => c.Status(t, "poisoned", 3), touch: false);
							break;
					}
				});
			});

		E("b_summon", "Call the Floor", Sh, 15f, 99f, "Summons reinforcements.",
			c =>
			{
				c.W.Fx.Callout(c.Pos, "REINFORCEMENTS", new Color("ffd700"));
				string[] pool = ["imp", "wisp", "hexer"];

				for (int i = 0; i < 2; i++)
				{
					c.W.SpawnEnemy(pool[c.W.Rng.Next(pool.Length)], c.W.Arena.RandomEdgePoint(c.W.Rng));
				}
			});

		E("b_edge", "House Edge", Ph, 17f, 99f, "Shields himself.",
			c =>
			{
				c.W.Fx.Callout(c.Pos, "HOUSE EDGE", new Color("a0e0ff"));
				Combat.AddWard(c.Caster, 60f);
				Combat.ApplyStatus(c.Caster, c.Caster, "warded");
			});

		// ---- Enemy types --------------------------------------------------------------------------------------
		// Stands still and soaks damage. Only the self-test and the practice scene spawn it.
		D("dummy", "Training Dummy", "grunt", "9a8a6a", 100000, 0f, 0.5f);

		D("grunt", "Pit Brawler", "grunt", "b8755a", 55, 2.5f, 1.1f).Uses("e_melee");

		D("archer", "Bone Archer", "archer", "d8d4c0", 36, 2.2f, 5.5f).Uses("e_arrow")
			.Tags("trait.undead", "immune.poisoned", "immune.bleeding").Res(Element.Radiant, -50).Res(Po, 80);

		EnemyDef imp = D("imp", "Cinder Imp", "imp", "e0522a", 30, 3.1f, 4.5f).Uses("e_firebolt")
			.Tags("immune.burning").Res(Fi, 75).Res(Co, -50);
		imp.OnDeath = (e, killer) => World.I.Surfaces.Paint(e.WPos, 0.8f, SurfaceType.Fire, 3f);

		D("wisp", "Frost Wisp", "wisp", "9fe0ff", 28, 2.8f, 4.5f).Uses("e_frostbolt")
			.Tags("trait.flying", "immune.chilled", "immune.frozen", "immune.prone", "immune.oiled").Res(Co, 75).Res(Fi, -50);

		EnemyDef slime = D("slime", "Bog Slime", "slime", "6fa83a", 75, 1.7f, 1.0f).Uses("e_slam")
			.Tags("immune.poisoned").Res(Po, 90).Res(Li, -30);
		slime.OnDeath = (e, killer) => World.I.Surfaces.Paint(e.WPos, 1.2f, SurfaceType.Poison, 6f);

		EnemyDef beetle = D("beetle", "Tar Beetle", "beetle", "4a3a2a", 46, 2.3f, 3.5f).Uses("e_oilspit", "e_bite");
		beetle.SpawnStatus = "oiled";
		beetle.Armor = 20;

		D("shaman", "Storm Shaman", "shaman", "5a7ad8", 52, 2.1f, 5.5f).Uses("e_rain", "e_haste", "e_zap")
			.Res(Li, 60);

		EnemyDef brute = D("brute", "Iron Brute", "brute", "8a8f9a", 170, 1.6f, 1.3f).Uses("e_bruteslam", "e_melee")
			.Tags("trait.construct", "immune.bleeding", "immune.poisoned", "immune.feared", "immune.charmed").Res(Ph, 30).Res(Li, -40);
		brute.Armor = 70;
		brute.Radius = 0.48f;
		brute.Scale = 1.45f;
		brute.Gold = 10;

		D("hexer", "Gloom Hexer", "hexer", "7a4ab8", 44, 2.2f, 5.5f).Uses("e_hex", "e_shadowbolt")
			.Res(Sh, 60).Res(Element.Radiant, -50);

		EnemyDef boss = D("croupier", "The Croupier", "boss", "c8a03a", 750, 2.0f, 4.5f)
			.Uses("b_spin", "b_summon", "b_edge", "b_cards")
			.Tags("trait.boss", "immune.frozen", "immune.charmed", "immune.feared", "immune.stunned", "immune.prone", "immune.electrified");
		boss.Armor = 30;
		boss.Radius = 0.6f;
		boss.Scale = 1.8f;
		boss.Gold = 100;
	}
}

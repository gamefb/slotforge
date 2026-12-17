using System.Collections.Generic;
using System.Linq;
using Gamesmiths.Forge.Abilities;
using Gamesmiths.Forge.Core;
using Gamesmiths.Forge.Effects;
using Gamesmiths.Forge.Effects.Components;
using Gamesmiths.Forge.Effects.Duration;
using Gamesmiths.Forge.Effects.Magnitudes;
using Godot;
using static Slotforge.Rarity;
using static Slotforge.TriggerSpec;

namespace Slotforge;

/// <summary>
/// A piece of gear. Equipping it applies one infinite Forge effect that carries its stat modifiers, grants its
/// abilities (GrantAbilityEffectComponent) and adds its tags (immunities); unequipping removes that effect.
/// </summary>
public sealed class GearDef
{
	public string Id = string.Empty;
	public string Name = string.Empty;
	public string Desc = string.Empty;
	public GearSlot Slot;
	public Rarity Rarity;
	public Element School;
	public List<Mod> Mods = [];
	public List<string> Grants = [];
	public List<string> GrantsTags = [];

	public EffectData Data;
	public AbilityDef[] GrantedDefs = [];

	public GearDef M(string attr, float value, bool percent = false)
	{
		Mods.Add(new Mod(attr, value, percent));
		return this;
	}

	public GearDef Grant(string abilityId)
	{
		Grants.Add(abilityId);
		return this;
	}

	public GearDef Tag(string tag)
	{
		GrantsTags.Add(tag);
		return this;
	}
}

public static class GearLibrary
{
	public static readonly Dictionary<string, GearDef> Defs = [];

	private const Element Ph = Element.Physical;
	private const Element Fi = Element.Fire;
	private const Element Co = Element.Cold;
	private const Element Li = Element.Lightning;
	private const Element Po = Element.Poison;
	private const Element Ra = Element.Radiant;
	private const Element Sh = Element.Shadow;
	private const Element Ar = Element.Arcane;

	private static readonly string[] _elementalStatuses = ["burning", "chilled", "shocked", "poisoned"];
	private static readonly string[] _entropy = ["weakened", "exposed", "slowed", "marked"];
	private static readonly string[] _coatings = ["coat_fire", "coat_cold", "coat_poison", "coat_lightning"];

	public static GearDef Get(string id) => Defs[id];

	private static GearDef G(string id, string name, GearSlot slot, Rarity rarity, Element school, string desc)
	{
		var g = new GearDef { Id = id, Name = name, Slot = slot, Rarity = rarity, School = school, Desc = desc };
		Defs.Add(id, g);
		return g;
	}

	/// <summary>Defines an ability that only exists as part of a piece of gear.</summary>
	private static string P(string id, string name, Element school, TriggerSpec trigger, float cd, string desc, System.Action<Ctx>? cast = null)
	{
		AbilityLibrary.Add(id, name, school, Common, trigger, cd, 0, desc, cast, "gear").NoCc();
		return id;
	}

	public static void Define()
	{
		if (Defs.Count > 0)
		{
			return;
		}

		Weapons();
		Offhands();
		Helms();
		Armors();
		Gloves();
		Boots();
		Amulets();
		Rings();
	}

	private static void Weapons()
	{
		G("rusty_blade", "Rusty Blade", GearSlot.Weapon, Common, Ph, "+10 Physical Power.").M(S.PowerOf(Ph), 10);

		G("serrated_cleaver", "Serrated Cleaver", GearSlot.Weapon, Uncommon, Ph, "+12 Physical Power. Your Physical hits cause Bleeding.")
			.M(S.PowerOf(Ph), 12)
			.Grant(P("g_cleaver", "Serrated Edge", Ph, On("event.damage.dealt.physical"), 1f, "Physical hits cause Bleeding.",
				c => { if (c.Live is { } t) { c.Status(t, "bleeding"); } }));

		G("emberbrand", "Emberbrand", GearSlot.Weapon, Uncommon, Fi, "+15 Fire Power. Your Physical hits Burn.")
			.M(S.PowerOf(Fi), 15)
			.Grant(P("g_emberbrand", "Emberbrand", Fi, On("event.damage.dealt.physical"), 1.5f, "Physical hits Burn.",
				c => { if (c.Live is { } t) { c.Status(t, "burning"); } }));

		G("frostfang", "Frostfang", GearSlot.Weapon, Uncommon, Co, "+15 Cold Power. Your Physical hits Chill.")
			.M(S.PowerOf(Co), 15)
			.Grant(P("g_frostfang", "Frostfang", Co, On("event.damage.dealt.physical"), 1.2f, "Physical hits Chill.",
				c => { if (c.Live is { } t) { c.Status(t, "chilled"); } }));

		G("stormcaller", "Stormcaller Staff", GearSlot.Weapon, Rare, Li, "+25 Lightning Power. Every Conduct throws an extra chain of lightning.")
			.M(S.PowerOf(Li), 25)
			.Grant(P("g_stormcaller", "Stormcaller", Li, On("event.reaction.conduct"), 1f, "Conduct chains further.",
				c => { if (c.Live is { } t) { c.Chain(t, 3, 4f, Li, 10f); } }));

		G("plaguebringer", "Plaguebringer", GearSlot.Weapon, Rare, Po, "+20 Poison Power. Whenever you Poison, add one more stack.")
			.M(S.PowerOf(Po), 20)
			.Grant(P("g_plaguebringer", "Plaguebringer", Po, On("event.status.applied.poisoned"), 0.7f, "Extra Poison stack.",
				c => { if (c.Live is { } t) { c.Status(t, "poisoned"); } }));

		G("shatterhammer", "Shatterhammer", GearSlot.Weapon, Epic, Ph, "+20 Physical Power. Physical hits build Resonance; at 5 a Thunderclap knocks the target Prone.")
			.M(S.PowerOf(Ph), 20)
			.Grant(P("g_hammer", "Resonant Blows", Ph, On("event.damage.dealt.physical"), 0.5f, "Physical hits build Resonance.",
				c => { if (c.Live is { } t) { c.Status(t, "resonance"); } }));

		G("nightfall", "Nightfall Dagger", GearSlot.Weapon, Rare, Sh, "+20 Shadow Power, +10% crit. Crits Mark the target; crits on a Marked target Doom it.")
			.M(S.PowerOf(Sh), 20).M(S.CritChance, 10)
			.Grant(P("g_nightfall", "Nightfall", Sh, On("event.crit"), 2f, "Crits Mark, then Doom.",
				c => { if (c.Live is { } t) { c.Status(t, t.Has("marked") ? "doomed" : "marked"); } }));

		G("prism_wand", "Prism Wand", GearSlot.Weapon, Rare, Ar, "+20 Arcane Power. Arcane Detonations restore 15 Energy and 2 Focus.")
			.M(S.PowerOf(Ar), 20)
			.Grant(P("g_prism", "Prism", Ar, On("event.reaction.detonation"), 1f, "Detonations refund Energy.",
				c => { c.Energy(15f); c.Self("focus", 2); }));

		G("dawnbreaker", "Dawnbreaker", GearSlot.Weapon, Epic, Ra, "+30 Radiant Power. Enemies you kill burst with light: 12 Radiant and 2 Dazzled around them.")
			.M(S.PowerOf(Ra), 30)
			.Grant(P("g_dawnbreaker", "Dawnbreaker", Ra, On("event.kill"), 0.5f, "Kills burst with light.",
				c => c.Nova(c.TargetPos, 1.6f, Ra, 12f, t => c.Status(t, "dazzled", 2))));

		G("croupier_cane", "The Croupier's Cane", GearSlot.Weapon, Legendary, Ar, "+40 Luck, +10 Power. Crits roll the dice: two stacks of a random elemental status.")
			.M(S.Luck, 40).M(S.Power, 10)
			.Grant(P("g_cane", "Roll the Dice", Ar, On("event.crit"), 2f, "Crits apply a random elemental status.",
				c =>
				{
					if (c.Live is { } t)
					{
						string id = _elementalStatuses[c.W.Rng.Next(_elementalStatuses.Length)];
						c.Status(t, id, 2);
						c.W.Fx.Text(t.WPos, "dice: " + StatusLibrary.Get(id).Name, new Color("ffd700"), 13);
					}
				}));
	}

	private static void Offhands()
	{
		G("buckler", "Buckler", GearSlot.Offhand, Common, Ph, "+20 Armor.").M(S.Armor, 20);

		G("tome_embers", "Tome of Embers", GearSlot.Offhand, Uncommon, Fi, "+10 Fire Power, +20 Status Potency.")
			.M(S.PowerOf(Fi), 10).M(S.StatusPotency, 20);

		G("orb_tides", "Orb of Tides", GearSlot.Offhand, Rare, Co, "+15 Cold Power. Every 9s, floods the ground under the nearest enemy and soaks it.")
			.M(S.PowerOf(Co), 15)
			.Grant(AutoId(P("g_tides", "Rising Tide", Co, Auto, 9f, "Floods the nearest enemy.",
				c =>
				{
					if (c.Nearest(7f) is { } t)
					{
						c.Surface(t.WPos, 1.4f, SurfaceType.Water, 8f);
						c.Status(t, "wet");
						c.W.Fx.Burst(t.WPos, 1.4f, new Color("4aa8ff"));
					}
				}), 7f));

		G("lightning_rod", "Lightning Rod", GearSlot.Offhand, Rare, Li, "When you are Shocked, ground it: lose the Shock and gain 3 Static Charge.")
			.Grant(P("g_rod", "Grounding", Li, Gain("shocked"), 2f, "Turns Shocked into Static Charge.",
				c => { Combat.RemoveStatus(c.Caster, "shocked"); c.Self("charge", 3); }));

		G("vial_bandolier", "Vial Bandolier", GearSlot.Offhand, Uncommon, Po, "At the start of each round, coat your weapon with a random element.")
			.Grant(P("g_bandolier", "Field Alchemy", Po, On("event.round.start"), 1f, "Random weapon coating each round.",
				c => c.Self(_coatings[c.W.Rng.Next(_coatings.Length)])));

		G("mirror_shield", "Mirror Shield", GearSlot.Offhand, Epic, Ra, "+10% Dodge. When you dodge, the attacker takes 20 Radiant and is Blinded.")
			.M(S.Dodge, 10)
			.Grant(P("g_mirror", "Mirror", Ra, On("event.dodge"), 0.5f, "Dodges reflect light.",
				c => { if (c.Live is { } t) { c.Zap(t, Ra, 20f); c.Status(t, "blinded"); } }));
	}

	private static void Helms()
	{
		G("iron_cap", "Iron Cap", GearSlot.Helm, Common, Ph, "+15 Armor, +10 max health.").M(S.Armor, 15).M(S.MaxHealth, 10);

		G("circlet", "Circlet of Clarity", GearSlot.Helm, Uncommon, Ar, "+30 max Energy, +3 Energy regeneration, 5% shorter cooldowns.")
			.M(S.MaxEnergy, 30).M(S.EnergyRegen, 3).M(S.CooldownReduction, 5);

		G("crown_thorns", "Crown of Thorns", GearSlot.Helm, Rare, Ph, "+10 Thorns. Whoever hurts you starts Bleeding.")
			.M(S.Thorns, 10)
			.Grant(P("g_crown", "Thorns", Ph, On("event.damage.taken"), 2f, "Attackers Bleed.",
				c => { if (c.Live is { } t) { c.Status(t, "bleeding", 2); } }));

		G("hood_unseen", "Hood of the Unseen", GearSlot.Helm, Rare, Sh, "After a dash or blink you become Shrouded (your next hit crits).")
			.Grant(P("g_hood", "Unseen", Sh, CastTag("mobility"), 6f, "Dashing Shrouds you.", c => c.Self("shrouded")));

		G("frostcrown", "Frostcrown", GearSlot.Helm, Epic, Co, "+40 Cold resistance. When you are Chilled, throw it off as a nova: 6 Cold and 2 Chilled to enemies.")
			.M(S.ResistOf(Co), 40)
			.Grant(P("g_frostcrown", "Reflective Rime", Co, Gain("chilled"), 4f, "Reflects Chilled.",
				c =>
				{
					Combat.RemoveStatus(c.Caster, "chilled");
					c.Nova(c.Pos, 2.2f, Co, 6f, t => c.Status(t, "chilled", 2));
				}));
	}

	private static void Armors()
	{
		G("jerkin", "Leather Jerkin", GearSlot.Armor, Common, Ph, "+15 Armor, +5% move speed.").M(S.Armor, 15).M(S.MoveSpeed, 5);
		G("chainmail", "Chainmail", GearSlot.Armor, Uncommon, Ph, "+40 Armor, -5% move speed.").M(S.Armor, 40).M(S.MoveSpeed, -5);

		G("emberweave", "Emberweave Robe", GearSlot.Armor, Rare, Fi, "+50 Fire resistance. While you are Burning you gain Heat every second and mend 1 health.")
			.M(S.ResistOf(Fi), 50)
			.Grant(Sustained(P("g_emberweave", "Emberweave", Fi, While("burning"), 0f, "Burning feeds you Heat."), 1f,
				c => c.Self("heat", 3),
				c => { c.Self("heat"); Combat.Heal(c.Caster, 1f, quiet: true); }));

		G("stormplate", "Stormplate", GearSlot.Armor, Rare, Li, "+40 Lightning resistance. While you are Wet you are a live wire: each second, zap the nearest enemy for 8.")
			.M(S.ResistOf(Li), 40)
			.Grant(Sustained(P("g_stormplate", "Live Wire", Li, While("wet"), 0f, "Being Wet zaps enemies."), 1f,
				null,
				c => { if (c.Nearest(6f) is { } t) { c.Zap(t, Li, 8f); } }));

		G("toxin_hide", "Toxin-Laced Hide", GearSlot.Armor, Uncommon, Po, "+50 Poison resistance. While you are Poisoned, enemies near you are Poisoned each second.")
			.M(S.ResistOf(Po), 50)
			.Grant(Sustained(P("g_hide", "Contagion", Po, While("poisoned"), 0f, "Shares your Poison."), 1f,
				null,
				c => { foreach (Actor e in c.Enemies(c.Pos, 2.5f)) { c.Status(e, "poisoned"); } }));

		G("void_robe", "Robe of the Void", GearSlot.Armor, Epic, Sh, "+15 Shadow and Arcane Power. When you are Hexed, pass it to the nearest enemy and Mark it.")
			.M(S.PowerOf(Sh), 15).M(S.PowerOf(Ar), 15)
			.Grant(P("g_void", "Return to Sender", Sh, Gain("hexed"), 1f, "Reflects Hexed.",
				c =>
				{
					Combat.RemoveStatus(c.Caster, "hexed");

					if (c.Nearest(8f) is { } t)
					{
						c.W.Fx.Bolt(c.Pos, t.WPos, El.Col(Sh));
						c.Status(t, "hexed");
						c.Status(t, "marked");
					}
				}));

		G("gamblers_vest", "Gambler's Vest", GearSlot.Armor, Legendary, Ra, "+25 Luck. When you take damage, flip a coin: heads heals you for 15 and makes you Lucky.")
			.M(S.Luck, 25)
			.Grant(P("g_vest", "Coin Flip", Ra, On("event.damage.taken"), 6f, "Heads you heal.",
				c =>
				{
					if (c.W.Rng.Next(2) == 0)
					{
						c.W.Fx.Callout(c.Pos, "HEADS", new Color("ffd700"));
						c.Heal(15f);
						c.Self("lucky");
					}
					else
					{
						c.W.Fx.Text(c.Pos, "tails", new Color("b0b0b0"), 13);
					}
				}));
	}

	private static void Gloves()
	{
		G("brawler_wraps", "Brawler Wraps", GearSlot.Gloves, Common, Ph, "+8 Physical Power, +3% crit.").M(S.PowerOf(Ph), 8).M(S.CritChance, 3);

		G("pyro_grips", "Pyromancer's Grips", GearSlot.Gloves, Uncommon, Fi, "After you cast a Fire ability, your weapon ignites (Flame Coating).")
			.Grant(P("g_grips", "Kindled Hands", Fi, CastSchool(Fi), 5f, "Fire casts ignite your weapon.", c => c.Self("coat_fire")));

		G("stormgrips", "Stormgrips", GearSlot.Gloves, Uncommon, Li, "Critical hits grant 2 Static Charge.")
			.Grant(P("g_stormgrips", "Stormgrips", Li, On("event.crit"), 1f, "Crits build Static Charge.", c => c.Self("charge", 2)));

		G("surgeon_gloves", "Surgeon's Gloves", GearSlot.Gloves, Rare, Ph, "+8% crit. Crits cause 2 Bleeding and Mark the target.")
			.M(S.CritChance, 8)
			.Grant(P("g_surgeon", "Precise Cuts", Ph, On("event.crit"), 2f, "Crits Bleed and Mark.",
				c => { if (c.Live is { } t) { c.Status(t, "bleeding", 2); c.Status(t, "marked"); } }));

		G("alchemist_gloves", "Alchemist's Gloves", GearSlot.Gloves, Rare, Po, "+15 Status Potency. Whenever you Oil an enemy, it is also Corroded.")
			.M(S.StatusPotency, 15)
			.Grant(P("g_alch", "Solvent", Po, On("event.status.applied.oiled"), 1f, "Oil also Corrodes.",
				c => { if (c.Live is { } t) { c.Status(t, "corroded"); } }));
	}

	private static void Boots()
	{
		G("traveler_boots", "Traveler's Boots", GearSlot.Boots, Common, Ph, "+10% move speed.").M(S.MoveSpeed, 10);
		G("featherfall", "Featherfall Boots", GearSlot.Boots, Uncommon, Ph, "+8% Dodge, +6% move speed.").M(S.Dodge, 8).M(S.MoveSpeed, 6);

		G("lake_skates", "Skates of the Frozen Lake", GearSlot.Boots, Uncommon, Co, "+8% move speed. Chilled enemies nearby give you Momentum.")
			.M(S.MoveSpeed, 8)
			.Grant(P("g_skates", "Glide", Co, Nearby("status.chilled"), 2f, "Chilled enemies feed Momentum.", c => c.Self("momentum")));

		G("tide_boots", "Boots of the Tide", GearSlot.Boots, Uncommon, Co, "Dashing leaves a pool of water behind and soaks enemies there.")
			.Grant(P("g_tideboots", "Wake", Co, CastTag("mobility"), 1f, "Dashes leave water.",
				c =>
				{
					c.Surface(c.Pos, 1.4f, SurfaceType.Water, 8f);
					foreach (Actor e in c.Enemies(c.Pos, 1.6f)) { c.Status(e, "wet"); }
				}));

		G("wildfire_treads", "Wildfire Treads", GearSlot.Boots, Rare, Fi, "Dashing leaves fire where you stood and Burns enemies there.")
			.Grant(P("g_treads", "Scorched Steps", Fi, CastTag("mobility"), 1f, "Dashes leave fire.",
				c =>
				{
					c.Surface(c.Pos, 1.0f, SurfaceType.Fire, 3f);
					foreach (Actor e in c.Enemies(c.Pos, 1.5f)) { c.Status(e, "burning"); }
				}));

		G("stormstriders", "Stormstriders", GearSlot.Boots, Rare, Li, "You land from a dash with a crack of lightning: 10 Lightning and Shocked around you.")
			.Grant(P("g_striders", "Thunder Landing", Li, CastTag("mobility"), 1f, "Dashes end in lightning.",
				c => c.Delay(0.3f, () => c.Nova(c.Pos, 1.8f, Li, 10f, t => c.Status(t, "shocked")))));
	}

	private static void Amulets()
	{
		G("vitality", "Amulet of Vitality", GearSlot.Amulet, Common, Ph, "+30 max health, +1 health regeneration.").M(S.MaxHealth, 30).M(S.HealthRegen, 1);

		G("antivenom", "Periapt of Antivenom", GearSlot.Amulet, Uncommon, Po, "+30 Poison resistance. You cannot be Poisoned.")
			.M(S.ResistOf(Po), 30).Tag("immune.poisoned");

		G("salamander_scale", "Salamander Scale", GearSlot.Amulet, Uncommon, Fi, "+20 Fire resistance. You cannot be set Burning.")
			.M(S.ResistOf(Fi), 20).Tag("immune.burning");

		G("hunters_charm", "Hunter's Charm", GearSlot.Amulet, Uncommon, Ph, "Every 8s, Marks the nearest enemy (+25% damage taken).")
			.Grant(AutoId(P("g_hunter", "Hunter's Mark", Ph, Auto, 8f, "Marks the nearest enemy.",
				c => { if (c.Nearest(8f) is { } t) { c.Status(t, "marked"); } }), 8f));

		G("pyre_pendant", "Pendant of the Pyre", GearSlot.Amulet, Rare, Fi, "When a Burning enemy dies you gain 2 Heat and 3 health.")
			.Grant(Conditional(P("g_pyre", "Pyre", Fi, On("event.kill"), 0.5f, "Burning kills feed you.",
				c => { c.Self("heat", 2); c.Heal(3f); }), c => c.Target is { } v && v.DeathStacks.ContainsKey("burning")));

		G("storm_heart", "Storm Heart", GearSlot.Amulet, Epic, Li, "+15 Lightning Power. You start every round with 5 Static Charge.")
			.M(S.PowerOf(Li), 15)
			.Grant(P("g_heart", "Storm Heart", Li, On("event.round.start"), 1f, "Start rounds fully charged.", c => c.Self("charge", 5)));

		G("echo_talisman", "Talisman of Echoes", GearSlot.Amulet, Legendary, Ar, "Cooldowns are 20% shorter. +15 Luck.")
			.M(S.CooldownReduction, 20).M(S.Luck, 15);
	}

	private static void Rings()
	{
		G("band_flames", "Band of Flames", GearSlot.Ring, Common, Fi, "+10 Fire Power.").M(S.PowerOf(Fi), 10);
		G("band_frost", "Band of Frost", GearSlot.Ring, Common, Co, "+10 Cold Power.").M(S.PowerOf(Co), 10);
		G("band_storms", "Band of Storms", GearSlot.Ring, Common, Li, "+10 Lightning Power.").M(S.PowerOf(Li), 10);
		G("band_venom", "Band of Venom", GearSlot.Ring, Common, Po, "+10 Poison Power.").M(S.PowerOf(Po), 10);
		G("leech_ring", "Ring of the Leech", GearSlot.Ring, Uncommon, Sh, "+5% lifesteal.").M(S.Lifesteal, 5);
		G("alacrity_loop", "Loop of Alacrity", GearSlot.Ring, Uncommon, Ar, "Cooldowns are 10% shorter.").M(S.CooldownReduction, 10);

		G("bloodstone", "Bloodstone Ring", GearSlot.Ring, Uncommon, Ph, "Whenever you cause Bleeding, heal 2.")
			.Grant(P("g_bloodstone", "Bloodstone", Ph, On("event.status.applied.bleeding"), 1f, "Bleeding heals you.", c => c.Heal(2f)));

		G("conductor_ring", "Ring of the Conductor", GearSlot.Ring, Rare, Li, "Enemies you Conduct through are Marked.")
			.Grant(P("g_cring", "Conductor", Li, On("event.reaction.conduct"), 1f, "Conduct Marks.",
				c => { if (c.Live is { } t) { c.Status(t, "marked"); } }));

		G("winters_bite", "Ring of Winter's Bite", GearSlot.Ring, Rare, Co, "When you Flash Freeze an enemy it takes 15 Cold and turns Brittle.")
			.Grant(P("g_wbite", "Winter's Bite", Co, On("event.reaction.flashfreeze"), 1f, "Flash Freeze bites harder.",
				c => { if (c.Live is { } t) { c.Hit(t, Co, 15f, Dmg.NoReact); c.Status(t, "brittle"); } }));

		G("wrath_signet", "Signet of Wrath", GearSlot.Ring, Rare, Ph, "While you are Enraged, you gain Fury every half second.")
			.Grant(Sustained(P("g_wrath", "Wrath", Ph, While("enraged"), 0f, "Rage feeds Fury."), 0.5f, null, c => c.Self("fury")));

		G("jackpot_ring", "Ring of Jackpots", GearSlot.Ring, Epic, Ra, "+30 Luck. Critical hits make you Lucky.")
			.M(S.Luck, 30)
			.Grant(P("g_jackpot", "Hot Streak", Ra, On("event.crit"), 4f, "Crits make you Lucky.", c => c.Self("lucky")));

		G("entropy_ring", "Ring of Entropy", GearSlot.Ring, Epic, Ar, "Every reaction you cause also inflicts a random curse: Weakened, Exposed, Slowed or Marked.")
			.Grant(P("g_entropy", "Entropy", Ar, On("event.reaction"), 1.5f, "Reactions curse.",
				c => { if (c.Live is { } t) { c.Status(t, _entropy[c.W.Rng.Next(_entropy.Length)]); } }));
	}

	private static string AutoId(string id, float range)
	{
		AbilityLibrary.Get(id).Rng(range);
		return id;
	}

	private static string Sustained(string id, float every, System.Action<Ctx>? begin, System.Action<Ctx>? pulse)
	{
		AbilityLibrary.Get(id).Sustain(every, begin, pulse);
		return id;
	}

	private static string Conditional(string id, System.Func<Ctx, bool> when)
	{
		AbilityLibrary.Get(id).When(when);
		return id;
	}

	public static void Build()
	{
		foreach (GearDef g in Defs.Values)
		{
			g.GrantedDefs = [.. g.Grants.Select(AbilityLibrary.Get)];
			var components = new List<IEffectComponent>();

			if (g.GrantedDefs.Length > 0)
			{
				components.Add(new GrantAbilityEffectComponent(
				[
					.. g.GrantedDefs.Select(d => new GrantAbilityConfig(
						d.Data,
						new ScalableInt(1),
						AbilityDeactivationPolicy.CancelImmediately,
						AbilityDeactivationPolicy.CancelImmediately,
						LevelOverridePolicy: LevelComparison.None)),
				]));
			}

			if (g.GrantsTags.Count > 0)
			{
				components.Add(new ModifierTagsEffectComponent(T.Set([.. g.GrantsTags])));
			}

			g.Data = new EffectData(
				"Gear: " + g.Name,
				new DurationData(DurationType.Infinite),
				modifiers: [.. g.Mods.Select(m => AbilityLibrary.ToModifier(m))],
				effectComponents: [.. components]);
		}
	}
}

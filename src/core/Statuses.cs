using System;
using System.Collections.Generic;
using System.Linq;
using Gamesmiths.Forge.Core;
using Gamesmiths.Forge.Cues;
using Gamesmiths.Forge.Effects;
using Gamesmiths.Forge.Effects.Calculator;
using Gamesmiths.Forge.Effects.Components;
using Gamesmiths.Forge.Effects.Duration;
using Gamesmiths.Forge.Effects.Magnitudes;
using Gamesmiths.Forge.Effects.Modifiers;
using Gamesmiths.Forge.Effects.Periodic;
using Gamesmiths.Forge.Effects.Stacking;
using Gamesmiths.Forge.Tags;
using Godot;

namespace Slotforge;

/// <summary>
/// One status effect, described as data. <see cref="StatusLibrary.Build"/> turns each into a Forge EffectData:
/// duration + stacking rules, stat modifiers, a periodic damage execution, granted tags, tag-based immunity, removal
/// of opposing statuses, stack thresholds that roll over into another status, and events for abilities to trigger on.
/// </summary>
public sealed class StatusDef
{
	public string Id = string.Empty;
	public string Name = string.Empty;
	public string Desc = string.Empty;
	public string Glyph = "?";
	public Color Color = Colors.White;
	public bool Debuff;
	public float Duration = 5f;
	public int Max = 1;
	public bool LoseOneOnExpire;
	public Element DotElement;
	public float Dot;
	public float Hot;
	public float Period = 0.5f;
	public List<Mod> Mods = [];
	public List<string> States = [];
	public List<string> BlockedBy = [];
	public List<string> Removes = [];
	public (int Stacks, string Into)? Threshold;
	public List<string> ExpireInto = [];
	public (int Stacks, Action<Actor, Actor?> Fx)? AtStacks;
	public Action<Actor, Actor?>? OnExpire;

	public EffectData Data;
	public Tag Tag;
	public bool Built;

	public StatusDef M(string attr, float value, bool percent = false)
	{
		Mods.Add(new Mod(attr, value, percent));
		return this;
	}

	public StatusDef State(params string[] tags)
	{
		States.AddRange(tags);
		return this;
	}

	public StatusDef Block(params string[] ids)
	{
		BlockedBy.AddRange(ids);
		return this;
	}

	public StatusDef Rem(params string[] ids)
	{
		Removes.AddRange(ids);
		return this;
	}

	public StatusDef Dmg(Element e, float perStack, float period = 0.5f)
	{
		DotElement = e;
		Dot = perStack;
		Period = period;
		return this;
	}

	public StatusDef Heal(float perStack)
	{
		Hot = perStack;
		return this;
	}

	public StatusDef At(int stacks, string into)
	{
		Threshold = (stacks, into);
		return this;
	}

	public StatusDef AtGame(int stacks, Action<Actor, Actor?> fx)
	{
		AtStacks = (stacks, fx);
		return this;
	}

	public StatusDef Into(params string[] ids)
	{
		ExpireInto.AddRange(ids);
		return this;
	}

	public StatusDef Expire(Action<Actor, Actor?> fx)
	{
		OnExpire = fx;
		return this;
	}

	public StatusDef Decay()
	{
		LoseOneOnExpire = true;
		return this;
	}
}

/// <summary>Deals a status's periodic damage through the same mitigation rules as direct hits.</summary>
public sealed class DotExecution(StatusDef def) : CustomExecution
{
	public override ModifierEvaluatedData[] EvaluateExecution(
		Effect effect, IForgeEntity target, EffectEvaluatedData? effectEvaluatedData)
	{
		if (target is not Actor victim || victim.Dead)
		{
			return [];
		}

		var source = effect.Ownership.Owner as Actor;
		int stacks = Math.Max(1, effectEvaluatedData?.Stack ?? 1);
		float amount = def.Dot * stacks;

		if (source is not null && !source.Dead)
		{
			amount *= source.Stat(S.StatusPotency) / 100f;
			amount *= source.Stat(S.PowerOf(def.DotElement)) / 100f;
		}
		else
		{
			// Unowned hazards (a dead slime's cloud, the braziers) tick at half strength.
			amount *= 0.5f;
		}

		float mult = Combat.TargetMultiplier(victim, def.DotElement);
		int final = Math.Max(1, (int)MathF.Round(amount * mult));
		int ward = victim.Stat(S.Ward);
		int absorbed = Math.Min(ward, final);
		int loss = final - absorbed;

		Combat.NoteDot(victim, source, def, final, loss);

		var result = new List<ModifierEvaluatedData>(2);

		if (loss > 0)
		{
			result.Add(new ModifierEvaluatedData(victim.Attributes[S.Health], ModifierOperation.FlatBonus, -loss));
		}

		if (absorbed > 0)
		{
			result.Add(new ModifierEvaluatedData(victim.Attributes[S.Ward], ModifierOperation.FlatBonus, -absorbed));
		}

		return [.. result];
	}
}

/// <summary>Routes a status's Forge cue to the actor so it can show a popup and update its look.</summary>
public sealed class StatusCueHandler(StatusDef def) : ICueHandler
{
	public void OnApply(IForgeEntity? target, CueParameters? parameters)
	{
		(target as Actor)?.OnStatusCue(def, true);
	}

	public void OnExecute(IForgeEntity? target, CueParameters? parameters)
	{
	}

	public void OnUpdate(IForgeEntity? target, CueParameters? parameters)
	{
	}

	public void OnRemove(IForgeEntity? target, bool interrupted)
	{
		(target as Actor)?.OnStatusCue(def, false);
	}
}

public static class StatusLibrary
{
	public static readonly Dictionary<string, StatusDef> Defs = [];
	public static readonly Dictionary<string, StatusDef> ByEffectName = [];

	public static StatusDef Get(string id) => Defs[id];

	private static StatusDef Add(
		string id, string name, string glyph, string color, bool debuff, float duration, int max, string desc)
	{
		var d = new StatusDef
		{
			Id = id, Name = name, Glyph = glyph, Color = new Color(color), Debuff = debuff, Duration = duration,
			Max = max, Desc = desc,
		};
		Defs.Add(id, d);
		return d;
	}

	private static StatusDef Debuff(string id, string name, string glyph, string color, float dur, int max, string desc)
		=> Add(id, name, glyph, color, true, dur, max, desc);

	private static StatusDef Buff(string id, string name, string glyph, string color, float dur, int max, string desc)
		=> Add(id, name, glyph, color, false, dur, max, desc);

	/// <summary>Pure data. Safe to call before Forge's tag manager exists.</summary>
	public static void Define()
	{
		if (Defs.Count > 0)
		{
			return;
		}

		// ---- Elemental afflictions ----------------------------------------------------------------------------
		Debuff("burning", "Burning", "Bu", "ff7a2e", 4f, 5, "Fire damage every 0.5s per stack. Doused by Wet, melts Chilled. Ignites Oiled.")
			.Dmg(Element.Fire, 3f).Block("wet", "frozen").Rem("chilled");
		Debuff("wet", "Wet", "We", "4aa8ff", 8f, 1, "Lightning +50% and Cold +25% damage taken, Fire -40%. Cold freezes it solid; Lightning conducts through it.")
			.Rem("burning", "oiled");
		Debuff("chilled", "Chilled", "Ch", "9fe0ff", 5f, 4, "-12% move speed per stack. At 4 stacks the target becomes Frozen.")
			.M(S.MoveSpeed, -12).Block("frozen").Rem("burning").At(4, "frozen");
		Debuff("frozen", "Frozen", "Fr", "d6f4ff", 3f, 1, "Cannot act. Physical hits Shatter it for double damage. Thaws into Wet.")
			.State(T.Incapacitated).M(S.Armor, 40).Rem("chilled", "burning", "wet", "shocked").Into("wet", "steadfast");
		Debuff("shocked", "Shocked", "Sh", "ffe94a", 4f, 3, "Lightning damage over time. At 3 stacks the target is Stunned.")
			.Dmg(Element.Lightning, 1.5f).At(3, "stunned");
		Debuff("electrified", "Electrified", "El", "fff7a0", 1.6f, 1, "Stunned by current running through water, taking Lightning damage.")
			.State(T.Incapacitated).Dmg(Element.Lightning, 4f).Rem("wet").Into("steadfast");
		Debuff("poisoned", "Poisoned", "Po", "8fdc4a", 5f, 10, "Poison damage per stack. Stacks fall off one at a time. Fire detonates 3+ stacks.")
			.Dmg(Element.Poison, 1f).Decay();
		Debuff("oiled", "Oiled", "Oi", "8a6a3a", 10f, 1, "-20% move speed, +50% Fire damage taken. Any Fire hit causes a Conflagration.")
			.M(S.MoveSpeed, -20);
		Debuff("bleeding", "Bleeding", "Bl", "d83a3a", 5f, 8, "Physical damage per stack. Poison turns it Septic; Fire cauterizes it.")
			.Dmg(Element.Physical, 2f);
		Debuff("corroded", "Corroded", "Co", "b6d43a", 8f, 3, "-15 Armor and -10 Physical resistance per stack.")
			.M(S.Armor, -15).M(S.ResistOf(Element.Physical), -10);
		Debuff("blinded", "Blinded", "Bd", "c8c8c8", 3f, 1, "Attacks miss 60% of the time.")
			.State(T.BlindedState);
		Debuff("brittle", "Brittle", "Br", "bfe8ff", 6f, 1, "The next Physical hit is a guaranteed critical.");

		// ---- Curses and control -------------------------------------------------------------------------------
		Debuff("dazzled", "Dazzled", "Dz", "fff2b0", 6f, 10, "-4 Power per stack. Shadow damage consumes it in an Eclipse.")
			.M(S.Power, -4);
		Debuff("marked", "Marked", "Mk", "ff5a5a", 8f, 1, "+25% damage taken from all sources.")
			.M(S.DamageTaken, 25);
		Debuff("hexed", "Hexed", "Hx", "a57bf0", 8f, 1, "-20 Power. Spreads to nearby enemies on death. Radiant damage Purges it.")
			.M(S.Power, -20);
		Debuff("doomed", "Doomed", "Dm", "7a3ad8", 4f, 1, "When it runs out, the target takes heavy Shadow damage.")
			.Expire((victim, src) => Combat.Doom(victim, src));
		Debuff("weakened", "Weakened", "Wk", "9a8a7a", 6f, 1, "-30 Power.")
			.M(S.Power, -30);

		StatusDef exposed = Debuff("exposed", "Exposed", "Ex", "ffb0e0", 6f, 1, "-30 to every resistance.");
		foreach (Element e in El.All)
		{
			exposed.M(S.ResistOf(e), -30);
		}

		Debuff("stunned", "Stunned", "St", "ffd24a", 1.5f, 1, "Cannot act.").State(T.Incapacitated).Into("steadfast");
		Debuff("prone", "Prone", "Pr", "c0a080", 1.0f, 1, "Knocked down. Cannot act.").State(T.Incapacitated).Into("steadfast");
		Debuff("rooted", "Rooted", "Ro", "6aa84f", 2.5f, 1, "Cannot move.").State(T.Rooted);
		Debuff("silenced", "Silenced", "Si", "b0b0ff", 4f, 1, "Cannot cast spells.").State(T.Silenced);
		Debuff("feared", "Feared", "Fe", "8060c0", 3f, 1, "Flees in terror.").State(T.Feared);
		Debuff("charmed", "Charmed", "Cm", "ff8ad0", 5f, 1, "Fights for the other side.").State(T.Charmed);
		Debuff("slowed", "Slowed", "Sl", "88a0c0", 4f, 1, "-40% move speed.").M(S.MoveSpeed, -40);
		Debuff("unstable", "Unstable", "Un", "ff6ad5", 6f, 5, "Arcane build-up. At 5 stacks it detonates.")
			.AtGame(5, (victim, src) => Combat.Detonation(victim, src));
		Debuff("resonance", "Resonance", "Rs", "e0d0ff", 6f, 5, "At 5 stacks a Thunderclap knocks the target Prone.")
			.AtGame(5, (victim, src) => Combat.Thunderclap(victim, src));
		Debuff("lethargic", "Lethargic", "Le", "808890", 2.5f, 1, "The crash after Haste: -30% move speed, slower cooldowns.")
			.M(S.MoveSpeed, -30).M(S.CooldownReduction, -20);

		// ---- Boons and build-up resources ---------------------------------------------------------------------
		Buff("heat", "Heat", "He", "ff9a3a", 6f, 10, "+6 Fire Power per stack.")
			.M(S.PowerOf(Element.Fire), 6);
		Buff("charge", "Static Charge", "SC", "ffe94a", 8f, 5, "+3 Lightning Power per stack. At 5 stacks your next hit Discharges chain lightning.")
			.M(S.PowerOf(Element.Lightning), 3);
		Buff("momentum", "Momentum", "Mo", "9fffd0", 5f, 5, "+8% move speed per stack.")
			.M(S.MoveSpeed, 8);
		Buff("fury", "Fury", "Fu", "ff5a3a", 6f, 7, "+6 Physical Power per stack.")
			.M(S.PowerOf(Element.Physical), 6);
		Buff("focus", "Focus", "Fo", "c0a0ff", 10f, 8, "+4 Power per stack. Lose 2 stacks when hit.")
			.M(S.Power, 4);
		Buff("blessed", "Blessed", "Be", "fff2b0", 8f, 1, "+15% crit chance and health regeneration.")
			.M(S.CritChance, 15).M(S.HealthRegen, 3);
		Buff("regen", "Regeneration", "Rg", "6aff8a", 6f, 3, "Heals every 0.5s per stack.")
			.Heal(2f);
		Buff("hasted", "Hasted", "Ha", "ffd0a0", 5f, 1, "+30% move speed, faster cooldowns. Ends in Lethargic.")
			.M(S.MoveSpeed, 30).M(S.CooldownReduction, 25).Into("lethargic");
		Buff("enraged", "Enraged", "En", "ff3a3a", 6f, 1, "+40 Power, but +20% damage taken.")
			.M(S.Power, 40).M(S.DamageTaken, 20);
		Buff("shrouded", "Shrouded", "Sd", "6a5a9a", 3f, 1, "Unseen. Your next hit is a guaranteed critical.")
			.State(T.Invisible);
		Buff("stoneskin", "Stoneskin", "Sk", "b0a090", 8f, 1, "+60 Armor, -10% move speed.")
			.M(S.Armor, 60).M(S.MoveSpeed, -10);
		Buff("thorned", "Thorned", "Th", "7ac06a", 8f, 1, "Attackers take 8 damage.")
			.M(S.Thorns, 8);
		Buff("bloodlust", "Bloodlust", "Bt", "c02a4a", 6f, 3, "+5% lifesteal per stack.")
			.M(S.Lifesteal, 5);
		Buff("warded", "Warded", "Wa", "a0e0ff", 5f, 1, "-25% damage taken.")
			.M(S.DamageTaken, -25);
		Buff("inspired", "Inspired", "In", "ffe0a0", 8f, 1, "+4 Energy regeneration, faster cooldowns.")
			.M(S.EnergyRegen, 4).M(S.CooldownReduction, 10);
		Buff("lucky", "Lucky", "Lu", "ffd700", 10f, 1, "+25 Luck and +10% crit chance.")
			.M(S.Luck, 25).M(S.CritChance, 10);

		// Anyone who sits out a stun, freeze or knockdown shrugs off the next one for a moment: no stun-locks, on
		// either side. Breaking the effect early (Shatter, say) skips this.
		Buff("steadfast", "Steadfast", "Sf", "e8e0c8", 2.5f, 1, "Briefly immune to Stunned, Frozen, Prone and Electrified.")
			.State("immune.stunned", "immune.frozen", "immune.prone", "immune.electrified");

		// Weapon coatings: every Physical hit also deals the coating's element and applies its status.
		Buff("coat_fire", "Flame Coating", "Cf", "ff7a2e", 10f, 1, "Physical hits also Burn.").Rem("coat_cold", "coat_poison", "coat_lightning");
		Buff("coat_cold", "Frost Coating", "Cc", "7fd4ff", 10f, 1, "Physical hits also Chill.").Rem("coat_fire", "coat_poison", "coat_lightning");
		Buff("coat_poison", "Venom Coating", "Cp", "8fdc4a", 10f, 1, "Physical hits also Poison.").Rem("coat_fire", "coat_cold", "coat_lightning");
		Buff("coat_lightning", "Storm Coating", "Cl", "ffe94a", 10f, 1, "Physical hits also Shock.").Rem("coat_fire", "coat_cold", "coat_poison");
	}

	/// <summary>Builds the Forge EffectData for every status. Needs Forge's managers.</summary>
	public static void Build()
	{
		ByEffectName.Clear();

		foreach (StatusDef d in Defs.Values)
		{
			d.Built = false;
		}

		foreach (StatusDef d in Defs.Values)
		{
			BuildOne(d);
		}

		foreach (StatusDef d in Defs.Values)
		{
			ForgeManagers().CuesManager.RegisterCue(T.Get("cue.status." + d.Id), new StatusCueHandler(d));
		}
	}

	private static Gamesmiths.Forge.Godot.Core.ForgeManagers ForgeManagers() => Gamesmiths.Forge.Godot.Core.ForgeManagers.Instance;

	private static void BuildOne(StatusDef d)
	{
		if (d.Built)
		{
			return;
		}

		d.Built = true;
		d.Tag = T.Get(T.Status(d.Id));
		bool periodic = d.Dot > 0f || d.Hot > 0f;

		var components = new List<IEffectComponent>();

		// Tags granted while active: the status tag itself plus any behavioural state.
		var granted = new List<string> { T.Status(d.Id) };
		granted.AddRange(d.States);
		components.Add(new ModifierTagsEffectComponent(T.Set([.. granted])));

		// Immunity and opposing statuses block application.
		var ignore = new List<string> { "immune." + d.Id };
		ignore.AddRange(d.BlockedBy.Select(T.Status));
		components.Add(new TargetTagRequirementsEffectComponent(
			applicationTagRequirements: new TagRequirements(IgnoreTags: T.Set([.. ignore]))));

		// Opposing statuses are stripped on application. (Forge does not allow this component on periodic effects, so
		// for those Combat.ApplyStatus does the same removal by hand.)
		if (d.Removes.Count > 0 && !periodic)
		{
			components.Add(new RemoveOtherEffectComponent(
			[
				new EffectQuery(GrantedTagQuery: TagQuery.MakeQueryMatchAnyTags(
					T.Set([.. d.Removes.Select(T.Status)]))),
			]));
		}

		// Stack threshold rolls over into another status (Chilled x4 -> Frozen).
		if (d.Threshold is { } th)
		{
			StatusDef into = Defs[th.Into];
			BuildOne(into);
			components.Add(new StackThresholdEffectComponent(th.Stacks, [new ConditionalEffect(into.Data)]));
		}

		// Natural expiry rolls into another status (Hasted -> Lethargic, Frozen -> Wet).
		if (d.ExpireInto.Count > 0)
		{
			var next = new List<ConditionalEffect>();

			foreach (string id in d.ExpireInto)
			{
				StatusDef into = Defs[id];
				BuildOne(into);
				next.Add(new ConditionalEffect(into.Data));
			}

			components.Add(new AdditionalEffectsEffectComponent(onCompleteNormal: [.. next]));
		}

		// Events abilities can trigger from: "I gained X" on the target, "I applied X" on whoever applied it.
		components.Add(new RaiseEventEffectComponent(
			T.One("event.status.gained." + d.Id), EffectEventTrigger.Applied, raiseOn: [EffectApplicationTarget.Target]));
		components.Add(new RaiseEventEffectComponent(
			T.One("event.status.applied." + d.Id), EffectEventTrigger.Applied, raiseOn: [EffectApplicationTarget.Owner]));

		if (d.OnExpire is not null)
		{
			components.Add(new RaiseEventEffectComponent(
				T.One("event.status.expired." + d.Id),
				EffectEventTrigger.ExpiredNormally,
				raiseOn: [EffectApplicationTarget.Target]));
		}

		var modifiers = new List<Modifier>();

		foreach (Mod m in d.Mods)
		{
			modifiers.Add(new Modifier(
				m.Attr,
				m.Percent ? ModifierOperation.PercentBonus : ModifierOperation.FlatBonus,
				new ModifierMagnitude(MagnitudeCalculationType.ScalableFloat, new ScalableFloat(m.Value))));
		}

		if (d.Hot > 0f)
		{
			modifiers.Add(new Modifier(
				S.Health,
				ModifierOperation.FlatBonus,
				new ModifierMagnitude(MagnitudeCalculationType.ScalableFloat, new ScalableFloat(d.Hot))));
		}

		var stacking = new StackingData(
			StackLimit: new ScalableInt(d.Max),
			InitialStack: new ScalableInt(1),
			StackPolicy: StackPolicy.AggregateByTarget,
			StackLevelPolicy: StackLevelPolicy.SegregateLevels,
			MagnitudePolicy: StackMagnitudePolicy.Sum,
			OverflowPolicy: StackOverflowPolicy.AllowApplication,
			ExpirationPolicy: d.LoseOneOnExpire
				? StackExpirationPolicy.RemoveSingleStackAndRefreshDuration
				: StackExpirationPolicy.ClearEntireStack,
			OwnerDenialPolicy: StackOwnerDenialPolicy.AlwaysAllow,
			OwnerOverridePolicy: StackOwnerOverridePolicy.Override,
			OwnerOverrideStackCountPolicy: StackOwnerOverrideStackCountPolicy.IncreaseStacks,
			ApplicationRefreshPolicy: StackApplicationRefreshPolicy.RefreshOnSuccessfulApplication,
			ApplicationResetPeriodPolicy: periodic ? StackApplicationResetPeriodPolicy.NeverReset : null,
			ExecuteOnSuccessfulApplication: periodic ? false : null);

		d.Data = new EffectData(
			"Status: " + d.Name,
			new DurationData(
				DurationType.HasDuration,
				new ModifierMagnitude(MagnitudeCalculationType.ScalableFloat, new ScalableFloat(d.Duration))),
			modifiers: [.. modifiers],
			stackingData: stacking,
			periodicData: periodic
				? new PeriodicData(new ScalableFloat(d.Period), false, PeriodInhibitionRemovedPolicy.ResetPeriod)
				: null,
			effectComponents: [.. components],
			customExecutions: d.Dot > 0f ? [new DotExecution(d)] : null,
			cues: [new CueData(T.One("cue.status." + d.Id), 0, d.Max, CueMagnitudeType.StackCount)],
			effectTags: T.One(T.Status(d.Id)));

		ByEffectName[d.Data.Name] = d;
	}
}

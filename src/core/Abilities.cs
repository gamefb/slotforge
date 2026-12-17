using System;
using System.Collections.Generic;
using System.Linq;
using Gamesmiths.Forge.Abilities;
using Gamesmiths.Forge.Effects;
using Gamesmiths.Forge.Effects.Components;
using Gamesmiths.Forge.Effects.Duration;
using Gamesmiths.Forge.Effects.Magnitudes;
using Gamesmiths.Forge.Effects.Modifiers;
using Gamesmiths.Forge.Events;
using Gamesmiths.Forge.Tags;
using Godot;

namespace Slotforge;

public readonly record struct TriggerSpec(TriggerKind Kind, string Arg = "")
{
	public static TriggerSpec Press => new(TriggerKind.Button);

	public static TriggerSpec Auto => new(TriggerKind.Auto);

	public static TriggerSpec Passive => new(TriggerKind.Passive);

	public static TriggerSpec Ai => new(TriggerKind.Ai);

	public static TriggerSpec CastSchool(Element e) => new(TriggerKind.OnCast, "event.cast.school." + El.Key(e));

	public static TriggerSpec CastKind(string kind) => new(TriggerKind.OnCast, "event.cast.kind." + kind);

	public static TriggerSpec CastTag(string tag) => new(TriggerKind.OnCast, "event.cast.tag." + tag);

	public static TriggerSpec Gain(string status) => new(TriggerKind.OnStatusGain, status);

	public static TriggerSpec While(string status) => new(TriggerKind.WhileStatus, status);

	/// <summary>Takes a full tag key: "status.burning", "state.incapacitated"...</summary>
	public static TriggerSpec Nearby(string tagKey) => new(TriggerKind.NearbyEnemyStatus, tagKey);

	public static TriggerSpec On(string eventTag) => new(TriggerKind.OnEvent, eventTag);

	/// <summary>The Forge tag this trigger listens for, if it is tag or event driven.</summary>
	public string? TagKey => Kind switch
	{
		TriggerKind.OnCast or TriggerKind.OnEvent => Arg,
		TriggerKind.OnStatusGain => "event.status.gained." + Arg,
		TriggerKind.WhileStatus => T.Status(Arg),
		TriggerKind.NearbyEnemyStatus => T.Sense(Arg),
		_ => null,
	};

	public string Label()
	{
		switch (Kind)
		{
			case TriggerKind.Button: return "BUTTON";
			case TriggerKind.Auto: return "AUTOMATIC";
			case TriggerKind.Passive: return "PASSIVE";
			case TriggerKind.Ai: return "ENEMY";
			case TriggerKind.OnStatusGain: return "WHEN YOU GAIN " + StatusName(Arg);
			case TriggerKind.WhileStatus: return "WHILE YOU ARE " + StatusName(Arg);
			case TriggerKind.NearbyEnemyStatus: return "NEARBY ENEMY IS " + Pretty(Arg);
			case TriggerKind.OnCast: return "AFTER YOU CAST " + Pretty(Arg);
			default: return "ON " + Pretty(Arg);
		}
	}

	private static string StatusName(string id) =>
		StatusLibrary.Defs.TryGetValue(id, out StatusDef? d) ? d.Name.ToUpperInvariant() : id.ToUpperInvariant();

	private static string Pretty(string key)
	{
		string[] parts = key.Split('.');
		string last = parts[^1];

		if (key.StartsWith("status.", StringComparison.Ordinal))
		{
			return StatusName(last);
		}

		if (key.StartsWith("event.status.applied.", StringComparison.Ordinal))
		{
			return "YOU APPLY " + StatusName(last);
		}

		if (key.StartsWith("event.reaction.", StringComparison.Ordinal))
		{
			return Combat.ReactionInfo.TryGetValue(last, out var r) ? r.Name.ToUpperInvariant() + " REACTION" : "REACTION";
		}

		return key switch
		{
			"state.incapacitated" => "HELPLESS",
			"event.reaction" => "ANY REACTION",
			"event.kill" => "KILL",
			"event.crit" => "CRITICAL HIT",
			"event.dodge" => "DODGE",
			"event.round.start" => "ROUND START",
			"event.health.low" => "LOW HEALTH",
			"event.ward.broken" => "WARD BROKEN",
			"event.damage.taken" => "DAMAGE TAKEN",
			"event.damage.dealt" => "DAMAGE DEALT",
			"event.cast.kind.button" => "A BUTTON ABILITY",
			"event.cast.kind.auto" => "AN AUTOMATIC ABILITY",
			"event.cast.tag.mobility" => "A DASH OR BLINK",
			_ when key.StartsWith("event.cast.school.", StringComparison.Ordinal) => "A " + last.ToUpperInvariant() + " ABILITY",
			_ when key.StartsWith("event.damage.taken.", StringComparison.Ordinal) => last.ToUpperInvariant() + " DAMAGE TAKEN",
			_ when key.StartsWith("event.damage.dealt.", StringComparison.Ordinal) => last.ToUpperInvariant() + " DAMAGE DEALT",
			_ => last.ToUpperInvariant(),
		};
	}
}

/// <summary>An ability as data plus a small script. <see cref="AbilityLibrary.Build"/> wraps it in a Forge AbilityData.</summary>
public sealed class AbilityDef
{
	public string Id = string.Empty;
	public string Name = string.Empty;
	public string Desc = string.Empty;
	public string Glyph = "bolt";
	public string Pool = "player";
	public Element School;
	public Rarity Rarity;
	public TriggerSpec Trigger;
	public float Cooldown;
	public int Cost;
	public float Range = 7f;
	public float PulseEvery = 1f;
	public bool IgnoreCc;
	public bool Spell = true;
	public List<string> Tags = [];
	public List<Mod> PassiveMods = [];
	public Action<Ctx>? Cast;
	public Action<Ctx>? Begin;
	public Action<Ctx>? Pulse;
	public Action<Ctx>? End;
	public Func<Ctx, bool>? Condition;

	public AbilityData Data;
	public EffectData PassiveData;
	public TagContainer? CastEvent;

	public bool IsPassive => Trigger.Kind == TriggerKind.Passive;

	public AbilityDef G(string glyph)
	{
		Glyph = glyph;
		return this;
	}

	public AbilityDef Rng(float range)
	{
		Range = range;
		return this;
	}

	public AbilityDef Tag(params string[] tags)
	{
		Tags.AddRange(tags);
		return this;
	}

	public AbilityDef Mods(params Mod[] mods)
	{
		PassiveMods.AddRange(mods);
		return this;
	}

	/// <summary>Extra condition checked before the ability commits its cooldown.</summary>
	public AbilityDef When(Func<Ctx, bool> condition)
	{
		Condition = condition;
		return this;
	}

	public AbilityDef NoCc()
	{
		IgnoreCc = true;
		return this;
	}

	public AbilityDef Martial()
	{
		Spell = false;
		return this;
	}

	public AbilityDef Sustain(float every, Action<Ctx>? begin, Action<Ctx>? pulse, Action<Ctx>? end = null)
	{
		PulseEvery = every;
		Begin = begin;
		Pulse = pulse;
		End = end;
		return this;
	}
}

public sealed class Projectile
{
	public Vector2 Pos;
	public Vector2 Vel;
	public float Radius = 0.28f;
	public float Life = 1.6f;
	public int Pierce;
	public int TargetTeam;
	public Element El;
	public float Size = 5f;
	public bool Homing;
	public bool NoCollide;
	public Actor? HomingTarget;
	public Action<Actor>? OnHit;
	public Action<Vector2>? OnEnd;
	public float TickEvery;
	public float TickTimer;
	public Action<Vector2>? OnTick;
	public readonly HashSet<Actor> Hit = [];
	public readonly List<Vector2> Trail = [];
}

/// <summary>What an ability script gets to work with: who cast it, at what, and helpers for the common verbs.</summary>
public sealed class Ctx
{
	public AbilityDef Def = null!;
	public Actor Caster = null!;
	public Actor? Target;
	public int Level = 1;
	public float Magnitude;
	public Vector2 Aim = Vector2.Right;
	public Vector2 AimPoint;

	public World W => World.I;

	public float Scale => 1f + (0.3f * (Level - 1));

	public float Area => Caster.Stat(S.AreaSize) / 100f;

	public Vector2 Pos => Caster.WPos;

	public int EnemyTeam => Caster.Team == 0 ? 1 : 0;

	public Actor? Live => Target is { Dead: false } ? Target : null;

	public Vector2 TargetPos => Target?.WPos ?? AimPoint;

	public List<Actor> Enemies(Vector2 center, float radius) => W.ActorsIn(EnemyTeam, center, radius);

	public Actor? Nearest(float range, Func<Actor, bool>? pred = null, Vector2? from = null) =>
		W.Nearest(EnemyTeam, from ?? Pos, range, pred);

	public int Hit(Actor t, Element el, float dmg, Dmg flags = Dmg.None) =>
		Combat.Damage(Caster, t, dmg * Scale, el, flags);

	public bool Status(Actor t, string id, int stacks = 1) => Combat.ApplyStatus(Caster, t, id, stacks);

	public bool Self(string id, int stacks = 1) => Combat.ApplyStatus(Caster, Caster, id, stacks);

	public void Nova(Vector2 center, float radius, Element el, float dmg, Action<Actor>? each = null, bool touch = true)
	{
		radius *= Area;
		W.Fx.Ring(center, radius, El.Col(el));

		if (touch)
		{
			W.Surfaces.Touch(center, radius, el, Caster);
		}

		foreach (Actor e in Enemies(center, radius))
		{
			if (dmg > 0f)
			{
				Hit(e, el, dmg);
			}

			each?.Invoke(e);
		}
	}

	public void Cone(float range, float halfAngleDeg, Element el, float dmg, Action<Actor>? each = null)
	{
		float half = Mathf.DegToRad(halfAngleDeg);
		W.Fx.Cone(Pos, Aim, range, half, El.Col(el));

		foreach (Actor e in Enemies(Pos, range + 0.3f))
		{
			Vector2 d = e.WPos - Pos;

			if (d.Length() < 0.7f || MathF.Abs(Aim.AngleTo(d)) <= half)
			{
				Hit(e, el, dmg);
				each?.Invoke(e);
			}
		}
	}

	public Projectile Bolt(
		Element el, float dmg, float speed = 11f, int pierce = 0, Action<Actor>? onHit = null, Vector2? dir = null,
		Vector2? from = null, float life = 1.5f, Action<Vector2>? onEnd = null, float radius = 0.3f, float size = 5f)
	{
		Vector2 d = dir ?? Aim;
		var p = new Projectile
		{
			Pos = from ?? (Pos + (d * 0.4f)),
			Vel = d * speed,
			El = el,
			Pierce = pierce,
			Life = life,
			Radius = radius,
			Size = size,
			TargetTeam = EnemyTeam,
			OnEnd = onEnd,
		};
		p.OnHit = t =>
		{
			if (dmg > 0f)
			{
				Hit(t, el, dmg);
			}

			onHit?.Invoke(t);
		};
		W.Projectiles.Add(p);
		return p;
	}

	public void Zap(Actor t, Element el, float dmg, Vector2? from = null)
	{
		W.Fx.Bolt(from ?? Pos, t.WPos, El.Col(el));
		Hit(t, el, dmg);
	}

	public void Chain(Actor first, int jumps, float range, Element el, float dmg, float falloff = 0.85f, Action<Actor>? each = null) =>
		Combat.Chain(Caster, first, jumps, range, el, dmg * Scale, falloff, Dmg.None, each);

	public void Surface(Vector2 center, float radius, SurfaceType type, float duration) =>
		W.Surfaces.Paint(center, radius * Area, type, duration, Caster);

	public void Heal(float amount) => Combat.Heal(Caster, amount * Scale);

	public void Ward(float amount) => Combat.AddWard(Caster, amount * Scale);

	public void Energy(float amount) => Combat.AddEnergy(Caster, amount);

	public void Delay(float seconds, Action action) => W.Delay(seconds, action);

	/// <summary>A lingering area that runs <paramref name="tick"/> every interval.</summary>
	public void Zone(Vector2 center, float radius, float duration, float every, Element el, Action<Vector2, float> tick)
	{
		radius *= Area;
		W.Fx.Zone(center, radius, duration, El.Col(el));
		int n = (int)MathF.Floor(duration / every);

		for (int i = 0; i <= n; i++)
		{
			W.Delay(i * every, () =>
			{
				if (!Caster.Dead)
				{
					tick(center, radius);
				}
			});
		}
	}

	public Vector2 ClampToArena(Vector2 from, Vector2 to) => W.Arena.LastWalkable(from, to);
}

/// <summary>One-shot Forge ability behaviour: pay cost and cooldown, end, then run the script.</summary>
public sealed class CastBehavior(AbilityDef def) : IAbilityBehavior
{
	public void OnStarted(AbilityBehaviorContext context)
	{
		var target = context.Target as Actor;
		int level = context.Level;
		float magnitude = context.Magnitude;

		if (context.Owner is not Actor caster
			|| (def.Condition is not null && !def.Condition(AbilityLibrary.MakeCtx(def, caster, target, level, magnitude)))
			|| !context.AbilityHandle.TryCommitAbility())
		{
			context.InstanceHandle.End();
			return;
		}

		context.InstanceHandle.End();

		// Scripts run from the world's queue rather than inside Forge's callback, so an ability triggered by an effect
		// never mutates effects while Forge is still applying them.
		World.I.Defer(() => AbilityLibrary.Run(def, caster, target, level, magnitude));
	}

	public void OnEnded(AbilityBehaviorContext context)
	{
	}
}

/// <summary>
/// Sustained behaviour for "while you have status X" abilities. Forge's tag-present trigger starts it when the tag
/// appears and cancels it when the tag goes away; in between it pulses.
/// </summary>
public sealed class SustainBehavior(AbilityDef def) : IAbilityBehavior
{
	private Actor? _caster;
	private int _level = 1;
	private double _timer;
	private bool _active;

	public void OnStarted(AbilityBehaviorContext context)
	{
		_caster = context.Owner as Actor;
		_level = context.Level;
		_timer = 0;
		_active = true;
		Queue(def.Begin, true);
	}

	public void OnUpdate(double deltaTime)
	{
		if (!_active || def.Pulse is null)
		{
			return;
		}

		_timer += deltaTime;

		if (_timer >= def.PulseEvery)
		{
			_timer -= def.PulseEvery;
			Queue(def.Pulse, false);
		}
	}

	public void OnEnded(AbilityBehaviorContext context)
	{
		_active = false;
		Queue(def.End, false);
	}

	private void Queue(Action<Ctx>? phase, bool announce)
	{
		Actor? caster = _caster;

		if (caster is null || caster.Dead)
		{
			return;
		}

		int level = _level;
		World.I.Defer(() =>
		{
			if (announce)
			{
				caster.NoteProc(def);
			}

			phase?.Invoke(AbilityLibrary.MakeCtx(def, caster, null, level, 0f));
		});
	}
}

/// <summary>Forge scaling curve: multiplier equals the effect's level.</summary>
public sealed class LevelCurve : Gamesmiths.Forge.Core.ICurve
{
	public static readonly LevelCurve Instance = new();

	public float Evaluate(float value) => value;
}

public static class AbilityLibrary
{
	public static readonly Dictionary<string, AbilityDef> Defs = [];

	public static AbilityDef Get(string id) => Defs[id];

	public static AbilityDef Add(
		string id, string name, Element school, Rarity rarity, TriggerSpec trigger, float cooldown, int cost,
		string desc, Action<Ctx>? cast = null, string pool = "player")
	{
		var d = new AbilityDef
		{
			Id = id, Name = name, School = school, Rarity = rarity, Trigger = trigger, Cooldown = cooldown,
			Cost = cost, Desc = desc, Cast = cast, Pool = pool, Glyph = DefaultGlyph(school),
		};
		Defs.Add(id, d);
		return d;
	}

	private static string DefaultGlyph(Element e) => e switch
	{
		Element.Fire => "flame",
		Element.Cold => "snow",
		Element.Lightning => "bolt",
		Element.Poison => "drop",
		Element.Radiant => "sun",
		Element.Shadow => "moon",
		Element.Arcane => "star",
		_ => "sword",
	};

	public static void Define()
	{
		if (Defs.Count > 0)
		{
			return;
		}

		PlayerAbilities.Define();
		GearLibrary.Define();
		EnemyLibrary.Define();
	}

	public static void Build()
	{
		foreach (AbilityDef d in Defs.Values)
		{
			if (d.IsPassive)
			{
				d.PassiveData = new EffectData(
					"Passive: " + d.Name,
					new DurationData(DurationType.Infinite),
					modifiers: [.. d.PassiveMods.Select(m => ToModifier(m, true))]);
				continue;
			}

			// A tiny floor keeps event-triggered abilities from re-triggering each other within one frame.
			float cooldown = MathF.Max(d.Cooldown, d.Trigger.Kind == TriggerKind.WhileStatus ? 0f : 0.1f);
			EffectData[]? cooldownEffects = null;

			if (cooldown > 0f)
			{
				// Cooldown reduction: duration = base * (1 - CDR/100), read live from the caster's attribute.
				cooldownEffects =
				[
					new EffectData(
						d.Name + " Cooldown",
						new DurationData(
							DurationType.HasDuration,
							new ModifierMagnitude(
								MagnitudeCalculationType.AttributeBased,
								attributeBasedFloat: new AttributeBasedFloat(
									new AttributeCaptureDefinition(
										S.CooldownReduction, AttributeCaptureSource.Target, Snapshot: false),
									AttributeCalculationType.CurrentValue,
									Coefficient: new ScalableFloat(-cooldown / 100f),
									PreMultiplyAdditiveValue: new ScalableFloat(0f),
									PostMultiplyAdditiveValue: new ScalableFloat(cooldown)))),
						effectComponents: [new ModifierTagsEffectComponent(T.One("cooldown." + d.Id))]),
				];
			}

			EffectData? cost = d.Cost > 0
				? new EffectData(
					d.Name + " Cost",
					new DurationData(DurationType.Instant),
					[
						new Modifier(
							S.Energy,
							ModifierOperation.FlatBonus,
							new ModifierMagnitude(MagnitudeCalculationType.ScalableFloat, new ScalableFloat(-d.Cost))),
					])
				: null;

			AbilityTriggerData? trigger = d.Trigger.Kind switch
			{
				TriggerKind.WhileStatus => AbilityTriggerData.ForTagPresent(T.Get(d.Trigger.TagKey!)),
				TriggerKind.OnCast or TriggerKind.OnEvent or TriggerKind.OnStatusGain or TriggerKind.NearbyEnemyStatus
					=> AbilityTriggerData.ForEvent(T.Get(d.Trigger.TagKey!)),
				_ => null,
			};

			var blocked = new List<string>();

			if (!d.IgnoreCc)
			{
				blocked.Add(T.Incapacitated);

				if (d.Spell)
				{
					blocked.Add(T.Silenced);
				}
			}

			AbilityDef captured = d;
			d.Data = new AbilityData(
				d.Name,
				costEffect: cost,
				cooldownEffects: cooldownEffects,
				abilityTags: T.One("ability." + d.Id),
				instancingPolicy: AbilityInstancingPolicy.PerEntity,
				abilityTriggerData: trigger,
				activationBlockedTags: blocked.Count > 0 ? T.Set([.. blocked]) : null,
				behaviorFactory: d.Trigger.Kind == TriggerKind.WhileStatus
					? () => new SustainBehavior(captured)
					: () => new CastBehavior(captured));

			var cast = new List<string> { "event.cast.id." + d.Id };

			switch (d.Trigger.Kind)
			{
				case TriggerKind.Button:
				case TriggerKind.Auto:
					cast.Add(d.Trigger.Kind == TriggerKind.Button ? "event.cast.kind.button" : "event.cast.kind.auto");
					cast.Add("event.cast.school." + El.Key(d.School));
					cast.AddRange(d.Tags.Select(t => "event.cast.tag." + t));
					break;
				default:
					cast.Add("event.cast.kind.triggered");
					break;
			}

			d.CastEvent = T.Set([.. cast]);
		}
	}

	/// <summary>With <paramref name="perLevel"/>, the value is multiplied by the level the effect is applied at.</summary>
	public static Modifier ToModifier(Mod m, bool perLevel = false) => new(
		m.Attr,
		m.Percent ? ModifierOperation.PercentBonus : ModifierOperation.FlatBonus,
		new ModifierMagnitude(
			MagnitudeCalculationType.ScalableFloat,
			new ScalableFloat(m.Value, perLevel ? LevelCurve.Instance : null)));

	public static Ctx MakeCtx(AbilityDef def, Actor caster, Actor? target, int level, float magnitude)
	{
		var ctx = new Ctx { Def = def, Caster = caster, Target = target, Level = Math.Max(1, level), Magnitude = magnitude };
		World w = World.I;

		if (caster is Player p && def.Trigger.Kind == TriggerKind.Button)
		{
			ctx.Aim = p.AimDir;
			ctx.AimPoint = p.AimPoint;
			return ctx;
		}

		Actor? aimAt = target is { Dead: false } && target != caster
			? target
			: w.Nearest(ctx.EnemyTeam, caster.WPos, 30f, null);

		if (target is not null && target != caster && target.Dead)
		{
			// A dead target (on-kill triggers) still tells the script where it happened.
			ctx.AimPoint = target.WPos;
			Vector2 d = target.WPos - caster.WPos;
			ctx.Aim = d.LengthSquared() > 0.0001f ? d.Normalized() : caster.Facing;
		}
		else if (aimAt is not null)
		{
			ctx.AimPoint = aimAt.WPos;
			Vector2 d = aimAt.WPos - caster.WPos;
			ctx.Aim = d.LengthSquared() > 0.0001f ? d.Normalized() : caster.Facing;
		}
		else
		{
			ctx.Aim = caster.Facing;
			ctx.AimPoint = caster.WPos + (caster.Facing * 3f);
		}

		return ctx;
	}

	public static void Run(AbilityDef def, Actor caster, Actor? target, int level, float magnitude)
	{
		if (caster.Dead)
		{
			return;
		}

		Ctx ctx = MakeCtx(def, caster, target, level, magnitude);
		def.Cast?.Invoke(ctx);
		caster.NoteProc(def);

		if (caster is Player player && def.CastEvent is not null)
		{
			if (def.Trigger.Kind == TriggerKind.Button)
			{
				player.LastButtonWasSpell = def.Cost > 0;

				if (def.Cost > 0)
				{
					player.LastButtonCast = (def, level);
				}
			}

			caster.Events.Raise(new EventData
			{
				EventTags = def.CastEvent,
				Source = caster,
				Target = target is { Dead: false } ? target : null,
			});
		}
	}
}

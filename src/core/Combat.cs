using System;
using System.Collections.Generic;
using System.Linq;
using Gamesmiths.Forge.Core;
using Gamesmiths.Forge.Effects;
using Gamesmiths.Forge.Effects.Calculator;
using Gamesmiths.Forge.Effects.Duration;
using Gamesmiths.Forge.Effects.Magnitudes;
using Gamesmiths.Forge.Effects.Modifiers;
using Gamesmiths.Forge.Events;
using Godot;

namespace Slotforge;

/// <summary>Context handed to Forge with each hit; the damage execution fills in the results.</summary>
public sealed class DamagePacket
{
	public Actor? Source;
	public Actor Target = null!;
	public float Amount;
	public Element El;
	public Dmg Flags;
	public bool ForceCrit;
	public float PreMult = 1f;

	public bool Crit;
	public int Final;
	public int Absorbed;
	public int HealthLoss;
}

/// <summary>
/// The single damage formula, as a Forge custom execution on an instant effect. Reads attacker power and crit, target
/// resistances, armor and status vulnerabilities, drains Ward before Health, and reports back through the packet.
/// </summary>
public sealed class DamageExecution : CustomExecution
{
	private readonly AttributeCaptureDefinition _ward = new(S.Ward, AttributeCaptureSource.Target, Snapshot: false);
	private readonly AttributeCaptureDefinition _health = new(S.Health, AttributeCaptureSource.Target, Snapshot: false);

	public DamageExecution()
	{
		AttributesToCapture.Add(_ward);
		AttributesToCapture.Add(_health);
	}

	public override ModifierEvaluatedData[] EvaluateExecution(
		Effect effect, IForgeEntity target, EffectEvaluatedData? effectEvaluatedData)
	{
		if (effectEvaluatedData is null
			|| !effectEvaluatedData.TryGetContextData(out DamagePacket? p)
			|| target is not Actor victim)
		{
			return [];
		}

		float amount = p.Amount * p.PreMult;
		Actor? src = p.Source;

		if (src is not null)
		{
			amount *= src.Stat(S.Power) / 100f;
			amount *= src.Stat(S.PowerOf(p.El)) / 100f;

			bool canCrit = (p.Flags & (Dmg.NoCrit | Dmg.Dot)) == 0;

			if (p.ForceCrit || (canCrit && World.I.Rng.Next(100) < src.Stat(S.CritChance)))
			{
				p.Crit = true;
				amount *= 1f + (src.Stat(S.CritDamage) / 100f);
			}
		}

		amount *= Combat.TargetMultiplier(victim, p.El);

		int final = Math.Max(1, (int)MathF.Round(amount));
		int ward = CaptureAttributeMagnitude(_ward, effect, target, effectEvaluatedData);
		int absorbed = Math.Min(ward, final);
		int loss = final - absorbed;

		p.Final = final;
		p.Absorbed = absorbed;
		p.HealthLoss = loss;

		var result = new List<ModifierEvaluatedData>(2);

		if (loss > 0 && _health.TryGetAttribute(target, out var health))
		{
			result.Add(new ModifierEvaluatedData(health, ModifierOperation.FlatBonus, -loss));
		}

		if (absorbed > 0 && _ward.TryGetAttribute(target, out var wardAttribute))
		{
			result.Add(new ModifierEvaluatedData(wardAttribute, ModifierOperation.FlatBonus, -absorbed));
		}

		return [.. result];
	}
}

/// <summary>
/// Game-side combat rules: dealing damage, applying statuses, and the reaction table that makes statuses, elements
/// and surfaces combine. Everything that changes an attribute goes through a Forge effect.
/// </summary>
public static class Combat
{
	private static readonly Dictionary<string, EffectData> _adjust = [];
	private static readonly List<(Actor Victim, Actor? Source, StatusDef Def, int Final, int Loss)> _dotNotes = [];

	public static readonly Dictionary<string, (string Name, string Color)> ReactionInfo = new()
	{
		["conflagration"] = ("CONFLAGRATION", "ff7a2e"),
		["thaw"] = ("Thaw", "9fd8ff"),
		["vaporize"] = ("Vaporize", "d0e8ff"),
		["toxicblast"] = ("TOXIC BLAST", "a8f04a"),
		["cauterize"] = ("Cauterize", "ff9a5a"),
		["flashfreeze"] = ("FLASH FREEZE", "bfefff"),
		["quench"] = ("Quench", "9fd8ff"),
		["conduct"] = ("CONDUCT", "fff06a"),
		["shatter"] = ("SHATTER", "e0f8ff"),
		["septic"] = ("Septic", "b0e060"),
		["purge"] = ("PURGE", "fff2b0"),
		["eclipse"] = ("ECLIPSE", "b08aff"),
		["flux"] = ("Flux", "ff8ae0"),
		["detonation"] = ("DETONATION", "ff6ad5"),
		["thunderclap"] = ("THUNDERCLAP", "e8dcff"),
		["douse"] = ("Douse", "8ac8ff"),
		["discharge"] = ("DISCHARGE", "ffe94a"),
		["doom"] = ("DOOM", "9a5aff"),
		["plagueburst"] = ("Plague Burst", "8fdc4a"),
		["hexspread"] = ("Hex Spreads", "a57bf0"),
		["iceshards"] = ("Ice Shards", "bfefff"),
	};

	private static readonly (string Coat, Element El, string Applies)[] _coatings =
	[
		("coat_fire", Element.Fire, "burning"),
		("coat_cold", Element.Cold, "chilled"),
		("coat_poison", Element.Poison, "poisoned"),
		("coat_lightning", Element.Lightning, "shocked"),
	];

	private static readonly string[] _fluxable = ["burning", "chilled", "shocked", "poisoned"];

	public static EffectData DamageData { get; private set; }

	private static World W => World.I;

	public static void Build()
	{
		_adjust.Clear();
		_dotNotes.Clear();
		DamageData = new EffectData(
			"Damage",
			new DurationData(DurationType.Instant),
			customExecutions: [new DamageExecution()]);
	}

	// ---- Attribute helpers ------------------------------------------------------------------------------------

	/// <summary>Instant flat change to one attribute, through a Forge effect with a set-by-caller magnitude.</summary>
	public static void Adjust(Actor a, string attr, float delta)
	{
		if (!_adjust.TryGetValue(attr, out EffectData data))
		{
			data = new EffectData(
				"Adjust " + attr,
				new DurationData(DurationType.Instant),
				[
					new Modifier(
						attr,
						ModifierOperation.FlatBonus,
						new ModifierMagnitude(
							MagnitudeCalculationType.SetByCaller,
							setByCallerFloat: new SetByCallerFloat(T.Get("setbycaller.amount")))),
				]);
			_adjust[attr] = data;
		}

		var effect = new Effect(data, new EffectOwnership(a, a));
		effect.SetSetByCallerMagnitude(T.Get("setbycaller.amount"), delta);
		a.EffectsManager.ApplyEffect(effect);
	}

	public static void Heal(Actor target, float amount, bool quiet = false)
	{
		if (target.Dead || amount < 1f)
		{
			return;
		}

		int before = target.Stat(S.Health);
		Adjust(target, S.Health, MathF.Round(amount));
		int gained = target.Stat(S.Health) - before;

		if (gained > 0 && !quiet)
		{
			W.Fx.Text(target.WPos, "+" + gained, new Color("6aff8a"), 16);
		}
	}

	public static void AddWard(Actor target, float amount)
	{
		if (!target.Dead && amount >= 1f)
		{
			Adjust(target, S.Ward, MathF.Round(amount));
			W.Fx.Text(target.WPos, "+" + (int)MathF.Round(amount) + " ward", new Color("a0e0ff"), 14);
		}
	}

	public static void AddEnergy(Actor target, float amount)
	{
		if (!target.Dead)
		{
			Adjust(target, S.Energy, MathF.Round(amount));
		}
	}

	public static void Raise(Actor on, string tag, Actor? target = null, float magnitude = 0f)
	{
		on.Events.Raise(new EventData
		{
			EventTags = T.One(tag),
			Source = on,
			Target = target,
			EventMagnitude = magnitude,
		});
	}

	/// <summary>Everything about the target that scales incoming damage of one element.</summary>
	public static float TargetMultiplier(Actor victim, Element el)
	{
		float m = victim.Stat(S.DamageTaken) / 100f;
		m *= 1f - (victim.Stat(S.ResistOf(el)) / 100f);

		if (el == Element.Physical)
		{
			int armor = victim.Stat(S.Armor);
			m *= armor >= 0 ? 100f / (100f + armor) : 1f + (-armor / 100f);
		}

		if (victim.Has("wet"))
		{
			m *= el switch
			{
				Element.Lightning => 1.5f,
				Element.Cold => 1.25f,
				Element.Fire => 0.6f,
				_ => 1f,
			};
		}

		if (el == Element.Fire && victim.Has("oiled"))
		{
			m *= 1.5f;
		}

		return MathF.Max(0.02f, m);
	}

	// ---- Damage -----------------------------------------------------------------------------------------------

	public static int Damage(Actor? src, Actor tgt, float amount, Element el, Dmg flags = Dmg.None)
	{
		if (tgt.Dead || amount <= 0f || tgt.Invulnerable > 0f)
		{
			return 0;
		}

		bool direct = (flags & (Dmg.Dot | Dmg.Reaction | Dmg.Proc | Dmg.Thorns)) == 0;

		if (direct && src is not null)
		{
			if (src.HasTag(T.BlindedState) && W.Rng.NextSingle() < 0.6f)
			{
				W.Fx.Text(tgt.WPos, "miss", new Color("b0b0b0"), 13);
				return 0;
			}

			int dodge = tgt.Stat(S.Dodge);

			if (dodge > 0 && W.Rng.Next(100) < dodge)
			{
				W.Fx.Text(tgt.WPos, "dodge", new Color("d0ffd0"), 13);
				Raise(tgt, "event.dodge", src);
				return 0;
			}
		}

		var packet = new DamagePacket { Source = src, Target = tgt, Amount = amount, El = el, Flags = flags };
		var post = new List<Action>();

		if ((flags & Dmg.NoReact) == 0)
		{
			PreHit(packet, post);
		}

		int wardBefore = tgt.Stat(S.Ward);
		tgt.EffectsManager.ApplyEffect(new Effect(DamageData, new EffectOwnership(src, src)), packet);

		int final = packet.Final;

		if (final <= 0)
		{
			return 0;
		}

		string key = El.Key(el);
		W.Fx.DamageText(tgt, final, el, packet.Crit, (flags & Dmg.Reaction) != 0);
		tgt.Flash(El.Col(el));
		W.RunStats.NoteDamage(src, tgt, final, (flags & Dmg.Reaction) != 0 ? key + " reaction" : key);

		if (wardBefore > 0 && tgt.Stat(S.Ward) == 0)
		{
			Raise(tgt, "event.ward.broken", src);
		}

		if (src is not null && !src.Dead)
		{
			Raise(src, "event.damage.dealt." + key, tgt, final);

			if (packet.Crit)
			{
				Raise(src, "event.crit", tgt, final);
			}

			if (direct)
			{
				int lifesteal = src.Stat(S.Lifesteal);

				if (lifesteal > 0)
				{
					Heal(src, final * lifesteal / 100f, quiet: true);
				}

				if (el == Element.Physical)
				{
					foreach ((string coat, Element coatEl, string applies) in _coatings)
					{
						if (src.Has(coat))
						{
							float bonus = 3f + (amount * 0.25f);
							W.Defer(() =>
							{
								Damage(src, tgt, bonus, coatEl, Dmg.Proc | Dmg.NoCrit);
								ApplyStatus(src, tgt, applies);
							});
						}
					}
				}

				if (src.Stacks("charge") >= 5)
				{
					RemoveStatus(src, "charge");
					W.Defer(() =>
					{
						React("discharge", src, tgt);
						Chain(src, tgt, 3, 3.5f, Element.Lightning, 18f, 0.85f, Dmg.Proc);
					});
				}
			}
		}

		// "Target" of a damage-taken event is the attacker, so retaliation abilities aim at them.
		Raise(tgt, "event.damage.taken." + key, src, final);

		if (direct)
		{
			if (src is not null)
			{
				int thorns = tgt.Stat(S.Thorns);

				if (thorns > 0)
				{
					W.Defer(() => Damage(tgt, src, thorns, Element.Physical, Dmg.Thorns | Dmg.NoCrit | Dmg.NoReact));
				}
			}

			if (tgt.Has("focus"))
			{
				RemoveStatus(tgt, "focus", 2);
			}
		}

		tgt.CheckLowHealth(src);

		if (tgt.Stat(S.Health) <= 0)
		{
			Kill(tgt, src);
		}

		foreach (Action a in post)
		{
			W.Defer(a);
		}

		return final;
	}

	/// <summary>Periodic damage is computed inside Forge's effect update; the visible consequences are queued here.</summary>
	public static void NoteDot(Actor victim, Actor? source, StatusDef def, int final, int loss)
	{
		_dotNotes.Add((victim, source, def, final, loss));
	}

	public static void FlushDots()
	{
		if (_dotNotes.Count == 0)
		{
			return;
		}

		var notes = _dotNotes.ToArray();
		_dotNotes.Clear();

		foreach ((Actor victim, Actor? source, StatusDef def, int final, int _) in notes)
		{
			if (victim.Dead)
			{
				continue;
			}

			W.Fx.DamageText(victim, final, def.DotElement, false, true);
			W.RunStats.NoteDamage(source, victim, final, def.Name);
			victim.CheckLowHealth(source);

			if (victim.Stat(S.Health) <= 0)
			{
				Kill(victim, source);
			}
		}
	}

	public static void Kill(Actor victim, Actor? killer)
	{
		if (victim.Dead)
		{
			return;
		}

		foreach (StatusView v in victim.ReadStatuses())
		{
			victim.DeathStacks[v.Def.Id] = v.Stacks;
		}

		victim.Dead = true;

		if (killer is not null && !killer.Dead && killer != victim)
		{
			Raise(killer, "event.kill", victim);
		}

		Vector2 pos = victim.WPos;
		int team = victim.Team;

		if (victim.DeathStacks.ContainsKey("hexed"))
		{
			W.Defer(() =>
			{
				bool any = false;

				foreach (Actor e in W.ActorsIn(team, pos, 2.5f))
				{
					any |= ApplyStatus(killer, e, "hexed");
				}

				if (any)
				{
					React("hexspread", killer, victim);

					if (killer is not null)
					{
						Heal(killer, 4);
					}
				}
			});
		}

		if (victim.DeathStacks.TryGetValue("poisoned", out int poison) && poison >= 5)
		{
			W.Defer(() =>
			{
				W.Surfaces.Paint(pos, 1.3f, SurfaceType.Poison, 5f, killer);
				React("plagueburst", killer, victim);
			});
		}

		if (victim.DeathStacks.ContainsKey("burning"))
		{
			W.Defer(() => W.Surfaces.Paint(pos, 0.7f, SurfaceType.Fire, 3f, killer));
		}

		if (victim.DeathStacks.ContainsKey("frozen"))
		{
			W.Defer(() =>
			{
				React("iceshards", killer, victim);
				W.Fx.Ring(pos, 1.5f, El.Col(Element.Cold));

				foreach (Actor e in W.ActorsIn(team, pos, 1.5f))
				{
					Damage(killer, e, 8f, Element.Cold, Dmg.Reaction);
					ApplyStatus(killer, e, "chilled", 2);
				}
			});
		}

		victim.OnDeath(killer);
		W.OnActorDied(victim, killer);
	}

	// ---- Statuses ---------------------------------------------------------------------------------------------

	public static bool ApplyStatus(Actor? src, Actor tgt, string id, int stacks = 1)
	{
		if (tgt.Dead)
		{
			return false;
		}

		StatusDef d = StatusLibrary.Get(id);

		// Water douses fire: trying to ignite a Wet target dries it instead.
		if (id == "burning" && tgt.Has("wet"))
		{
			RemoveStatus(tgt, "wet");
			React("douse", src, tgt);
			return false;
		}

		for (int i = 0; i < stacks; i++)
		{
			tgt.EffectsManager.ApplyEffect(new Effect(d.Data, new EffectOwnership(src, src)));
		}

		if (!tgt.Has(id))
		{
			// Blocked by immunity or an opposing status, or it rolled straight over into its threshold status.
			return false;
		}

		foreach (string r in d.Removes)
		{
			RemoveStatus(tgt, r);
		}

		if (d.AtStacks is { } at && tgt.Stacks(id) >= at.Stacks)
		{
			RemoveStatus(tgt, id);
			W.Defer(() => at.Fx(tgt, src));
		}

		return true;
	}

	public static bool RemoveStatus(Actor a, string id, int stacks = -1)
	{
		if (!a.Has(id))
		{
			return false;
		}

		a.EffectsManager.RemoveEffects(new EffectQuery(EffectDefinition: StatusLibrary.Get(id).Data), stacks);
		return true;
	}

	/// <summary>Removes every debuff. Returns how many were cleansed.</summary>
	public static int Cleanse(Actor a)
	{
		int n = 0;

		foreach (StatusView v in a.ReadStatuses().ToArray())
		{
			if (v.Def.Debuff && RemoveStatus(a, v.Def.Id))
			{
				n++;
			}
		}

		return n;
	}

	public static void Knockback(Actor t, Vector2 from, float force)
	{
		if (t.Dead || t.HasTag("trait.boss"))
		{
			return;
		}

		Vector2 dir = t.WPos - from;
		dir = dir.LengthSquared() < 0.0001f ? Vector2.Right : dir.Normalized();
		t.Knock += dir * force;
	}

	public static void Chain(
		Actor? src, Actor first, int jumps, float range, Element el, float dmg, float falloff, Dmg flags,
		Action<Actor>? each = null)
	{
		var hit = new HashSet<Actor> { first };
		Actor current = first;
		W.Fx.Bolt(src?.WPos ?? first.WPos, first.WPos, El.Col(el));
		Damage(src, first, dmg, el, flags);
		each?.Invoke(first);

		for (int i = 0; i < jumps; i++)
		{
			Actor? next = null;
			float best = range * range;

			foreach (Actor e in W.ActorsIn(first.Team, current.WPos, range))
			{
				float d2 = e.WPos.DistanceSquaredTo(current.WPos);

				if (!hit.Contains(e) && d2 <= best)
				{
					best = d2;
					next = e;
				}
			}

			if (next is null)
			{
				break;
			}

			dmg *= falloff;
			W.Fx.Bolt(current.WPos, next.WPos, El.Col(el));
			Damage(src, next, dmg, el, flags);
			each?.Invoke(next);
			hit.Add(next);
			current = next;
		}
	}

	// ---- Reactions --------------------------------------------------------------------------------------------

	public static void React(string id, Actor? src, Actor victim)
	{
		(string name, string color) = ReactionInfo[id];
		W.Fx.Callout(victim.WPos, name, new Color(color));
		W.RunStats.NoteReaction(id);

		if (src is not null && !src.Dead)
		{
			Raise(src, "event.reaction." + id, victim);
		}
	}

	/// <summary>Element-versus-status rules, checked before a hit lands. Follow-ups run after it.</summary>
	private static void PreHit(DamagePacket p, List<Action> post)
	{
		Actor t = p.Target;
		Actor? s = p.Source;
		float amount = p.Amount;
		bool isReaction = (p.Flags & Dmg.Reaction) != 0;

		switch (p.El)
		{
			case Element.Fire:
				if (t.Has("oiled"))
				{
					post.Add(() => Conflagration(s, t, amount));
				}

				if (t.Has("frozen"))
				{
					post.Add(() =>
					{
						RemoveStatus(t, "frozen");
						ApplyStatus(s, t, "wet");
						React("thaw", s, t);
					});
				}
				else if (t.Has("wet"))
				{
					post.Add(() =>
					{
						RemoveStatus(t, "wet");
						W.Surfaces.Paint(t.WPos, 0.8f, SurfaceType.Steam, 3f, s);
						React("vaporize", s, t);
					});
				}

				if (t.Has("chilled"))
				{
					post.Add(() => RemoveStatus(t, "chilled"));
				}

				if (t.Stacks("poisoned") >= 3)
				{
					post.Add(() => ToxicBlast(s, t));
				}

				if (t.Has("bleeding") && !isReaction)
				{
					post.Add(() =>
					{
						int n = t.Stacks("bleeding");

						if (RemoveStatus(t, "bleeding"))
						{
							React("cauterize", s, t);
							Damage(s, t, 3f * n, Element.Fire, Dmg.Reaction | Dmg.NoReact | Dmg.NoCrit);
						}
					});
				}

				break;

			case Element.Cold:
				if (t.Has("wet"))
				{
					post.Add(() =>
					{
						if (ApplyStatus(s, t, "frozen"))
						{
							React("flashfreeze", s, t);
						}
					});
				}

				if (t.Has("burning"))
				{
					post.Add(() =>
					{
						RemoveStatus(t, "burning");
						React("quench", s, t);
					});
				}

				break;

			case Element.Lightning:
				if (t.Has("wet"))
				{
					post.Add(() => Conduct(s, t, amount, isReaction));
				}

				break;

			case Element.Physical:
				if (t.Has("frozen"))
				{
					p.PreMult *= 2f;
					post.Add(() => Shatter(s, t, amount));
				}

				if (t.Has("brittle"))
				{
					p.ForceCrit = true;
					post.Add(() => RemoveStatus(t, "brittle"));
				}

				if (s is not null && s.Has("shrouded"))
				{
					p.ForceCrit = true;
					post.Add(() => RemoveStatus(s, "shrouded"));
				}

				break;

			case Element.Poison:
				if (t.Has("bleeding"))
				{
					post.Add(() =>
					{
						int n = t.Stacks("bleeding");

						if (RemoveStatus(t, "bleeding"))
						{
							ApplyStatus(s, t, "poisoned", Math.Min(10, n * 2));
							React("septic", s, t);
						}
					});
				}

				break;

			case Element.Radiant:
				if (t.Has("hexed") || t.Has("doomed"))
				{
					post.Add(() =>
					{
						RemoveStatus(t, "hexed");
						RemoveStatus(t, "doomed");
						React("purge", s, t);
						W.Fx.Ring(t.WPos, 1.3f, El.Col(Element.Radiant));

						foreach (Actor e in W.ActorsIn(t.Team, t.WPos, 1.3f))
						{
							Damage(s, e, MathF.Max(6f, amount * 0.5f), Element.Radiant, Dmg.Reaction | Dmg.NoReact);
						}

						if (s is not null)
						{
							Heal(s, 5);
						}
					});
				}

				break;

			case Element.Shadow:
				if (t.Has("dazzled"))
				{
					post.Add(() =>
					{
						int n = t.Stacks("dazzled");

						if (RemoveStatus(t, "dazzled"))
						{
							React("eclipse", s, t);
							Damage(s, t, 4f * n, Element.Shadow, Dmg.Reaction | Dmg.NoReact);
							ApplyStatus(s, t, "blinded");
						}
					});
				}

				break;

			case Element.Arcane:
				if (!isReaction)
				{
					foreach (string id in _fluxable)
					{
						if (t.Has(id))
						{
							post.Add(() =>
							{
								ApplyStatus(s, t, id);
								ApplyStatus(s, t, "unstable");
								React("flux", s, t);
							});
							break;
						}
					}
				}

				break;
		}
	}

	private static void Conflagration(Actor? s, Actor t, float hit)
	{
		if (!RemoveStatus(t, "oiled"))
		{
			return;
		}

		React("conflagration", s, t);
		Vector2 pos = t.WPos;
		W.Fx.Burst(pos, 1.6f, El.Col(Element.Fire));
		W.Surfaces.Paint(pos, 0.9f, SurfaceType.Fire, 4f, s);
		W.Shake(5f);

		foreach (Actor e in W.ActorsIn(t.Team, pos, 1.6f))
		{
			Damage(s, e, MathF.Max(8f, hit * 0.6f), Element.Fire, Dmg.Reaction | Dmg.NoCrit);
			ApplyStatus(s, e, "burning", 3);
		}
	}

	private static void ToxicBlast(Actor? s, Actor t)
	{
		int n = t.Stacks("poisoned");

		if (n < 3 || !RemoveStatus(t, "poisoned"))
		{
			return;
		}

		React("toxicblast", s, t);
		W.Fx.Burst(t.WPos, 1.5f, El.Col(Element.Poison));

		foreach (Actor e in W.ActorsIn(t.Team, t.WPos, 1.5f))
		{
			Damage(s, e, 5f * n, Element.Poison, Dmg.Reaction | Dmg.NoCrit);
		}
	}

	private static void Conduct(Actor? s, Actor t, float hit, bool isReaction)
	{
		if (!t.Has("wet") || !ApplyStatus(s, t, "electrified"))
		{
			return;
		}

		W.Surfaces.Touch(t.WPos, 0.8f, Element.Lightning, s);

		if (isReaction)
		{
			return;
		}

		React("conduct", s, t);
		int jumps = 0;

		foreach (Actor e in W.ActorsIn(t.Team, t.WPos, 3.2f).ToArray())
		{
			if (e == t || !e.Has("wet"))
			{
				continue;
			}

			W.Fx.Bolt(t.WPos, e.WPos, El.Col(Element.Lightning));
			Damage(s, e, MathF.Max(5f, hit * 0.6f), Element.Lightning, Dmg.Reaction | Dmg.NoCrit);

			if (++jumps >= 4)
			{
				break;
			}
		}
	}

	private static void Shatter(Actor? s, Actor t, float hit)
	{
		if (!RemoveStatus(t, "frozen"))
		{
			return;
		}

		React("shatter", s, t);
		W.Fx.Shards(t.WPos, El.Col(Element.Cold));
		W.Shake(4f);

		foreach (Actor e in W.ActorsIn(t.Team, t.WPos, 1.4f))
		{
			if (e != t)
			{
				Damage(s, e, MathF.Max(4f, hit * 0.4f), Element.Cold, Dmg.Reaction | Dmg.NoCrit);
				ApplyStatus(s, e, "chilled");
			}
		}
	}

	public static void Detonation(Actor victim, Actor? src)
	{
		React("detonation", src, victim);
		W.Fx.Burst(victim.WPos, 1.8f, El.Col(Element.Arcane));
		W.Shake(4f);

		foreach (Actor e in W.ActorsIn(victim.Team, victim.WPos, 1.8f))
		{
			Damage(src, e, 26f, Element.Arcane, Dmg.Reaction | Dmg.NoReact);
		}
	}

	public static void Thunderclap(Actor victim, Actor? src)
	{
		React("thunderclap", src, victim);
		W.Fx.Ring(victim.WPos, 1.5f, El.Col(Element.Lightning));
		ApplyStatus(src, victim, "prone");

		foreach (Actor e in W.ActorsIn(victim.Team, victim.WPos, 1.5f))
		{
			Damage(src, e, 14f, Element.Lightning, Dmg.Reaction);
		}
	}

	public static void Doom(Actor victim, Actor? src)
	{
		if (victim.Dead)
		{
			return;
		}

		React("doom", src, victim);
		W.Fx.Burst(victim.WPos, 0.9f, El.Col(Element.Shadow));
		Damage(src, victim, 45f, Element.Shadow, Dmg.Reaction | Dmg.NoReact);
	}
}

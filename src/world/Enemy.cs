using System;
using System.Collections.Generic;
using System.Linq;
using Gamesmiths.Forge.Abilities;
using Gamesmiths.Forge.Core;
using Gamesmiths.Forge.Effects;
using Gamesmiths.Forge.Effects.Duration;
using Godot;

namespace Slotforge;

public partial class Enemy : Actor
{
	private readonly List<(AbilityDef Def, AbilityHandle Handle)> _abilities = [];
	private float _spawn = 0.6f;
	private float _strafe = 1f;
	private float _strafeTimer;
	private Vector2 _wander;
	private float _wanderTimer;

	public EnemyDef Def = null!;

	protected override float BodyHeight => 38f * Def.Scale;

	public bool Spawning => _spawn > 0f;

	public void Setup(EnemyDef def, Vector2 at, int round, int loop)
	{
		Def = def;
		WPos = at;
		Team = 1;
		Radius = def.Radius;
		DisplayName = def.Name;
		Anim = World.I.Rng.NextSingle() * 10f;
		_strafe = World.I.Rng.Next(2) == 0 ? 1f : -1f;

		InitForge(def.Health, 0, def.Armor, ["team.enemy", .. def.BaseTags]);

		// Innate resistances plus per-round scaling, as one infinite effect.
		var mods = def.Mods.Select(m => AbilityLibrary.ToModifier(m)).ToList();

		// Enemy-inflicted damage over time is half as potent as the player's: statuses on you are a problem to solve
		// (or exploit), not a death sentence.
		mods.Add(AbilityLibrary.ToModifier(new Mod(S.StatusPotency, -50)));
		mods.Add(AbilityLibrary.ToModifier(new Mod(S.Power, -20)));
		float healthBonus = ((round - 1) * 0.10f) + (loop * 0.8f);
		float powerBonus = ((round - 1) * 6f) + (loop * 50f);

		if (healthBonus > 0f)
		{
			mods.Add(AbilityLibrary.ToModifier(new Mod(S.MaxHealth, healthBonus, true)));
			mods.Add(AbilityLibrary.ToModifier(new Mod(S.Power, powerBonus)));
		}

		EffectsManager.ApplyEffect(new Effect(
			new EffectData("Innate: " + def.Name, new DurationData(DurationType.Infinite), modifiers: [.. mods]),
			new EffectOwnership(this, this)));

		// Fill the (possibly enlarged) health pool.
		Combat.Adjust(this, S.Health, Stat(S.MaxHealth));

		foreach (string id in def.Abilities)
		{
			AbilityDef a = AbilityLibrary.Get(id);
			_abilities.Add((a, Abilities.GrantAbilityPermanently(a.Data, 1, LevelComparison.None, this)));
		}

		if (def.SpawnStatus is not null)
		{
			for (int i = 0; i < 6; i++)
			{
				Combat.ApplyStatus(null, this, def.SpawnStatus);
			}
		}
	}

	public void Think(float dt)
	{
		if (Dead)
		{
			return;
		}

		if (_spawn > 0f)
		{
			_spawn -= dt;
			return;
		}

		bool dashing = UpdateForcedMotion(dt);

		if (dashing || HasTag(T.Incapacitated))
		{
			Moving = false;
			return;
		}

		bool charmed = HasTag(T.Charmed);
		Team = charmed ? 0 : 1;
		Actor? target;

		if (charmed)
		{
			target = W.Nearest(1, WPos, 12f, a => a != this);
		}
		else
		{
			Player p = W.Player;
			target = p.Dead || p.HasTag(T.Invisible) ? null : p;
		}

		float speed = Def.Speed * Stat(S.MoveSpeed) / 100f;
		bool rooted = HasTag(T.Rooted);
		Moving = false;

		if (target is null)
		{
			_wanderTimer -= dt;

			if (_wanderTimer <= 0f)
			{
				_wanderTimer = 1.2f;
				float a = W.Rng.NextSingle() * Mathf.Tau;
				_wander = new Vector2(MathF.Cos(a), MathF.Sin(a));
			}

			if (!rooted)
			{
				Step(_wander * speed * 0.4f * dt);
			}

			return;
		}

		Vector2 to = target.WPos - WPos;
		float dist = to.Length();
		Vector2 dir = dist > 0.001f ? to / dist : Facing;

		if (HasTag(T.Feared))
		{
			if (!rooted)
			{
				Step(-dir * speed * 1.1f * dt);
			}

			Facing = -dir;
			return;
		}

		Facing = dir;

		if (WindingUp)
		{
			return;
		}

		foreach ((AbilityDef def, AbilityHandle handle) in _abilities)
		{
			if (dist <= def.Range && handle.TryActivate(out _, target))
			{
				break;
			}
		}

		if (rooted || WindingUp)
		{
			return;
		}

		float want = Def.PreferredRange;

		if (dist > want + 0.35f)
		{
			Step(dir * speed * dt);
		}
		else if (want > 2f && dist < want - 1.8f)
		{
			Step(-dir * speed * 0.8f * dt);
		}
		else if (want > 2f)
		{
			_strafeTimer -= dt;

			if (_strafeTimer <= 0f)
			{
				_strafeTimer = 1.5f + W.Rng.NextSingle();
				_strafe = -_strafe;
			}

			Step(new Vector2(-dir.Y, dir.X) * _strafe * speed * 0.55f * dt);
		}
	}

	private void Step(Vector2 delta)
	{
		// Keep a little personal space so packs don't stack into one point.
		Vector2 push = Vector2.Zero;

		foreach (Actor other in W.Actors)
		{
			if (other == this || other.Dead || other is not Enemy)
			{
				continue;
			}

			Vector2 away = WPos - other.WPos;
			float d = away.Length();
			float min = Radius + other.Radius + 0.1f;

			if (d < min && d > 0.001f)
			{
				push += away / d * (min - d);
			}
		}

		Vector2 before = WPos;
		MoveBy(delta + (push * 0.2f));
		Moving = WPos.DistanceSquaredTo(before) > 0.000001f;

		// Stuck on a pillar: slide around it.
		if (!Moving && delta.LengthSquared() > 0f)
		{
			MoveBy(new Vector2(-delta.Y, delta.X) * _strafe);
		}
	}

	public override void OnDeath(Actor? killer)
	{
		W.Fx.Puff(WPos, Def.Color);

		if (Def.OnDeath is not null)
		{
			Action<Enemy, Actor?> fx = Def.OnDeath;
			W.Defer(() => fx(this, killer));
		}
	}

	protected override void DrawBody()
	{
		float s = Def.Scale;

		if (_spawn > 0f)
		{
			// Rising out of the floor.
			float k = 1f - (_spawn / 0.6f);
			DrawCircle(new Vector2(0, -4), 14f * s * k, new Color(Def.Color, 0.5f));
			return;
		}

		float bob = Moving ? MathF.Sin(Anim * 12f) * 1.5f : MathF.Sin(Anim * 2.5f) * 0.8f;
		float dir = Iso.ToScreen(Facing).X >= 0 ? 1f : -1f;
		Color body = Tint(Def.Color);
		Color dark = Tint(Def.Color.Darkened(0.35f));
		Color light = Tint(Def.Color.Lightened(0.3f));

		switch (Def.Shape)
		{
			case "slime":
				{
					float squash = 1f + (MathF.Sin(Anim * 5f) * 0.08f);
					DrawEllipse(new Vector2(0, -11 * squash), 16f / squash, 12f * squash, body);
					DrawEllipse(new Vector2(-4, -15 * squash), 6f, 4f, light);
					DrawCircle(new Vector2(-5 * dir, -12), 2f, Colors.Black);
					DrawCircle(new Vector2(4 * dir, -12), 2f, Colors.Black);
					break;
				}

			case "wisp":
				{
					float pulse = 1f + (MathF.Sin(Anim * 6f) * 0.12f);
					DrawCircle(new Vector2(0, -18), 13f * pulse, new Color(body, 0.25f));
					DrawCircle(new Vector2(0, -18), 8.5f * pulse, body);
					DrawCircle(new Vector2(-2, -20), 3.5f, Tint(Colors.White));
					DrawColoredPolygon([new Vector2(-6, -12), new Vector2(6, -12), new Vector2(0, 0)], new Color(body, 0.5f));
					break;
				}

			case "beetle":
				{
					for (int i = -1; i <= 1; i++)
					{
						float leg = MathF.Sin((Anim * 14f) + i) * (Moving ? 2f : 0f);
						DrawLine(new Vector2(i * 7f, -7), new Vector2((i * 9f) - 6, 1 + leg), dark, 2f);
						DrawLine(new Vector2(i * 7f, -7), new Vector2((i * 9f) + 6, 1 - leg), dark, 2f);
					}

					DrawEllipse(new Vector2(0, -9), 15f, 9f, body);
					DrawEllipse(new Vector2(-3, -12), 7f, 3f, light);
					DrawCircle(new Vector2(12 * dir, -9), 4.5f, dark);
					break;
				}

			case "imp":
				DrawColoredPolygon([new Vector2(-7, 0), new Vector2(7, 0), new Vector2(5, -18 + bob), new Vector2(-5, -18 + bob)], body);
				DrawCircle(new Vector2(0, -23 + bob), 6f, body);
				DrawColoredPolygon([new Vector2(-6, -26 + bob), new Vector2(-3, -27 + bob), new Vector2(-7, -34 + bob)], dark);
				DrawColoredPolygon([new Vector2(6, -26 + bob), new Vector2(3, -27 + bob), new Vector2(7, -34 + bob)], dark);
				DrawCircle(new Vector2(2 * dir, -24 + bob), 1.5f, new Color("ffe94a"));
				DrawLine(new Vector2(-6 * dir, -6), new Vector2(-14 * dir, -12 + bob), dark, 2f);
				break;

			case "brute":
				DrawRect(new Rect2(-9 * s, -12 * s, 7 * s, 12 * s), dark);
				DrawRect(new Rect2(2 * s, -12 * s, 7 * s, 12 * s), dark);
				DrawColoredPolygon([new Vector2(-13 * s, -30 * s + bob), new Vector2(13 * s, -30 * s + bob), new Vector2(10 * s, -10 * s), new Vector2(-10 * s, -10 * s)], body);
				DrawRect(new Rect2(-16 * s, -31 * s + bob, 9 * s, 7 * s), light);
				DrawRect(new Rect2(7 * s, -31 * s + bob, 9 * s, 7 * s), light);
				DrawRect(new Rect2(-5 * s, -38 * s + bob, 10 * s, 8 * s), dark);
				DrawRect(new Rect2(-3 * s, -35 * s + bob, 6 * s, 2 * s), new Color("ff5a3a"));
				break;

			case "boss":
				{
					Color gold = Tint(new Color("ffd24a"));
					Color coat = Tint(new Color("5a1a2a"));
					DrawColoredPolygon([new Vector2(-12 * s, 0), new Vector2(12 * s, 0), new Vector2(8 * s, -28 * s + bob), new Vector2(-8 * s, -28 * s + bob)], coat);
					DrawLine(new Vector2(0, -27 * s + bob), new Vector2(0, -2), gold, 2f);
					DrawCircle(new Vector2(0, -33 * s + bob), 6f * s, Tint(new Color("e8d0b0")));
					DrawRect(new Rect2(-8 * s, -40 * s + bob, 16 * s, 2.5f * s), Tint(new Color("101018")));
					DrawRect(new Rect2(-5 * s, -50 * s + bob, 10 * s, 10 * s), Tint(new Color("101018")));
					DrawRect(new Rect2(-5 * s, -43 * s + bob, 10 * s, 2 * s), gold);
					DrawLine(new Vector2(12 * s * dir, -22 * s + bob), new Vector2(16 * s * dir, 0), gold, 3f);
					DrawCircle(new Vector2(12 * s * dir, -23 * s + bob), 3f * s, gold);

					// Orbiting chips.
					for (int i = 0; i < 4; i++)
					{
						float a = (Anim * 2f) + (i * Mathf.Tau / 4f);
						Color chip = El.Col((Element)(1 + i));
						DrawCircle(new Vector2(MathF.Cos(a) * 26f * s, (-20f * s) + (MathF.Sin(a) * 10f * s)), 3.5f, chip);
					}

					break;
				}

			case "archer":
			case "shaman":
			case "hexer":
			default:
				{
					// Humanoids: legs, tapered torso, head, then a prop per type.
					DrawRect(new Rect2(-5, -10, 4, 10), dark);
					DrawRect(new Rect2(1, -10, 4, 10), dark);
					bool robed = Def.Shape is "shaman" or "hexer";

					if (robed)
					{
						DrawColoredPolygon([new Vector2(-10, 0), new Vector2(10, 0), new Vector2(6, -26 + bob), new Vector2(-6, -26 + bob)], body);
					}
					else
					{
						DrawColoredPolygon([new Vector2(-8, -26 + bob), new Vector2(8, -26 + bob), new Vector2(6, -9), new Vector2(-6, -9)], body);
					}

					Color skin = Def.Shape == "archer" ? Tint(new Color("efe9d6")) : Tint(new Color("d8a888"));
					DrawCircle(new Vector2(0, -31 + bob), 6f, skin);

					switch (Def.Shape)
					{
						case "archer":
							DrawCircle(new Vector2(2 * dir, -32 + bob), 1.5f, Colors.Black);
							DrawArc(new Vector2(11 * dir, -20 + bob), 10f, -1.2f, 1.2f, 10, Tint(new Color("8a6a3a")), 2f);
							break;
						case "shaman":
							DrawLine(new Vector2(11 * dir, 0), new Vector2(11 * dir, -40 + bob), dark, 2.5f);
							DrawCircle(new Vector2(11 * dir, -42 + bob), 4f, El.Col(Element.Lightning));
							DrawColoredPolygon([new Vector2(-6, -35 + bob), new Vector2(6, -35 + bob), new Vector2(0, -46 + bob)], light);
							break;
						case "hexer":
							DrawColoredPolygon([new Vector2(-8, -28 + bob), new Vector2(8, -28 + bob), new Vector2(0, -44 + bob)], dark);
							DrawCircle(new Vector2(-2, -31 + bob), 1.4f, new Color("e0a0ff"));
							DrawCircle(new Vector2(2, -31 + bob), 1.4f, new Color("e0a0ff"));
							break;
						default:
							DrawLine(new Vector2(9 * dir, -14 + bob), new Vector2(18 * dir, -30 + bob), Tint(new Color("6a4a2a")), 4f);
							DrawRect(new Rect2(-6, -38 + bob, 12, 4), dark);
							break;
					}

					break;
				}
		}
	}
}

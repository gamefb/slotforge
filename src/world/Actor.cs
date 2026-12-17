using System;
using System.Collections.Generic;
using Gamesmiths.Forge.Attributes;
using Gamesmiths.Forge.Core;
using Gamesmiths.Forge.Cues;
using Gamesmiths.Forge.Effects;
using Gamesmiths.Forge.Events;
using Gamesmiths.Forge.Godot.Core;
using Gamesmiths.Forge.Statescript;
using Godot;

namespace Slotforge;

public readonly record struct StatusView(StatusDef Def, int Stacks, float Remaining, float Total);

/// <summary>
/// Anything that fights. The node implements Forge's IForgeEntity directly, so it owns its attributes, tags, effects,
/// abilities and event bus, and the world ticks them with game time.
/// </summary>
public partial class Actor : Node2D, IForgeEntity
{
	private float _dashTime;
	private Vector2 _dashVel;
	private float _healthRegen;
	private float _energyRegen;
	private bool _lowLatched;

	public EntityAttributes Attributes { get; private set; } = null!;

	public EntityTags Tags { get; private set; } = null!;

	public EffectsManager EffectsManager { get; private set; } = null!;

	public CuesManager CuesManager { get; private set; } = null!;

	public EntityAbilities Abilities { get; private set; } = null!;

	public EventManager Events { get; private set; } = null!;

	public Variables SharedVariables { get; } = new();

	public Vector2 WPos;
	public Vector2 Facing = new(0.7071f, 0.7071f);
	public Vector2 Knock;
	public float Radius = 0.34f;
	public int Team;
	public bool Dead;
	public bool Moving;
	public float Invulnerable;
	public float Anim;
	public string DisplayName = string.Empty;
	public readonly Dictionary<string, int> DeathStacks = [];
	public List<StatusView> StatusCache = [];

	protected float FlashTimer;
	protected Color FlashColor = Colors.White;
	protected float WindupTimer;
	protected float WindupTotal;

	protected static World W => World.I;

	public bool Dashing => _dashTime > 0f;

	public bool WindingUp => WindupTimer > 0f;

	protected void InitForge(int maxHealth, int maxEnergy, int armor, string[] baseTags)
	{
		ForgeManagers managers = ForgeManagers.Instance;
		Tags = new EntityTags(managers.TagsManager.RequestTagContainer(baseTags));
		CuesManager = managers.CuesManager;
		Attributes = new EntityAttributes(this, new CombatAttributes(maxHealth, maxEnergy, armor, 100));
		EffectsManager = new EffectsManager(this, CuesManager);
		Abilities = new EntityAbilities(this);
		Events = new EventManager();
		Events.Subscribe(T.Get("event.status.expired"), OnStatusExpired);
	}

	// ---- Queries --------------------------------------------------------------------------------------------------

	public int Stat(string key) => Attributes[key].CurrentValue;

	public bool Has(string statusId) => Tags.AllTags.HasTag(StatusLibrary.Get(statusId).Tag);

	public bool HasTag(string key) => Tags.AllTags.HasTag(T.Get(key));

	public int Stacks(string statusId)
	{
		StatusDef d = StatusLibrary.Get(statusId);

		if (!Tags.AllTags.HasTag(d.Tag))
		{
			return 0;
		}

		foreach (ActiveEffectHandle h in EffectsManager.GetActiveEffects())
		{
			if (h.Effect is not null && h.Effect.EffectData.Name == d.Data.Name)
			{
				return h.StackCount;
			}
		}

		return 0;
	}

	public List<StatusView> ReadStatuses()
	{
		var list = new List<StatusView>();

		foreach (ActiveEffectHandle h in EffectsManager.GetActiveEffects())
		{
			if (h.Effect is not null && StatusLibrary.ByEffectName.TryGetValue(h.Effect.EffectData.Name, out StatusDef? d))
			{
				list.Add(new StatusView(d, h.StackCount, (float)h.RemainingDuration, (float)h.TotalDuration));
			}
		}

		return list;
	}

	// ---- Simulation -----------------------------------------------------------------------------------------------

	/// <summary>Advances Forge by game time: effect durations and periods, cooldowns, sustained abilities.</summary>
	public void TickForge(float dt)
	{
		EffectsManager.UpdateEffects(dt);
		Abilities.UpdateAbilities(dt);

		if (Dead)
		{
			return;
		}

		_healthRegen += Stat(S.HealthRegen) * dt;

		if (_healthRegen >= 1f)
		{
			int n = (int)_healthRegen;
			_healthRegen -= n;

			if (Stat(S.Health) < Stat(S.MaxHealth))
			{
				Combat.Adjust(this, S.Health, n);
			}
		}

		_energyRegen += Stat(S.EnergyRegen) * dt;

		if (_energyRegen >= 1f)
		{
			int n = (int)_energyRegen;
			_energyRegen -= n;

			if (Stat(S.Energy) < Stat(S.MaxEnergy))
			{
				Combat.Adjust(this, S.Energy, n);
			}
		}

		StatusCache = ReadStatuses();
		Anim += dt;
		FlashTimer = MathF.Max(0f, FlashTimer - dt);
		WindupTimer = MathF.Max(0f, WindupTimer - dt);
		Invulnerable = MathF.Max(0f, Invulnerable - dt);
	}

	/// <summary>Dash and knockback motion. Returns true while a dash is carrying the actor.</summary>
	protected bool UpdateForcedMotion(float dt)
	{
		if (Knock.LengthSquared() > 0.01f)
		{
			MoveBy(Knock * dt);
			Knock *= MathF.Exp(-8f * dt);
		}
		else
		{
			Knock = Vector2.Zero;
		}

		if (_dashTime > 0f)
		{
			_dashTime -= dt;
			MoveBy(_dashVel * dt);
			W.Fx.Ghost(WPos, this is Player ? new Color("9fffd0") : Colors.White);
			return true;
		}

		return false;
	}

	public void MoveBy(Vector2 delta)
	{
		WPos = W.Arena.Move(WPos, delta, Radius);
	}

	public void StartDash(Vector2 dir, float distance, float iframes)
	{
		if (dir.LengthSquared() < 0.0001f)
		{
			dir = Facing;
		}

		const float duration = 0.16f;
		_dashVel = dir.Normalized() * (distance / duration);
		_dashTime = duration;
		Invulnerable = MathF.Max(Invulnerable, iframes);
		Facing = dir.Normalized();
	}

	public void BlinkTo(Vector2 pos)
	{
		W.Fx.Puff(WPos, new Color("c8a0ff"));
		WPos = pos;
		Invulnerable = MathF.Max(Invulnerable, 0.15f);
		W.Fx.Puff(WPos, new Color("c8a0ff"));
	}

	public void Flash(Color color)
	{
		FlashTimer = 0.12f;
		FlashColor = color;
	}

	public void Windup(float seconds)
	{
		WindupTimer = seconds;
		WindupTotal = seconds;
	}

	public void CheckLowHealth(Actor? source)
	{
		float ratio = Stat(S.Health) / (float)Math.Max(1, Stat(S.MaxHealth));

		if (!_lowLatched && ratio < 0.3f && ratio > 0f)
		{
			_lowLatched = true;
			Combat.Raise(this, "event.health.low", source);
		}
		else if (_lowLatched && ratio > 0.5f)
		{
			_lowLatched = false;
		}
	}

	// ---- Hooks ----------------------------------------------------------------------------------------------------

	public virtual void NoteProc(AbilityDef def)
	{
	}

	public virtual void OnDeath(Actor? killer)
	{
	}

	/// <summary>Called by the status's Forge cue when it lands or leaves.</summary>
	public void OnStatusCue(StatusDef def, bool applied)
	{
		if (applied && !Dead && World.I is not null)
		{
			W.Fx.Text(WPos, def.Name, def.Color, 12, 0.7f);
		}
	}

	private void OnStatusExpired(EventData data)
	{
		foreach (StatusDef d in StatusLibrary.Defs.Values)
		{
			if (d.OnExpire is not null && data.EventTags.HasTag(T.Get("event.status.expired." + d.Id)))
			{
				var source = data.Source as Actor;
				Action<Actor, Actor?> fx = d.OnExpire;
				W.Defer(() => fx(this, source));
			}
		}
	}

	// ---- Drawing --------------------------------------------------------------------------------------------------

	protected virtual float BodyHeight => 40f;

	protected virtual void DrawBody()
	{
	}

	public override void _Draw()
	{
		if (Dead)
		{
			return;
		}

		bool flying = HasTag("trait.flying");
		float alpha = HasTag(T.Invisible) ? 0.35f : 1f;

		// Ground shadow.
		DrawEllipse(Vector2.Zero, Radius * 44f, Radius * 22f, new Color(0, 0, 0, 0.35f * alpha));

		if (Has("oiled"))
		{
			DrawEllipse(Vector2.Zero, Radius * 52f, Radius * 26f, new Color(0.25f, 0.18f, 0.08f, 0.7f));
		}

		if (Has("wet"))
		{
			DrawEllipseOutline(Vector2.Zero, Radius * 50f, Radius * 25f, new Color(0.3f, 0.65f, 1f, 0.9f), 2f);
		}

		if (Has("marked"))
		{
			DrawEllipseOutline(Vector2.Zero, Radius * 58f, Radius * 29f, new Color(1f, 0.3f, 0.3f, 0.9f), 2f);
		}

		Vector2 offset = flying ? new Vector2(0, -14f + (MathF.Sin(Anim * 3f) * 3f)) : Vector2.Zero;

		if (Has("prone"))
		{
			DrawSetTransform(offset + new Vector2(0, -6f), 1.35f, Vector2.One);
		}
		else if (WindupTimer > 0f && WindupTotal > 0f)
		{
			float k = 1f - (WindupTimer / WindupTotal);
			DrawSetTransform(offset, 0f, new Vector2(1f + (k * 0.12f), 1f - (k * 0.1f)));
		}
		else
		{
			DrawSetTransform(offset, 0f, Vector2.One);
		}

		Color mod = new(1, 1, 1, alpha);

		if (FlashTimer > 0f)
		{
			mod = FlashColor.Lerp(Colors.White, 0.5f);
			mod.A = alpha;
		}

		_bodyTint = mod;
		DrawBody();
		DrawSetTransform(offset, 0f, Vector2.One);
		DrawStatusOverlays();
		DrawSetTransform(Vector2.Zero, 0f, Vector2.One);
		DrawBars(offset);
	}

	private Color _bodyTint = Colors.White;

	/// <summary>Body colours go through this so hit flashes and stealth affect the whole figure.</summary>
	protected Color Tint(Color c)
	{
		if (FlashTimer > 0f)
		{
			c = c.Lerp(_bodyTint, 0.65f);
		}

		if (Has("frozen"))
		{
			c = c.Lerp(new Color("bfe8ff"), 0.6f);
		}
		else if (Has("chilled"))
		{
			c = c.Lerp(new Color("9fd8ff"), 0.3f);
		}

		if (Has("poisoned"))
		{
			c = c.Lerp(new Color("7fd03a"), 0.25f);
		}

		c.A *= _bodyTint.A;
		return c;
	}

	private void DrawStatusOverlays()
	{
		float h = BodyHeight;
		float t = Anim;

		if (Has("burning"))
		{
			for (int i = 0; i < 4; i++)
			{
				float x = -10f + (i * 7f);
				float flick = MathF.Sin((t * 11f) + (i * 2.1f));
				float fh = 12f + (flick * 5f);
				float y = -h * (0.25f + (0.18f * ((i * 7) % 3)));
				DrawColoredPolygon([new Vector2(x - 4, y), new Vector2(x + 4, y), new Vector2(x + (flick * 2f), y - fh)], new Color(1f, 0.45f, 0.1f, 0.9f));
				DrawColoredPolygon([new Vector2(x - 2, y), new Vector2(x + 2, y), new Vector2(x, y - (fh * 0.55f))], new Color(1f, 0.9f, 0.3f, 0.95f));
			}
		}

		if (Has("frozen"))
		{
			Vector2[] ice =
			[
				new(-13, 0), new(-16, -h * 0.5f), new(-7, -h - 6), new(4, -h - 10), new(14, -h * 0.75f), new(15, -h * 0.2f), new(8, 2),
			];
			DrawColoredPolygon(ice, new Color(0.75f, 0.93f, 1f, 0.5f));
			DrawPolyline([.. ice, ice[0]], new Color(1f, 1f, 1f, 0.9f), 1.5f);
			DrawLine(new Vector2(-6, -h * 0.8f), new Vector2(-2, -h * 0.3f), new Color(1, 1, 1, 0.7f), 1.5f);
		}

		if (Has("shocked") || Has("electrified"))
		{
			var rng = new RandomNumberGenerator { Seed = (ulong)((int)(t * 14f) + GetInstanceId().GetHashCode()) };

			for (int i = 0; i < 3; i++)
			{
				var a = new Vector2(rng.RandfRange(-12, 12), rng.RandfRange(-h, -4));
				Vector2 b = a + new Vector2(rng.RandfRange(-8, 8), rng.RandfRange(-8, 8));
				Vector2 c = b + new Vector2(rng.RandfRange(-8, 8), rng.RandfRange(-8, 8));
				DrawPolyline([a, b, c], new Color(1f, 0.95f, 0.4f), 1.6f);
			}
		}

		if (Has("poisoned"))
		{
			for (int i = 0; i < 3; i++)
			{
				float p = ((t * 0.9f) + (i * 0.33f)) % 1f;
				DrawCircle(new Vector2(-8f + (i * 8f), (-h * 0.4f) - (p * 22f)), 2.5f * (1f - p), new Color(0.55f, 0.9f, 0.3f, 0.9f));
			}
		}

		if (Has("bleeding"))
		{
			for (int i = 0; i < 2; i++)
			{
				float p = ((t * 1.4f) + (i * 0.5f)) % 1f;
				DrawCircle(new Vector2(-4f + (i * 9f), (-h * 0.5f) + (p * 18f)), 2f, new Color(0.85f, 0.1f, 0.1f, 1f - p));
			}
		}

		if (Has("stunned") || Has("prone"))
		{
			for (int i = 0; i < 3; i++)
			{
				float a = (t * 5f) + (i * Mathf.Tau / 3f);
				DrawCircle(new Vector2(MathF.Cos(a) * 10f, -h - 8f + (MathF.Sin(a) * 4f)), 2.2f, new Color("ffe066"));
			}
		}

		if (Has("hexed") || Has("doomed"))
		{
			float pulse = 0.6f + (0.4f * MathF.Sin(t * 6f));
			DrawArc(new Vector2(0, -h * 0.5f), 15f, 0, Mathf.Tau, 20, new Color(0.65f, 0.4f, 1f, pulse), Has("doomed") ? 3f : 1.5f);
		}

		if (Has("warded") || Stat(S.Ward) > 0)
		{
			DrawArc(new Vector2(0, -h * 0.5f), (h * 0.55f) + 4f, 0, Mathf.Tau, 24, new Color(0.6f, 0.9f, 1f, 0.75f), 1.5f);
		}

		if (Has("enraged"))
		{
			DrawArc(new Vector2(0, -h * 0.5f), (h * 0.5f) + 1f, 0, Mathf.Tau, 20, new Color(1f, 0.2f, 0.2f, 0.6f), 2f);
		}

		if (Has("blinded"))
		{
			DrawLine(new Vector2(-6, -h + 4), new Vector2(6, -h + 10), new Color(0.2f, 0.2f, 0.2f), 3f);
		}

		if (Has("feared"))
		{
			Gfx.Text(this, new Vector2(-4, -h - 12), "!", 16, new Color("c0a0ff"));
		}

		if (Has("charmed"))
		{
			Gfx.Text(this, new Vector2(-6, -h - 12), "<3", 13, new Color("ff8ad0"));
		}
	}

	private void DrawBars(Vector2 offset)
	{
		float top = -BodyHeight - 16f + offset.Y;

		if (this is not Player)
		{
			const float w = 36f;
			float hp = Stat(S.Health) / (float)Math.Max(1, Stat(S.MaxHealth));
			DrawRect(new Rect2(-(w / 2) - 1, top - 1, w + 2, 6), new Color(0, 0, 0, 0.8f));
			DrawRect(new Rect2(-w / 2, top, w * hp, 4), hp > 0.5f ? new Color("d84a3a") : new Color("ff7a2e"));
			int ward = Stat(S.Ward);

			if (ward > 0)
			{
				DrawRect(new Rect2(-w / 2, top - 3, w * MathF.Min(1f, ward / 60f), 2), new Color("a0e0ff"));
			}
		}

		// Status pips: a coloured tag per status with its stack count.
		int n = Math.Min(StatusCache.Count, 7);
		float x = -(n * 13f) / 2f;
		float y = top - 15f;

		for (int i = 0; i < n; i++)
		{
			StatusView v = StatusCache[i];
			var rect = new Rect2(x + (i * 13f), y, 12f, 11f);
			DrawRect(rect, new Color(0, 0, 0, 0.75f));
			DrawRect(rect.Grow(-1f), v.Def.Color.Darkened(v.Def.Debuff ? 0.15f : 0f));
			string label = v.Def.Max > 1 ? v.Stacks.ToString() : v.Def.Glyph[..1];
			Gfx.Text(this, rect.Position + new Vector2(2.5f, 9.5f), label, 9, Colors.Black, false);
		}
	}

	protected void DrawEllipse(Vector2 center, float rx, float ry, Color color)
	{
		const int n = 18;
		var pts = new Vector2[n];

		for (int i = 0; i < n; i++)
		{
			float a = i * Mathf.Tau / n;
			pts[i] = center + new Vector2(MathF.Cos(a) * rx, MathF.Sin(a) * ry);
		}

		DrawColoredPolygon(pts, color);
	}

	protected void DrawEllipseOutline(Vector2 center, float rx, float ry, Color color, float width)
	{
		const int n = 22;
		var pts = new Vector2[n + 1];

		for (int i = 0; i <= n; i++)
		{
			float a = i * Mathf.Tau / n;
			pts[i] = center + new Vector2(MathF.Cos(a) * rx, MathF.Sin(a) * ry);
		}

		DrawPolyline(pts, color, width);
	}
}

using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Slotforge;

/// <summary>
/// Plays the game by itself for "--demo" runs and saves screenshots of what happens. It uses exactly the inputs a
/// player has: a move direction, an aim point, button presses, and slot machine picks.
/// </summary>
public sealed class DemoBot
{
	// What the bot reaches for when the reels offer it, most wanted first.
	private static readonly string[] _wishlist =
	[
		"tidal_orb", "spark", "conductor", "frost_shard", "ice_pick", "monsoon", "chain_lightning", "ice_lance",
		"storm_call", "firebolt", "oil_flask", "fireball", "tar_sprayer", "backdraft", "coup", "capacitor",
		"livewire", "surge", "frost_nova", "static_field", "heat_sink", "venom_dart", "smite", "missiles",
		"orb_tides", "stormcaller", "stormplate", "tide_boots", "conductor_ring", "winters_bite", "frostfang",
	];

	private readonly string _dir;
	private readonly Dictionary<string, int> _seenReactions = [];
	private readonly HashSet<string> _taken = [];
	private readonly float _maxTime = 600f;
	private readonly int _health;
	private float _slotTimer;
	private bool _slotSpinShot;
	private float _choiceTimer;
	private int _slotsSeen;
	private float _roundTime;
	private int _lastRound = -1;
	private int _pendingFrames = -1;
	private string _pendingName = string.Empty;
	private Action? _afterShot;
	private float _strafe = 1f;
	private float _strafeTimer;
	private int _shots;
	private float _cooldown;
	private bool _finished;
	private bool _sheetShot;
	private bool _padded;

	public DemoBot(string[] args)
	{
		_dir = ProjectSettings.GlobalizePath("user://shots");

		foreach (string a in args)
		{
			if (a.StartsWith("--shots=", StringComparison.Ordinal))
			{
				_dir = a[8..];
			}
			else if (a.StartsWith("--demo-time=", StringComparison.Ordinal))
			{
				_maxTime = float.Parse(a[12..]);
			}
			else if (a.StartsWith("--demo-health=", StringComparison.Ordinal))
			{
				_health = int.Parse(a[14..]);
			}
		}

		DirAccess.MakeDirRecursiveAbsolute(_dir);
		GD.Print("[demo] screenshots -> " + _dir);
	}

	private static World W => World.I;

	public void Update(float dt)
	{
		if (_finished)
		{
			return;
		}

		Player p = W.Player;
		p.BotControlled = true;

		if (_health > 0 && !_padded)
		{
			_padded = true;

			// Optional padding so an unattended run gets far enough to show late-game builds.
			Combat.Adjust(p, S.MaxHealth, _health - p.Stat(S.MaxHealth));
			Combat.Adjust(p, S.Health, _health);
			GD.Print($"[demo] bot health set to {_health}");
		}

		// A queued screenshot waits a couple of frames so what triggered it is actually on screen.
		if (_pendingFrames >= 0)
		{
			if (_pendingFrames-- == 0)
			{
				Save(_pendingName);
				_afterShot?.Invoke();
				_afterShot = null;
			}

			return;
		}

		_cooldown -= dt;

		if (W.Slots.IsOpen)
		{
			Array.Fill(p.BotPress, false);
			p.BotMove = Vector2.Zero;
			HandleSlots(dt);
			return;
		}

		if (W.State == Phase.Dead || W.Clock > _maxTime || W.Round > EnemyLibrary.Rounds.Length)
		{
			Finish(W.State == Phase.Dead ? "defeated" : "finished");
			return;
		}

		if (W.Round != _lastRound)
		{
			_lastRound = W.Round;
			_roundTime = 0f;
			_sheetShot = false;
		}

		_roundTime += dt;
		Play(p, dt);
		WatchForMoments();
	}

	// ---- Combat -------------------------------------------------------------------------------------------------

	private void Play(Player p, float dt)
	{
		List<Actor> enemies = W.ActorsIn(1, p.WPos, 40f);
		Array.Fill(p.BotPress, false);

		if (enemies.Count == 0)
		{
			p.BotMove = (W.Arena.Center - p.WPos).LimitLength(1f);
			p.BotAim = p.WPos + p.Facing;
			return;
		}

		Actor nearest = enemies.OrderBy(e => e.WPos.DistanceSquaredTo(p.WPos)).First();
		float dist = nearest.WPos.DistanceTo(p.WPos);

		// Aim area spells at the thickest clump within reach.
		Actor aim = enemies
			.Where(e => e.WPos.DistanceTo(p.WPos) < 7.5f)
			.OrderByDescending(e => enemies.Count(o => o.WPos.DistanceTo(e.WPos) < 2f))
			.FirstOrDefault() ?? nearest;
		p.BotAim = aim.WPos;

		// Movement: keep a few tiles of room, circle, and drift back toward the middle of the pit.
		Vector2 away = (p.WPos - nearest.WPos).Normalized();
		var side = new Vector2(-away.Y, away.X);
		_strafeTimer -= dt;

		if (_strafeTimer <= 0f)
		{
			_strafeTimer = 1.2f + (W.Rng.NextSingle() * 1.5f);
			_strafe = -_strafe;
		}

		Vector2 move = side * _strafe * 0.8f;

		// With automatic abilities doing the work the bot kites; without them it has to wade in and swing.
		bool ranged = p.Loadout.Autos.Count > 0;
		bool hurt = p.Stat(S.Health) < p.Stat(S.MaxHealth) * 0.45f;
		float tooClose = ranged ? (hurt ? 4.2f : 3.2f) : (hurt ? 2.6f : 1.2f);
		float tooFar = ranged ? 5.5f : 1.8f;

		if (dist < tooClose)
		{
			move += away * 1.6f;
		}
		else if (dist > tooFar)
		{
			move -= away * 1.2f;
		}

		// Sidestep incoming shots and back out of wind-ups, the way a player would.
		foreach (Projectile shot in W.Projectiles)
		{
			Vector2 toMe = p.WPos - shot.Pos;

			if (shot.TargetTeam == 0 && toMe.Length() < 3.5f && shot.Vel.Normalized().Dot(toMe.Normalized()) > 0.75f)
			{
				Vector2 perp = shot.Vel.Normalized().Orthogonal();
				move += perp * (perp.Dot(toMe) >= 0f ? 2.2f : -2.2f);
			}
		}

		foreach (Actor e in enemies)
		{
			if (e.WindingUp && e.WPos.DistanceTo(p.WPos) < 2.4f)
			{
				move += (p.WPos - e.WPos).Normalized() * 2.5f;
			}
		}

		Vector2 toCenter = W.Arena.Center - p.WPos;

		if (toCenter.Length() > 6.5f)
		{
			move += toCenter.Normalized() * 1.6f;
		}

		// Pick the heading closest to what it wants that doesn't walk through fire, gas, live water or oil.
		Vector2 want = move.LengthSquared() > 0.01f ? move.Normalized() : Vector2.Zero;
		Vector2 bestDir = want;
		float bestScore = float.MinValue;

		for (int i = 0; i < 12; i++)
		{
			float a = i * Mathf.Tau / 12f;
			var dir = new Vector2(MathF.Cos(a), MathF.Sin(a));
			float score = dir.Dot(want) - Hazard(p.WPos + (dir * 0.7f)) - (Hazard(p.WPos + (dir * 1.5f)) * 0.6f);

			if (!W.Arena.Walkable(p.WPos + (dir * 0.8f)))
			{
				score -= 3f;
			}

			if (score > bestScore)
			{
				bestScore = score;
				bestDir = dir;
			}
		}

		p.BotMove = want == Vector2.Zero && Hazard(p.WPos) <= 0f ? Vector2.Zero : bestDir;

		// Buttons: melee when something is in reach, spells when there is a target, dash when crowded.
		p.BotPress[0] = dist < 2.1f;
		int close = enemies.Count(e => e.WPos.DistanceTo(p.WPos) < 2.0f);
		p.BotPress[6] = close >= 2 || (dist < 1.4f && p.Stat(S.Health) < p.Stat(S.MaxHealth) * 0.5f);

		for (int slot = 1; slot <= 5; slot++)
		{
			if (p.Loadout.Buttons[slot] is not { } id)
			{
				continue;
			}

			AbilityDef def = AbilityLibrary.Get(id);
			bool selfBuff = def.Id is "sanctuary" or "ignite_blade" or "rime_blade" or "charged_blade" or "envenom" or "time_warp";
			bool nova = def.Id is "frost_nova" or "thunderclap" or "whirlwind" or "sunburst" or "meltdown" or "shield_bash";
			bool blink = def.Tags.Contains("mobility");

			if (blink)
			{
				p.BotPress[slot] = close >= 2;
			}
			else if (nova)
			{
				p.BotPress[slot] = enemies.Count(e => e.WPos.DistanceTo(p.WPos) < 2.3f) >= 1;
			}
			else if (selfBuff)
			{
				p.BotPress[slot] = dist < 6f;
			}
			else
			{
				p.BotPress[slot] = aim.WPos.DistanceTo(p.WPos) < 7.5f;
			}
		}
	}

	private static float Hazard(Vector2 at)
	{
		float h = W.Surfaces.At(at) switch
		{
			SurfaceType.Fire or SurfaceType.Poison or SurfaceType.Electrified => 2.5f,
			SurfaceType.Oil or SurfaceType.Ice => 1.2f,
			SurfaceType.Water or SurfaceType.Steam => 0.5f,
			_ => 0f,
		};

		// Marked ground: an attack is about to land there.
		foreach ((Vector2 center, float radius, double _) in W.Telegraphs)
		{
			if (at.DistanceTo(center) < radius + 0.4f)
			{
				h += 4f;
			}
		}

		return h;
	}

	// ---- Slot machine -------------------------------------------------------------------------------------------

	private void HandleSlots(float dt)
	{
		SlotMachine slots = W.Slots;

		if (slots.Spinning)
		{
			_slotTimer += dt;

			if (!_slotSpinShot && _slotTimer > 0.75f && _slotsSeen < 1)
			{
				_slotSpinShot = true;
				Queue("payout_opening_spinning");
			}

			_choiceTimer = 0f;
			return;
		}

		if (slots.NeedsRebind)
		{
			slots.Rebind(1 + W.Rng.Next(5));
			return;
		}

		if (!slots.CanChoose)
		{
			return;
		}

		_choiceTimer += dt;

		if (_choiceTimer < 0.5f)
		{
			return;
		}

		int best = 0;
		float bestScore = float.MinValue;

		for (int i = 0; i < 3; i++)
		{
			Reward r = slots.Results[i]!;
			float score = (int)r.Rarity * 1.5f;
			int wish = Array.IndexOf(_wishlist, r.Id);

			if (wish >= 0)
			{
				score += 14f - (wish * 0.35f);
			}

			if (r.Ability is { } a)
			{
				score += W.Player.Loadout.Owns(a.Id) ? 1f : 2.5f;
				score += a.Trigger.Kind == TriggerKind.Auto ? 2f : 0f;
				score += a.Trigger.Kind == TriggerKind.Button && W.Player.Loadout.Buttons.Skip(1).Take(5).All(b => b is not null) ? -3f : 0f;
			}
			else if (r.Gear is { } g)
			{
				score += g.Grants.Count > 0 ? 2f : 0f;
				score += W.Player.Loadout.Gear.ContainsKey(g.Slot) && !(g.Slot == GearSlot.Ring && W.Player.Loadout.SecondRing is null) ? -2.5f : 1.5f;
			}

			if (score > bestScore)
			{
				bestScore = score;
				best = i;
			}
		}

		// Nothing wanted on the reels and gold to spare: pull the lever again.
		if (!slots.Jackpot && bestScore < 7f && W.Gold >= slots.RespinCost && slots.RespinCost <= 30 && slots.Respin())
		{
			return;
		}

		Reward pick = slots.Results[best]!;
		string stage = W.Round == 0 ? "opening" : slots.Stage == 0 ? "abilities" : "gear";
		GD.Print($"[demo] round {W.Round} {stage}: " + string.Join(" | ", slots.Results.Select(r => r!.Name)) +
			$"  -> takes {(slots.Jackpot ? "ALL (jackpot)" : pick.Name)}");
		int index = best;
		_slotsSeen++;
		_slotTimer = 0f;

		if (_slotsSeen <= 7 || slots.Jackpot)
		{
			Queue($"payout_round{W.Round}_{stage}", 2, () => W.Slots.Choose(index));
		}
		else
		{
			slots.Choose(index);
		}
	}

	// ---- Screenshots --------------------------------------------------------------------------------------------

	private void WatchForMoments()
	{
		if (_cooldown > 0f)
		{
			return;
		}

		// A reaction the run hasn't shown yet is always worth a picture.
		foreach ((string id, int count) in W.RunStats.Reactions)
		{
			int seen = _seenReactions.GetValueOrDefault(id);

			if (count > seen)
			{
				_seenReactions[id] = count;

				if (seen == 0 && _shots < 40 && id is not ("douse" or "quench" or "flux" or "thaw"))
				{
					Queue($"round{W.Round}_reaction_{id}", 3);
					return;
				}
			}
		}

		if (!_sheetShot && _roundTime > 5f && W.Round is 3 or 5)
		{
			_sheetShot = true;
			W.Hud.ShowSheet = true;
			Queue($"round{W.Round}_character_sheet", 2, () => W.Hud.ShowSheet = false);
			return;
		}

		if (_roundTime > 4f && W.EnemiesAlive >= 3 && !_seenReactions.ContainsKey("shot_round_" + W.Round))
		{
			_seenReactions["shot_round_" + W.Round] = 1;
			Queue($"round{W.Round}_combat");
		}
	}

	private void Queue(string name, int frames = 2, Action? after = null)
	{
		_pendingName = name;
		_pendingFrames = frames;
		_afterShot = after;
		_cooldown = 1.2f;
	}

	private void Save(string name)
	{
		Image img = W.GetViewport().GetTexture().GetImage();
		string path = $"{_dir}/{_shots:00}_{name}.png";
		img.SavePng(path);
		_shots++;
		GD.Print($"[demo] t={W.Clock:0.0}s shot {path}");
	}

	private void Finish(string why)
	{
		_finished = true;
		Save("final_" + why);
		Player p = W.Player;
		GD.Print($"[demo] {why} at t={W.Clock:0.0}s, round {W.Round}, kills {W.RunStats.Kills}, " +
			$"damage dealt {W.RunStats.DamageDealt}, taken {W.RunStats.DamageTaken}, health {p.Stat(S.Health)}/{p.Stat(S.MaxHealth)}");
		GD.Print("[demo] abilities: " + string.Join(", ", p.Loadout.Order.Select(o => $"{o.Def.Name} {o.Level}")));
		GD.Print("[demo] gear: " + string.Join(", ", p.Loadout.AllGear().Select(g => g.Def.Name)));
		GD.Print("[demo] reactions: " + string.Join(", ", W.RunStats.Reactions.OrderByDescending(r => r.Value).Select(r => $"{r.Key} x{r.Value}")));
		GD.Print("[demo] damage taken from: " + string.Join(", ", W.RunStats.TakenFrom.OrderByDescending(r => r.Value).Take(16).Select(r => $"{r.Key} {r.Value}")));
		GD.Print("[demo] casts: " + string.Join(", ", W.RunStats.Casts.OrderByDescending(r => r.Value).Take(40).Select(r => $"{r.Key} x{r.Value}")));
		W.GetTree().Quit();
	}
}

using System;
using System.Collections.Generic;
using Godot;

namespace Slotforge;

public sealed class RunStats
{
	public long DamageDealt;
	public long DamageTaken;
	public int Kills;
	public readonly Dictionary<string, int> Reactions = [];
	public readonly Dictionary<string, int> Casts = [];

	public readonly Dictionary<string, int> TakenFrom = [];

	public void NoteDamage(Actor? src, Actor tgt, int amount, string how = "")
	{
		if (tgt.Team == 0)
		{
			DamageTaken += amount;
			string key = (src?.DisplayName ?? "environment") + (how.Length > 0 ? " (" + how + ")" : string.Empty);
			TakenFrom[key] = TakenFrom.GetValueOrDefault(key) + amount;
		}
		else if (src is null || src.Team == 0)
		{
			DamageDealt += amount;
		}
	}

	public void NoteReaction(string id)
	{
		Reactions[id] = Reactions.GetValueOrDefault(id) + 1;
		World.I.Log(Combat.ReactionInfo[id].Name);
	}

	public void NoteCast(AbilityDef def)
	{
		Casts[def.Id] = Casts.GetValueOrDefault(def.Id) + 1;
	}
}

public enum Phase
{
	Fighting,
	Cleared,
	Reward,
	Dead,
}

/// <summary>
/// The running game: owns the arena, actors, projectiles and surfaces, steps the simulation, and runs the
/// round -> slot machine -> round loop.
/// </summary>
public partial class World : Node2D
{
	private readonly Queue<Action> _deferred = new();
	private readonly List<(double At, Action Run)> _delayed = [];
	private readonly List<(string Id, double At)> _spawns = [];
	private float _senseTimer;
	private float _brazierTimer;
	private float _shake;

	public static World I { get; private set; } = null!;

	public Random Rng = new(7);
	public Arena Arena = null!;
	public Surfaces Surfaces = null!;
	public Player Player = null!;
	public readonly List<Actor> Actors = [];
	public readonly List<Projectile> Projectiles = [];
	public readonly List<(string Text, double At)> LogLines = [];

	/// <summary>Areas an enemy has marked for an incoming attack: (centre, radius, time it lands).</summary>
	public readonly List<(Vector2 Center, float Radius, double Until)> Telegraphs = [];
	public RunStats RunStats = new();

	public GroundLayer Ground = null!;
	public Node2D Entities = null!;
	public FxLayer Fx = null!;
	public Hud Hud = null!;
	public SlotMachine Slots = null!;
	public Camera2D Cam = null!;

	public Phase State = Phase.Fighting;
	public int Round;
	public int Gold;
	public double Clock;
	public float PhaseTimer;
	public string Banner = string.Empty;
	public float BannerTimer;
	public float TimeScale = 1f;
	public bool Headless;

	/// <summary>Sandbox worlds (self-test, scripted scenes) skip the round and reward flow.</summary>
	public bool Sandbox;
	public static int DeferredErrors;

	public int Loop => Math.Max(0, Round - 1) / EnemyLibrary.Rounds.Length;

	public string RoundTitle => Round <= 0
		? "The Opening Hand"
		: EnemyLibrary.Rounds[(Round - 1) % EnemyLibrary.Rounds.Length].Title;

	public int EnemiesAlive
	{
		get
		{
			int n = 0;

			foreach (Actor a in Actors)
			{
				if (a is Enemy && !a.Dead)
				{
					n++;
				}
			}

			return n + _spawns.Count;
		}
	}

	public void Init(int seed, bool headless)
	{
		I = this;
		Headless = headless;
		Rng = new Random(seed);
		Arena = new Arena();
		Surfaces = new Surfaces(Arena);

		Ground = new GroundLayer { Name = "Ground" };
		AddChild(Ground);

		Entities = new Node2D { Name = "Entities", YSortEnabled = true };
		AddChild(Entities);

		Fx = new FxLayer { Name = "Fx", ZIndex = 10 };
		AddChild(Fx);

		foreach (Vector2I p in Arena.Pillars)
		{
			Entities.AddChild(new Prop { Tile = p, Brazier = false, Position = Iso.ToScreen(new Vector2(p.X + 0.5f, p.Y + 0.5f)) });
		}

		foreach (Vector2I p in Arena.Braziers)
		{
			Entities.AddChild(new Prop { Tile = p, Brazier = true, Position = Iso.ToScreen(new Vector2(p.X + 0.5f, p.Y + 0.5f)) });
		}

		Player = new Player { Name = "Player" };
		Entities.AddChild(Player);
		Player.Setup(Arena.Center);
		Actors.Add(Player);

		Cam = new Camera2D { Name = "Camera", Position = Iso.ToScreen(Player.WPos), Zoom = new Vector2(1.3f, 1.3f) };
		AddChild(Cam);
		Cam.MakeCurrent();

		var ui = new CanvasLayer { Name = "UI" };
		AddChild(ui);
		Hud = new Hud { Name = "Hud" };
		ui.AddChild(Hud);
		Slots = new SlotMachine { Name = "SlotMachine" };
		ui.AddChild(Slots);

		// Level dressing: a pool to fight in and a spill waiting for a spark.
		Surfaces.Paint(new Vector2(12f, 17.5f), 2.3f, SurfaceType.Water, 99999f);
		Surfaces.Paint(new Vector2(12f, 6f), 2.0f, SurfaceType.Oil, 99999f);
	}

	// ---- Scheduling -----------------------------------------------------------------------------------------------

	/// <summary>Queues game logic to run at the next safe point (never inside a Forge callback).</summary>
	public void Defer(Action action) => _deferred.Enqueue(action);

	public void Delay(float seconds, Action action)
	{
		if (seconds <= 0f)
		{
			Defer(action);
		}
		else
		{
			_delayed.Add((Clock + seconds, action));
		}
	}

	public void Drain()
	{
		int guard = 0;

		while (_deferred.Count > 0 && guard++ < 4000)
		{
			Action a = _deferred.Dequeue();

			try
			{
				a();
			}
			catch (Exception e)
			{
				DeferredErrors++;
				GD.PushError("Deferred action failed: " + e);
			}
		}
	}

	public void Shake(float amount) => _shake = MathF.Max(_shake, amount);

	public void Log(string line)
	{
		LogLines.Add((line, Clock));

		if (LogLines.Count > 7)
		{
			LogLines.RemoveAt(0);
		}
	}

	public void ShowBanner(string text, float seconds = 2.2f)
	{
		Banner = text;
		BannerTimer = seconds;
	}

	// ---- Queries --------------------------------------------------------------------------------------------------

	public List<Actor> ActorsIn(int team, Vector2 center, float radius)
	{
		var result = new List<Actor>();

		foreach (Actor a in Actors)
		{
			if (!a.Dead && a.Team == team && a.WPos.DistanceTo(center) <= radius + (a.Radius * 0.5f)
				&& !(a is Enemy { Spawning: true }))
			{
				result.Add(a);
			}
		}

		return result;
	}

	public Actor? Nearest(int team, Vector2 from, float range, Func<Actor, bool>? pred)
	{
		Actor? best = null;
		float bestD = range * range;

		foreach (Actor a in Actors)
		{
			if (a.Dead || a.Team != team || a is Enemy { Spawning: true } || (pred is not null && !pred(a)))
			{
				continue;
			}

			float d = a.WPos.DistanceSquaredTo(from);

			if (d <= bestD)
			{
				bestD = d;
				best = a;
			}
		}

		return best;
	}

	// ---- Rounds ---------------------------------------------------------------------------------------------------

	public void StartRound(int round)
	{
		Round = round;
		State = Phase.Fighting;
		(string title, (string Id, int Count)[] spawns) = EnemyLibrary.Rounds[(round - 1) % EnemyLibrary.Rounds.Length];
		ShowBanner($"ROUND {round}  -  {title.ToUpperInvariant()}");
		double at = Clock + 1.0;

		foreach ((string id, int count) in spawns)
		{
			for (int i = 0; i < count + (Loop * 2); i++)
			{
				_spawns.Add((id, at));
				at += id == "croupier" ? 0.0 : 0.45;
			}
		}

		Combat.Raise(Player, "event.round.start");
		Drain();
	}

	public Enemy SpawnEnemy(string id, Vector2 at)
	{
		var e = new Enemy { Name = id };
		Entities.AddChild(e);
		e.Setup(EnemyLibrary.Defs[id], at, Round, Loop);
		e.Position = Iso.ToScreen(at);
		Actors.Add(e);
		Fx.Puff(at, e.Def.Color);
		return e;
	}

	public void OnActorDied(Actor victim, Actor? killer)
	{
		if (victim is Enemy enemy)
		{
			RunStats.Kills++;
			int gold = enemy.Def.Gold + Rng.Next(3);
			Gold += gold;
			Fx.Text(victim.WPos, "+" + gold + "g", new Color("ffd700"), 12, 0.9f);
		}
		else if (victim is Player)
		{
			State = Phase.Dead;
			ShowBanner("YOU BUSTED  -  press ENTER to deal again", 9999f);
		}
	}

	// ---- Frame ----------------------------------------------------------------------------------------------------

	public override void _Process(double delta)
	{
		float dt = (float)Math.Min(delta, 0.05) * TimeScale;
		Main.Instance?.Bot?.Update(dt);

		if (State != Phase.Reward)
		{
			Step(dt);
		}

		UpdateView(dt);
	}

	public override void _UnhandledInput(InputEvent @event)
	{
		if (@event is InputEventKey { Pressed: true, Echo: false } key)
		{
			if (key.Keycode == Key.Tab)
			{
				Hud.ShowSheet = !Hud.ShowSheet;
			}
			else if (key.Keycode == Key.Enter && State == Phase.Dead)
			{
				Main.Instance?.Restart();
			}
		}
	}

	/// <summary>One simulation step. Forge is ticked here, with game time, for every actor.</summary>
	public void Step(float dt)
	{
		Clock += dt;

		Player.Control(dt);
		Drain();

		foreach (Actor a in Actors.ToArray())
		{
			(a as Enemy)?.Think(dt);
		}

		Drain();

		foreach (Actor a in Actors.ToArray())
		{
			a.TickForge(dt);
		}

		Combat.FlushDots();
		Drain();

		UpdateProjectiles(dt);
		Drain();

		Surfaces.Update(dt);
		UpdateBraziers(dt);
		Drain();

		if (!Player.Dead)
		{
			Sense(dt);
			FireAutos();
			Drain();
		}

		RunDelayed();
		Drain();

		Telegraphs.RemoveAll(t => t.Until < Clock);
		Cleanup();
		UpdateRound(dt);
	}

	/// <summary>Raises "an enemy near you has X" events so Forge can trigger the abilities listening for them.</summary>
	private void Sense(float dt)
	{
		_senseTimer -= dt;

		if (_senseTimer > 0f)
		{
			return;
		}

		_senseTimer = 0.25f;
		var done = new HashSet<string>();

		foreach ((string key, float range) in Player.Loadout.Senses.ToArray())
		{
			if (!done.Add(key))
			{
				continue;
			}

			Actor? e = Nearest(1, Player.WPos, range, a => a.HasTag(key));

			if (e is not null)
			{
				Combat.Raise(Player, T.Sense(key), e);
			}
		}
	}

	private void FireAutos()
	{
		foreach (OwnedAbility o in Player.Loadout.Autos.ToArray())
		{
			if (o.Handle is not null && Nearest(1, Player.WPos, o.Def.Range * Player.Stat(S.AreaSize) / 100f, null) is not null)
			{
				o.Handle.TryActivate(out _);
			}
		}
	}

	private void RunDelayed()
	{
		if (_delayed.Count == 0)
		{
			return;
		}

		for (int i = 0; i < _delayed.Count; i++)
		{
			if (_delayed[i].At <= Clock)
			{
				_deferred.Enqueue(_delayed[i].Run);
				_delayed.RemoveAt(i);
				i--;
			}
		}
	}

	private void UpdateBraziers(float dt)
	{
		_brazierTimer -= dt;

		if (_brazierTimer > 0f)
		{
			return;
		}

		_brazierTimer = 1f;

		foreach (Vector2I b in Arena.Braziers)
		{
			Surfaces.Touch(new Vector2(b.X + 0.5f, b.Y + 0.5f), 1.6f, Element.Fire);
		}
	}

	private void UpdateProjectiles(float dt)
	{
		for (int i = Projectiles.Count - 1; i >= 0; i--)
		{
			Projectile p = Projectiles[i];

			if (p.Homing && p.HomingTarget is { Dead: false } ht)
			{
				float speed = p.Vel.Length();
				Vector2 want = (ht.WPos - p.Pos).Normalized() * speed;
				p.Vel = p.Vel.Lerp(want, MathF.Min(1f, 7f * dt)).Normalized() * speed;
			}

			p.Trail.Add(p.Pos);

			if (p.Trail.Count > 6)
			{
				p.Trail.RemoveAt(0);
			}

			p.Pos += p.Vel * dt;
			p.Life -= dt;

			if (p.TickEvery > 0f)
			{
				p.TickTimer += dt;

				if (p.TickTimer >= p.TickEvery)
				{
					p.TickTimer = 0f;
					p.OnTick?.Invoke(p.Pos);
				}
			}

			bool end = p.Life <= 0f || !Arena.Walkable(p.Pos);

			if (!end && !p.NoCollide)
			{
				foreach (Actor a in Actors.ToArray())
				{
					if (a.Dead || a.Team != p.TargetTeam || a.Invulnerable > 0f || p.Hit.Contains(a)
						|| a is Enemy { Spawning: true })
					{
						continue;
					}

					if (a.WPos.DistanceTo(p.Pos) <= p.Radius + a.Radius)
					{
						p.Hit.Add(a);
						p.OnHit?.Invoke(a);
						p.Pierce--;

						if (p.Pierce < 0)
						{
							end = true;
							break;
						}
					}
				}
			}

			if (end)
			{
				p.OnEnd?.Invoke(p.Pos);
				Projectiles.Remove(p);
			}
		}
	}

	private void Cleanup()
	{
		for (int i = Actors.Count - 1; i >= 0; i--)
		{
			Actor a = Actors[i];

			if (a.Dead && a is Enemy)
			{
				Actors.RemoveAt(i);
				a.QueueFree();
			}
		}
	}

	private void UpdateRound(float dt)
	{
		BannerTimer -= dt;

		if (Sandbox)
		{
			return;
		}

		for (int i = 0; i < _spawns.Count; i++)
		{
			if (_spawns[i].At <= Clock)
			{
				string id = _spawns[i].Id;
				_spawns.RemoveAt(i);
				i--;
				SpawnEnemy(id, id == "croupier" ? Arena.Center + new Vector2(-4f, -4f) : Arena.RandomEdgePoint(Rng));
			}
		}

		if (State == Phase.Fighting && EnemiesAlive == 0)
		{
			State = Phase.Cleared;
			PhaseTimer = 1.4f;
			ShowBanner(Round % EnemyLibrary.Rounds.Length == 0 ? "THE HOUSE FOLDS  -  JACKPOT" : "ROUND CLEARED", 1.4f);
			Combat.Raise(Player, "event.round.end");
			Combat.Heal(Player, Player.Stat(S.MaxHealth) * 0.3f);
			Projectiles.Clear();
		}
		else if (State == Phase.Cleared)
		{
			PhaseTimer -= dt;

			if (PhaseTimer <= 0f && !Player.Dead)
			{
				State = Phase.Reward;
				Slots.Open(Round);
			}
		}
	}

	/// <summary>Called by the slot machine once the player has taken their prize.</summary>
	public void RewardTaken()
	{
		StartRound(Round + 1);
	}

	private void UpdateView(float dt)
	{
		foreach (Actor a in Actors)
		{
			a.Position = Iso.ToScreen(a.WPos);
			a.QueueRedraw();
		}

		Fx.Advance(State == Phase.Reward ? 0f : dt);
		Fx.QueueRedraw();
		Ground.QueueRedraw();
		Hud.Advance(dt);
		Hud.QueueRedraw();
		Slots.Advance(dt);
		Slots.QueueRedraw();

		Vector2 target = Iso.ToScreen(Player.WPos) + new Vector2(0, -20f);
		Cam.Position = Cam.Position.Lerp(target, MathF.Min(1f, 6f * dt));

		if (_shake > 0.1f)
		{
			Cam.Offset = new Vector2((GD.Randf() - 0.5f) * _shake * 2f, (GD.Randf() - 0.5f) * _shake * 2f);
			_shake *= MathF.Exp(-9f * dt);
		}
		else
		{
			Cam.Offset = Vector2.Zero;
		}
	}
}

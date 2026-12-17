using System;
using Godot;

namespace Slotforge;

/// <summary>
/// Ground surfaces on the tile grid. Surfaces apply statuses to whoever stands in them and transform when another
/// surface or element touches them (oil ignites, water freezes or electrifies, fire and water make steam...).
/// </summary>
public sealed class Surfaces(Arena arena)
{
	private static readonly (int X, int Y)[] _neighbours = [(1, 0), (-1, 0), (0, 1), (0, -1)];

	private readonly SurfaceType[,] _type = new SurfaceType[arena.Width, arena.Height];
	private readonly float[,] _time = new float[arena.Width, arena.Height];
	private readonly Actor?[,] _owner = new Actor?[arena.Width, arena.Height];
	private float _statusTick;
	private float _spreadTick;

	public int Width => arena.Width;

	public int Height => arena.Height;

	public SurfaceType Get(int x, int y) => _type[x, y];

	public float TimeLeft(int x, int y) => _time[x, y];

	public SurfaceType At(Vector2 w)
	{
		int x = (int)MathF.Floor(w.X);
		int y = (int)MathF.Floor(w.Y);
		return arena.InBounds(x, y) ? _type[x, y] : SurfaceType.None;
	}

	public void Clear()
	{
		Array.Clear(_type);
		Array.Clear(_time);
		Array.Clear(_owner);
		Array.Clear(_revert);
	}

	public void Paint(Vector2 center, float radius, SurfaceType type, float duration, Actor? owner = null)
	{
		ForCells(center, radius, (x, y) => PaintCell(x, y, type, duration, owner));
	}

	/// <summary>An element washing over an area changes the surfaces there without laying down a new one.</summary>
	public void Touch(Vector2 center, float radius, Element el, Actor? owner = null)
	{
		ForCells(center, radius, (x, y) =>
		{
			SurfaceType cur = _type[x, y];

			switch (el)
			{
				case Element.Fire:
					if (cur == SurfaceType.Oil)
					{
						Set(x, y, SurfaceType.Fire, 6f, owner);
					}
					else if (cur == SurfaceType.Ice)
					{
						Set(x, y, SurfaceType.Water, 6f, owner);
					}
					else if (cur == SurfaceType.Poison)
					{
						Explode(x, y, owner);
					}

					break;
				case Element.Cold:
					if (cur is SurfaceType.Water or SurfaceType.Electrified)
					{
						Set(x, y, SurfaceType.Ice, 8f, owner);
					}
					else if (cur == SurfaceType.Fire)
					{
						Set(x, y, SurfaceType.Steam, 2f, owner);
					}

					break;
				case Element.Lightning:
					if (cur == SurfaceType.Water)
					{
						float remaining = _time[x, y];
						Set(x, y, SurfaceType.Electrified, 3f, owner);
						_revert[x, y] = MathF.Max(2f, remaining - 3f);
					}

					break;
			}
		});
	}

	private readonly float[,] _revert = new float[arena.Width, arena.Height];

	public void Update(float dt)
	{
		for (int x = 0; x < Width; x++)
		{
			for (int y = 0; y < Height; y++)
			{
				if (_type[x, y] == SurfaceType.None)
				{
					continue;
				}

				_time[x, y] -= dt;

				if (_time[x, y] <= 0f)
				{
					if (_type[x, y] == SurfaceType.Electrified && _revert[x, y] > 0f)
					{
						Set(x, y, SurfaceType.Water, _revert[x, y], _owner[x, y]);
						_revert[x, y] = 0f;
					}
					else
					{
						_type[x, y] = SurfaceType.None;
						_owner[x, y] = null;
					}
				}
			}
		}

		_spreadTick += dt;

		if (_spreadTick >= 0.3f)
		{
			_spreadTick = 0f;
			SpreadFire();
		}

		_statusTick += dt;

		if (_statusTick >= 0.5f)
		{
			_statusTick = 0f;
			ApplyToActors();
		}
	}

	private void SpreadFire()
	{
		var ignite = new System.Collections.Generic.List<(int, int, Actor?)>();

		for (int x = 0; x < Width; x++)
		{
			for (int y = 0; y < Height; y++)
			{
				if (_type[x, y] != SurfaceType.Fire)
				{
					continue;
				}

				foreach ((int dx, int dy) in _neighbours)
				{
					int nx = x + dx;
					int ny = y + dy;

					if (arena.InBounds(nx, ny) && _type[nx, ny] == SurfaceType.Oil)
					{
						ignite.Add((nx, ny, _owner[x, y]));
					}
				}
			}
		}

		foreach ((int x, int y, Actor? owner) in ignite)
		{
			Set(x, y, SurfaceType.Fire, 6f, owner);
		}
	}

	private void ApplyToActors()
	{
		World w = World.I;

		foreach (Actor a in w.Actors.ToArray())
		{
			if (a.Dead || a.HasTag("trait.flying") || a.Invulnerable > 0f)
			{
				continue;
			}

			int x = (int)MathF.Floor(a.WPos.X);
			int y = (int)MathF.Floor(a.WPos.Y);

			if (!arena.InBounds(x, y))
			{
				continue;
			}

			// Surfaces hurt everyone, but only credit their owner for what they do to the other side.
			Actor? owner = _owner[x, y];
			Actor? credit = owner is not null && !owner.Dead && owner.Team != a.Team ? owner : null;

			switch (_type[x, y])
			{
				case SurfaceType.Water:
					Combat.ApplyStatus(credit, a, "wet");
					break;
				case SurfaceType.Oil:
					Combat.ApplyStatus(credit, a, "oiled");
					break;
				case SurfaceType.Fire:
					Combat.ApplyStatus(credit, a, "burning");
					Combat.Damage(credit, a, 2f, Element.Fire, Dmg.Reaction | Dmg.NoCrit);
					break;
				case SurfaceType.Ice:
					Combat.ApplyStatus(credit, a, "chilled");

					if (a.Moving && w.Rng.NextSingle() < 0.12f && Combat.ApplyStatus(credit, a, "prone"))
					{
						w.Fx.Text(a.WPos, "slipped!", new Color("bfefff"), 13);
					}

					break;
				case SurfaceType.Poison:
					Combat.ApplyStatus(credit, a, "poisoned");
					break;
				case SurfaceType.Electrified:
					Combat.ApplyStatus(credit, a, "wet");
					Combat.Damage(credit, a, 4f, Element.Lightning, Dmg.Reaction | Dmg.NoCrit);
					break;
				case SurfaceType.Steam:
					Combat.ApplyStatus(credit, a, "blinded");
					break;
			}
		}
	}

	private void PaintCell(int x, int y, SurfaceType incoming, float duration, Actor? owner)
	{
		SurfaceType cur = _type[x, y];

		switch (incoming)
		{
			case SurfaceType.Fire:
				switch (cur)
				{
					case SurfaceType.Oil:
						Set(x, y, SurfaceType.Fire, MathF.Max(duration, 6f), owner);
						break;
					case SurfaceType.Water:
					case SurfaceType.Electrified:
						Set(x, y, SurfaceType.Steam, 3f, owner);
						break;
					case SurfaceType.Ice:
						Set(x, y, SurfaceType.Water, 6f, owner);
						break;
					case SurfaceType.Poison:
						Explode(x, y, owner);
						break;
					default:
						Set(x, y, SurfaceType.Fire, duration, owner);
						break;
				}

				break;
			case SurfaceType.Water:
				switch (cur)
				{
					case SurfaceType.Fire:
						Set(x, y, SurfaceType.Steam, 3f, owner);
						break;
					case SurfaceType.Ice:
						break;
					case SurfaceType.Electrified:
						_revert[x, y] = MathF.Max(_revert[x, y], duration);
						break;
					default:
						Set(x, y, SurfaceType.Water, MathF.Max(duration, cur == SurfaceType.Water ? _time[x, y] : 0f), owner);
						break;
				}

				break;
			case SurfaceType.Oil:
				if (cur == SurfaceType.Fire)
				{
					Set(x, y, SurfaceType.Fire, MathF.Max(_time[x, y], 6f), owner);
				}
				else if (cur is not (SurfaceType.Water or SurfaceType.Electrified or SurfaceType.Ice))
				{
					Set(x, y, SurfaceType.Oil, duration, owner);
				}

				break;
			case SurfaceType.Ice:
				if (cur == SurfaceType.Fire)
				{
					Set(x, y, SurfaceType.Water, 4f, owner);
				}
				else
				{
					Set(x, y, SurfaceType.Ice, duration, owner);
				}

				break;
			case SurfaceType.Poison:
				if (cur == SurfaceType.Fire)
				{
					Explode(x, y, owner);
				}
				else if (cur is SurfaceType.None or SurfaceType.Poison or SurfaceType.Steam)
				{
					Set(x, y, SurfaceType.Poison, duration, owner);
				}

				break;
			case SurfaceType.Steam:
				if (cur is SurfaceType.None or SurfaceType.Steam)
				{
					Set(x, y, SurfaceType.Steam, duration, owner);
				}

				break;
			case SurfaceType.Electrified:
				if (cur == SurfaceType.Water)
				{
					float remaining = _time[x, y];
					Set(x, y, SurfaceType.Electrified, duration, owner);
					_revert[x, y] = MathF.Max(2f, remaining - duration);
				}

				break;
		}
	}

	/// <summary>Poison gas meeting fire: a blast that hurts everyone nearby and sets off neighbouring gas.</summary>
	private void Explode(int x, int y, Actor? owner)
	{
		if (_type[x, y] != SurfaceType.Poison)
		{
			return;
		}

		_type[x, y] = SurfaceType.None;
		World w = World.I;
		var center = new Vector2(x + 0.5f, y + 0.5f);
		w.Fx.Burst(center, 1.0f, new Color("c8ff5a"));

		foreach (Actor a in w.Actors.ToArray())
		{
			if (!a.Dead && a.WPos.DistanceTo(center) <= 1.1f)
			{
				Actor? credit = owner is not null && owner.Team != a.Team ? owner : null;
				Combat.Damage(credit, a, 10f, Element.Fire, Dmg.Reaction | Dmg.NoCrit | Dmg.NoReact);
			}
		}

		foreach ((int dx, int dy) in _neighbours)
		{
			int nx = x + dx;
			int ny = y + dy;

			if (arena.InBounds(nx, ny) && _type[nx, ny] == SurfaceType.Poison)
			{
				w.Delay(0.08f, () => Explode(nx, ny, owner));
			}
		}
	}

	private void Set(int x, int y, SurfaceType type, float duration, Actor? owner)
	{
		_type[x, y] = type;
		_time[x, y] = duration;
		_owner[x, y] = owner;

		if (type != SurfaceType.Electrified)
		{
			_revert[x, y] = 0f;
		}
	}

	private void ForCells(Vector2 center, float radius, Action<int, int> action)
	{
		int x0 = (int)MathF.Floor(center.X - radius);
		int x1 = (int)MathF.Floor(center.X + radius);
		int y0 = (int)MathF.Floor(center.Y - radius);
		int y1 = (int)MathF.Floor(center.Y + radius);
		float r2 = radius * radius;

		for (int x = x0; x <= x1; x++)
		{
			for (int y = y0; y <= y1; y++)
			{
				if (!arena.InBounds(x, y) || !arena.Walkable(x, y))
				{
					continue;
				}

				var c = new Vector2(x + 0.5f, y + 0.5f);

				if (c.DistanceSquaredTo(center) <= r2 || (x == (int)MathF.Floor(center.X) && y == (int)MathF.Floor(center.Y)))
				{
					action(x, y);
				}
			}
		}
	}
}

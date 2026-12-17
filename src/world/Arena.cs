using System;
using System.Collections.Generic;
using Godot;

namespace Slotforge;

/// <summary>Isometric projection: world space is a square tile grid, the screen shows it as 2:1 diamonds.</summary>
public static class Iso
{
	public const float HalfW = 32f;
	public const float HalfH = 16f;

	public static Vector2 ToScreen(Vector2 w) => new((w.X - w.Y) * HalfW, (w.X + w.Y) * HalfH);

	public static Vector2 ToWorld(Vector2 s) => new(((s.X / HalfW) + (s.Y / HalfH)) * 0.5f, ((s.Y / HalfH) - (s.X / HalfW)) * 0.5f);

	/// <summary>A world-space circle, as the screen-space ellipse it projects to.</summary>
	public static Vector2[] Circle(Vector2 center, float radius, int points = 28)
	{
		var result = new Vector2[points];

		for (int i = 0; i < points; i++)
		{
			float a = i * Mathf.Tau / points;
			result[i] = ToScreen(center + (new Vector2(MathF.Cos(a), MathF.Sin(a)) * radius));
		}

		return result;
	}

	public static Vector2[] Tile(int x, int y, float inset = 0f)
	{
		Vector2 c = ToScreen(new Vector2(x + 0.5f, y + 0.5f));
		float w = HalfW - (inset * 2f);
		float h = HalfH - inset;
		return [c + new Vector2(0, -h), c + new Vector2(w, 0), c + new Vector2(0, h), c + new Vector2(-w, 0)];
	}
}

public enum TileKind : byte
{
	Void,
	Floor,
	Pillar,
	Brazier,
}

/// <summary>The demo level: an octagonal pit with pillars for cover and braziers that light anything flammable.</summary>
public sealed class Arena
{
	public const int Size = 24;

	private readonly TileKind[,] _tiles = new TileKind[Size, Size];

	public int Width => Size;

	public int Height => Size;

	public Vector2 Center => new(Size * 0.5f, Size * 0.5f);

	public List<Vector2I> Pillars { get; } = [];

	public List<Vector2I> Braziers { get; } = [];

	public Arena()
	{
		float c = (Size - 1) * 0.5f;

		for (int x = 0; x < Size; x++)
		{
			for (int y = 0; y < Size; y++)
			{
				float dx = MathF.Abs(x - c);
				float dy = MathF.Abs(y - c);
				bool inside = dx <= 10.5f && dy <= 10.5f && dx + dy <= 16.5f;
				_tiles[x, y] = inside ? TileKind.Floor : TileKind.Void;
			}
		}

		foreach (Vector2I p in new Vector2I[] { new(7, 7), new(16, 7), new(7, 16), new(16, 16) })
		{
			_tiles[p.X, p.Y] = TileKind.Pillar;
			Pillars.Add(p);
		}

		foreach (Vector2I p in new Vector2I[] { new(4, 12), new(19, 11) })
		{
			_tiles[p.X, p.Y] = TileKind.Brazier;
			Braziers.Add(p);
		}
	}

	public TileKind Kind(int x, int y) => InBounds(x, y) ? _tiles[x, y] : TileKind.Void;

	public bool InBounds(int x, int y) => x >= 0 && y >= 0 && x < Size && y < Size;

	public bool Walkable(int x, int y) => InBounds(x, y) && _tiles[x, y] == TileKind.Floor;

	public bool Walkable(Vector2 w) => Walkable((int)MathF.Floor(w.X), (int)MathF.Floor(w.Y));

	private bool Fits(Vector2 w, float r)
	{
		return Walkable(w + new Vector2(r, 0)) && Walkable(w + new Vector2(-r, 0))
			&& Walkable(w + new Vector2(0, r)) && Walkable(w + new Vector2(0, -r));
	}

	/// <summary>Moves with sliding collision against blocked tiles.</summary>
	public Vector2 Move(Vector2 from, Vector2 delta, float radius)
	{
		Vector2 pos = from;
		var stepX = new Vector2(pos.X + delta.X, pos.Y);

		if (Fits(stepX, radius))
		{
			pos = stepX;
		}

		var stepY = new Vector2(pos.X, pos.Y + delta.Y);

		if (Fits(stepY, radius))
		{
			pos = stepY;
		}

		return pos;
	}

	/// <summary>The furthest walkable point along a straight line; used by blinks and dashes.</summary>
	public Vector2 LastWalkable(Vector2 from, Vector2 to)
	{
		Vector2 best = from;
		const int steps = 24;

		for (int i = 1; i <= steps; i++)
		{
			Vector2 p = from.Lerp(to, i / (float)steps);

			if (Fits(p, 0.3f))
			{
				best = p;
			}
		}

		return best;
	}

	public Vector2 RandomEdgePoint(Random rng)
	{
		for (int i = 0; i < 200; i++)
		{
			float a = rng.NextSingle() * Mathf.Tau;
			Vector2 p = Center + (new Vector2(MathF.Cos(a), MathF.Sin(a)) * (8.5f + (rng.NextSingle() * 2.5f)));

			if (Fits(p, 0.45f))
			{
				return p;
			}
		}

		return Center;
	}

	public Vector2 RandomPoint(Random rng, float maxRadius)
	{
		for (int i = 0; i < 200; i++)
		{
			float a = rng.NextSingle() * Mathf.Tau;
			Vector2 p = Center + (new Vector2(MathF.Cos(a), MathF.Sin(a)) * (rng.NextSingle() * maxRadius));

			if (Fits(p, 0.45f))
			{
				return p;
			}
		}

		return Center;
	}
}

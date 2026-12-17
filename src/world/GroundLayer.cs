using System;
using Godot;

namespace Slotforge;

/// <summary>Draws the floor tiles and whatever surface lies on each one.</summary>
public partial class GroundLayer : Node2D
{
	private float _t;

	public override void _Process(double delta) => _t += (float)delta;

	public override void _Draw()
	{
		World w = World.I;
		Arena arena = w.Arena;

		// Platform sides first so the floor sits on a slab.
		for (int x = 0; x < arena.Width; x++)
		{
			for (int y = 0; y < arena.Height; y++)
			{
				if (arena.Kind(x, y) == TileKind.Void)
				{
					continue;
				}

				Vector2[] d = Iso.Tile(x, y);
				var drop = new Vector2(0, 22f);

				if (arena.Kind(x, y + 1) == TileKind.Void)
				{
					DrawColoredPolygon([d[3], d[2], d[2] + drop, d[3] + drop], new Color("1d1a26"));
				}

				if (arena.Kind(x + 1, y) == TileKind.Void)
				{
					DrawColoredPolygon([d[2], d[1], d[1] + drop, d[2] + drop], new Color("14121c"));
				}
			}
		}

		for (int x = 0; x < arena.Width; x++)
		{
			for (int y = 0; y < arena.Height; y++)
			{
				if (arena.Kind(x, y) == TileKind.Void)
				{
					continue;
				}

				Vector2[] d = Iso.Tile(x, y);
				bool alt = ((x + y) & 1) == 0;
				float n = Noise(x, y);
				Color floor = (alt ? new Color("3a3644") : new Color("332f3d")).Lightened(n * 0.06f);

				// A felt-green ring in the middle: this is a casino pit, after all.
				float dc = new Vector2(x + 0.5f, y + 0.5f).DistanceTo(arena.Center);

				if (dc < 4.2f)
				{
					floor = (alt ? new Color("23493c") : new Color("1f4236")).Lightened(n * 0.05f);
				}
				else if (dc < 4.9f)
				{
					floor = new Color("8a6f2e");
				}

				DrawColoredPolygon(d, floor);
				DrawPolyline([d[0], d[1], d[2], d[3], d[0]], new Color(0, 0, 0, 0.18f), 1f);

				SurfaceType s = w.Surfaces.Get(x, y);

				if (s != SurfaceType.None)
				{
					DrawSurface(x, y, s, w.Surfaces.TimeLeft(x, y));
				}
			}
		}
	}

	private static float Noise(int x, int y)
	{
		uint h = (uint)((x * 73856093) ^ (y * 19349663));
		h ^= h >> 13;
		h *= 0x5bd1e995;
		h ^= h >> 15;
		return (h & 0xff) / 255f;
	}

	private void DrawSurface(int x, int y, SurfaceType s, float timeLeft)
	{
		Vector2[] d = Iso.Tile(x, y, 1f);
		Vector2 c = Iso.ToScreen(new Vector2(x + 0.5f, y + 0.5f));
		float fade = Mathf.Clamp(timeLeft / 1.2f, 0.25f, 1f);
		float n = Noise(x, y);
		float wave = MathF.Sin((_t * 2.5f) + (n * 6.28f));

		switch (s)
		{
			case SurfaceType.Water:
				DrawColoredPolygon(d, new Color(0.18f, 0.45f, 0.85f, 0.62f * fade));
				DrawLine(c + new Vector2(-12 + (wave * 3f), -2), c + new Vector2(2 + (wave * 3f), -2), new Color(0.7f, 0.9f, 1f, 0.6f * fade), 1.5f);
				DrawLine(c + new Vector2(-2 - (wave * 3f), 5), c + new Vector2(12 - (wave * 3f), 5), new Color(0.7f, 0.9f, 1f, 0.4f * fade), 1.5f);
				break;
			case SurfaceType.Oil:
				DrawColoredPolygon(d, new Color(0.12f, 0.09f, 0.05f, 0.85f * fade));
				DrawCircle(c + new Vector2(-6 + (wave * 2f), -2), 3f, new Color(0.55f, 0.4f, 0.75f, 0.35f * fade));
				DrawCircle(c + new Vector2(8, 3), 2f, new Color(0.3f, 0.6f, 0.55f, 0.35f * fade));
				break;
			case SurfaceType.Fire:
				DrawColoredPolygon(d, new Color(0.9f, 0.3f, 0.05f, 0.55f * fade));

				for (int i = 0; i < 3; i++)
				{
					float fx = -14f + (i * 14f) + (n * 6f);
					float flick = MathF.Sin((_t * 10f) + (i * 2.3f) + (n * 9f));
					float fh = (13f + (flick * 5f)) * fade;
					Vector2 b = c + new Vector2(fx, 4f - (i % 2 * 6f));
					DrawColoredPolygon([b + new Vector2(-5, 0), b + new Vector2(5, 0), b + new Vector2(flick * 2f, -fh)], new Color(1f, 0.5f, 0.1f, 0.9f));
					DrawColoredPolygon([b + new Vector2(-2.5f, 0), b + new Vector2(2.5f, 0), b + new Vector2(0, -fh * 0.55f)], new Color(1f, 0.92f, 0.35f, 0.95f));
				}

				break;
			case SurfaceType.Ice:
				DrawColoredPolygon(d, new Color(0.72f, 0.92f, 1f, 0.72f * fade));
				DrawLine(c + new Vector2(-14, 0), c + new Vector2(-2, -5), new Color(1, 1, 1, 0.8f * fade), 1.5f);
				DrawLine(c + new Vector2(3, 4), c + new Vector2(13, 0), new Color(1, 1, 1, 0.6f * fade), 1.5f);
				break;
			case SurfaceType.Poison:
				DrawColoredPolygon(d, new Color(0.35f, 0.7f, 0.15f, 0.5f * fade));

				for (int i = 0; i < 3; i++)
				{
					float p = ((_t * 0.6f) + (i * 0.33f) + n) % 1f;
					DrawCircle(c + new Vector2(-10f + (i * 10f), 2f - (p * 16f)), 4f * (1f - (p * 0.6f)), new Color(0.6f, 0.95f, 0.3f, 0.5f * (1f - p) * fade));
				}

				break;
			case SurfaceType.Electrified:
				{
					DrawColoredPolygon(d, new Color(0.3f, 0.6f, 1f, 0.6f * fade));
					var rng = new RandomNumberGenerator { Seed = (ulong)((int)(_t * 12f) + (x * 31) + (y * 57)) };

					for (int i = 0; i < 2; i++)
					{
						Vector2 a = c + new Vector2(rng.RandfRange(-18, 18), rng.RandfRange(-8, 8));
						Vector2 b = a + new Vector2(rng.RandfRange(-10, 10), rng.RandfRange(-6, 6));
						Vector2 e = b + new Vector2(rng.RandfRange(-10, 10), rng.RandfRange(-6, 6));
						DrawPolyline([a, b, e], new Color(1f, 1f, 0.6f, 0.95f), 1.6f);
					}

					break;
				}

			case SurfaceType.Steam:
				for (int i = 0; i < 3; i++)
				{
					float p = ((_t * 0.45f) + (i * 0.33f) + n) % 1f;
					DrawCircle(c + new Vector2(-9f + (i * 9f), -4f - (p * 22f)), 9f + (p * 6f), new Color(0.9f, 0.93f, 1f, 0.22f * (1f - p) * fade));
				}

				break;
		}
	}
}

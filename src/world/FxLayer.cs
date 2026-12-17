using System;
using System.Collections.Generic;
using Godot;

namespace Slotforge;

/// <summary>Short-lived visual effects and projectiles, drawn over the actors. Purely cosmetic.</summary>
public partial class FxLayer : Node2D
{
	private enum Kind
	{
		Text,
		Callout,
		Ring,
		Burst,
		Bolt,
		Cone,
		Slash,
		Pillar,
		Zone,
		Telegraph,
		Shards,
		Puff,
		Ghost,
		Orbit,
	}

	private sealed class Item
	{
		public Kind Kind;
		public Vector2 A;
		public Vector2 B;
		public float R;
		public float Half;
		public Color C;
		public float T;
		public float Life = 0.4f;
		public string Text = string.Empty;
		public int Size = 14;
		public float Seed;
		public Actor? Actor;
	}

	private readonly List<Item> _items = [];
	private int _jitter;
	private float _clock;

	private void Add(Item item)
	{
		if (World.I.Headless)
		{
			return;
		}

		item.Seed = _jitter++ * 0.618f;
		_items.Add(item);

		if (_items.Count > 400)
		{
			_items.RemoveAt(0);
		}
	}

	public void Text(Vector2 at, string text, Color color, int size = 14, float life = 0.9f) =>
		Add(new Item { Kind = Kind.Text, A = at, Text = text, C = color, Size = size, Life = life });

	public void DamageText(Actor target, int amount, Element el, bool crit, bool minor)
	{
		Color c = El.Col(el);
		string text = crit ? amount + "!" : amount.ToString();
		Add(new Item { Kind = Kind.Text, A = target.WPos, Text = text, C = c, Size = crit ? 22 : minor ? 13 : 16, Life = crit ? 1.1f : 0.8f });
	}

	public void Callout(Vector2 at, string text, Color color) =>
		Add(new Item { Kind = Kind.Callout, A = at, Text = text, C = color, Size = 19, Life = 1.25f });

	public void Ring(Vector2 at, float radius, Color color) =>
		Add(new Item { Kind = Kind.Ring, A = at, R = radius, C = color, Life = 0.38f });

	public void Burst(Vector2 at, float radius, Color color) =>
		Add(new Item { Kind = Kind.Burst, A = at, R = radius, C = color, Life = 0.42f });

	public void Bolt(Vector2 from, Vector2 to, Color color) =>
		Add(new Item { Kind = Kind.Bolt, A = from, B = to, C = color, Life = 0.22f });

	public void Cone(Vector2 at, Vector2 aim, float range, float half, Color color) =>
		Add(new Item { Kind = Kind.Cone, A = at, B = aim, R = range, Half = half, C = color, Life = 0.2f });

	public void Slash(Vector2 at, Color color) =>
		Add(new Item { Kind = Kind.Slash, A = at, C = color, Life = 0.2f });

	public void Pillar(Vector2 at, Color color) =>
		Add(new Item { Kind = Kind.Pillar, A = at, C = color, Life = 0.4f });

	public void Zone(Vector2 at, float radius, float duration, Color color) =>
		Add(new Item { Kind = Kind.Zone, A = at, R = radius, C = color, Life = duration });

	public void Telegraph(Vector2 at, float radius, float time, Color color)
	{
		World.I.Telegraphs.Add((at, radius, World.I.Clock + time));
		Add(new Item { Kind = Kind.Telegraph, A = at, R = radius, C = color, Life = time });
	}

	public void Shards(Vector2 at, Color color) =>
		Add(new Item { Kind = Kind.Shards, A = at, C = color, Life = 0.5f });

	public void Puff(Vector2 at, Color color) =>
		Add(new Item { Kind = Kind.Puff, A = at, C = color, Life = 0.35f });

	public void Ghost(Vector2 at, Color color) =>
		Add(new Item { Kind = Kind.Ghost, A = at, C = color, Life = 0.22f });

	public void Orbit(Actor actor, Color color) =>
		Add(new Item { Kind = Kind.Orbit, Actor = actor, C = color, Life = 0.7f });

	public void Advance(float dt)
	{
		_clock += dt;

		for (int i = _items.Count - 1; i >= 0; i--)
		{
			_items[i].T += dt;

			if (_items[i].T >= _items[i].Life)
			{
				_items.RemoveAt(i);
			}
		}
	}

	public override void _Draw()
	{
		// Ground-hugging effects first, then projectiles, then text on top.
		foreach (Item it in _items)
		{
			float k = it.T / it.Life;

			switch (it.Kind)
			{
				case Kind.Zone:
					{
						Vector2[] pts = Iso.Circle(it.A, it.R, 36);
						float a = MathF.Min(1f, (it.Life - it.T) * 2f);
						DrawColoredPolygon(pts, new Color(it.C, 0.12f * a));
						DrawPolyline([.. pts, pts[0]], new Color(it.C, 0.8f * a), 2f);

						for (int i = 0; i < 6; i++)
						{
							float ang = (_clock * 1.5f) + (i * Mathf.Tau / 6f);
							Vector2 p = Iso.ToScreen(it.A + (new Vector2(MathF.Cos(ang), MathF.Sin(ang)) * it.R * 0.7f));
							DrawCircle(p + new Vector2(0, -10f - (MathF.Sin((_clock * 5f) + i) * 6f)), 2.5f, new Color(it.C, 0.8f * a));
						}

						break;
					}

				case Kind.Telegraph:
					{
						Vector2[] outer = Iso.Circle(it.A, it.R, 32);
						DrawPolyline([.. outer, outer[0]], new Color(it.C, 0.9f), 2f);
						DrawColoredPolygon(Iso.Circle(it.A, MathF.Max(0.05f, it.R * k), 28), new Color(it.C, 0.28f));
						break;
					}

				case Kind.Ring:
					{
						Vector2[] pts = Iso.Circle(it.A, it.R * (0.25f + (0.75f * k)), 32);
						DrawPolyline([.. pts, pts[0]], new Color(it.C, 1f - k), 3f);
						break;
					}

				case Kind.Burst:
					{
						DrawColoredPolygon(Iso.Circle(it.A, it.R * (0.5f + (0.5f * k)), 30), new Color(it.C, 0.5f * (1f - k)));
						Vector2[] pts = Iso.Circle(it.A, it.R, 32);
						DrawPolyline([.. pts, pts[0]], new Color(it.C.Lightened(0.4f), 1f - k), 2.5f);
						break;
					}

				case Kind.Cone:
					{
						var pts = new List<Vector2> { Iso.ToScreen(it.A) };

						for (int i = 0; i <= 10; i++)
						{
							float ang = -it.Half + (i * it.Half * 2f / 10f);
							pts.Add(Iso.ToScreen(it.A + (it.B.Rotated(ang) * it.R)));
						}

						DrawColoredPolygon([.. pts], new Color(it.C, 0.45f * (1f - k)));
						break;
					}

				case Kind.Puff:
					DrawCircle(Iso.ToScreen(it.A) + new Vector2(0, -14), 8f + (k * 18f), new Color(it.C, 0.5f * (1f - k)));
					break;

				case Kind.Ghost:
					DrawCircle(Iso.ToScreen(it.A) + new Vector2(0, -18), 11f, new Color(it.C, 0.3f * (1f - k)));
					break;
			}
		}

		foreach (Projectile p in World.I.Projectiles)
		{
			Color c = El.Col(p.El);
			var lift = new Vector2(0, -18);
			Vector2 s = Iso.ToScreen(p.Pos) + lift;

			for (int i = 1; i < p.Trail.Count; i++)
			{
				float a = i / (float)p.Trail.Count;
				DrawLine(Iso.ToScreen(p.Trail[i - 1]) + lift, Iso.ToScreen(p.Trail[i]) + lift, new Color(c, a * 0.6f), p.Size * a);
			}

			DrawCircle(Iso.ToScreen(p.Pos), p.Size * 0.9f, new Color(0, 0, 0, 0.25f));
			DrawCircle(s, p.Size * 1.9f, new Color(c, 0.25f));
			DrawCircle(s, p.Size, c);
			DrawCircle(s + new Vector2(-1, -1), p.Size * 0.45f, c.Lightened(0.6f));
		}

		foreach (Item it in _items)
		{
			float k = it.T / it.Life;

			switch (it.Kind)
			{
				case Kind.Bolt:
					{
						Vector2 a = Iso.ToScreen(it.A) + new Vector2(0, -22);
						Vector2 b = Iso.ToScreen(it.B) + new Vector2(0, -18);
						var rng = new RandomNumberGenerator { Seed = (ulong)(it.Seed * 1000f) + (ulong)(it.T * 40f) };
						var pts = new Vector2[7];
						Vector2 n = (b - a).Orthogonal().Normalized();

						for (int i = 0; i < 7; i++)
						{
							float f = i / 6f;
							float off = i is 0 or 6 ? 0f : rng.RandfRange(-9f, 9f);
							pts[i] = a.Lerp(b, f) + (n * off);
						}

						DrawPolyline(pts, new Color(it.C, 0.45f * (1f - k)), 6f);
						DrawPolyline(pts, new Color(it.C.Lightened(0.6f), 1f - (k * 0.6f)), 2f);
						break;
					}

				case Kind.Slash:
					{
						Vector2 c = Iso.ToScreen(it.A) + new Vector2(0, -20);
						DrawArc(c, 16f, -2.4f + (k * 2f), -0.6f + (k * 2f), 10, new Color(it.C, 1f - k), 4f);
						break;
					}

				case Kind.Pillar:
					{
						Vector2 c = Iso.ToScreen(it.A);
						float w = 14f * (1f - k);
						DrawRect(new Rect2(c.X - w, c.Y - 170, w * 2f, 170), new Color(it.C, 0.35f * (1f - k)));
						DrawRect(new Rect2(c.X - (w * 0.4f), c.Y - 170, w * 0.8f, 170), new Color(1, 1, 1, 0.8f * (1f - k)));
						Vector2[] ring = Iso.Circle(it.A, 0.6f, 20);
						DrawPolyline([.. ring, ring[0]], new Color(it.C, 1f - k), 2f);
						break;
					}

				case Kind.Shards:
					for (int i = 0; i < 9; i++)
					{
						float ang = (i * Mathf.Tau / 9f) + it.Seed;
						Vector2 dir = new(MathF.Cos(ang), MathF.Sin(ang) * 0.5f);
						Vector2 c = Iso.ToScreen(it.A) + new Vector2(0, -18) + (dir * (10f + (k * 44f)));
						DrawColoredPolygon([c + new Vector2(-3, 3), c + new Vector2(3, 3), c + (dir * 9f)], new Color(it.C.Lightened(0.3f), 1f - k));
					}

					break;

				case Kind.Orbit:
					if (it.Actor is { Dead: false } actor)
					{
						for (int i = 0; i < 3; i++)
						{
							float ang = (_clock * 7f) + (i * Mathf.Tau / 3f);
							Vector2 c = Iso.ToScreen(actor.WPos + (new Vector2(MathF.Cos(ang), MathF.Sin(ang)) * 1.5f)) + new Vector2(0, -14);
							DrawCircle(c, 6f, new Color(it.C, 0.3f));
							DrawCircle(c, 3.2f, it.C.Lightened(0.3f));
						}
					}

					break;
			}
		}

		foreach (Item it in _items)
		{
			if (it.Kind is not (Kind.Text or Kind.Callout))
			{
				continue;
			}

			float k = it.T / it.Life;
			float alpha = k < 0.7f ? 1f : 1f - ((k - 0.7f) / 0.3f);
			bool callout = it.Kind == Kind.Callout;
			float jx = callout ? 0f : (((it.Seed * 7.3f) % 1f) - 0.5f) * 34f;
			float rise = callout ? 64f + (k * 26f) : 40f + (((it.Seed * 3.7f) % 1f) * 22f) + (k * 34f);
			float w = Gfx.Width(it.Text, it.Size);
			Vector2 pos = Iso.ToScreen(it.A) + new Vector2(jx - (w / 2f), -rise);
			float pop = callout && k < 0.12f ? 1f + ((0.12f - k) * 3f) : 1f;
			Gfx.Text(this, pos, it.Text, (int)(it.Size * pop), new Color(it.C, alpha));
		}
	}
}

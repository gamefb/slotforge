using System;
using Godot;

namespace Slotforge;

/// <summary>A blocking piece of scenery (pillar or brazier), y-sorted with the actors.</summary>
public partial class Prop : Node2D
{
	private float _t;

	public Vector2I Tile;
	public bool Brazier;

	public override void _Process(double delta)
	{
		_t += (float)delta;

		if (Brazier)
		{
			QueueRedraw();
		}
	}

	public override void _Draw()
	{
		float h = Brazier ? 20f : 58f;
		Color top = Brazier ? new Color("4a4038") : new Color("6f6a78");
		Color left = top.Darkened(0.35f);
		Color right = top.Darkened(0.55f);

		// Position is the tile centre; draw an extruded diamond.
		Vector2 n = new(0, -Iso.HalfH);
		Vector2 e = new(Iso.HalfW, 0);
		Vector2 s = new(0, Iso.HalfH);
		Vector2 w = new(-Iso.HalfW, 0);
		var up = new Vector2(0, -h);

		DrawColoredPolygon([w, s, s + up, w + up], left);
		DrawColoredPolygon([s, e, e + up, s + up], right);
		DrawColoredPolygon([n + up, e + up, s + up, w + up], top);
		DrawPolyline([n + up, e + up, s + up, w + up, n + up], top.Lightened(0.25f), 1.5f);

		if (!Brazier)
		{
			DrawLine(w + (up * 0.5f), s + (up * 0.5f), left.Darkened(0.2f), 1f);
			DrawLine(s + (up * 0.5f), e + (up * 0.5f), right.Darkened(0.2f), 1f);
			return;
		}

		// Coals and flame.
		DrawColoredPolygon([(n * 0.6f) + up, (e * 0.6f) + up, (s * 0.6f) + up, (w * 0.6f) + up], new Color("ff7a2e"));

		for (int i = 0; i < 5; i++)
		{
			float x = -12f + (i * 6f);
			float flick = MathF.Sin((_t * 9f) + (i * 1.7f));
			float fh = 16f + (flick * 6f) + (i == 2 ? 8f : 0f);
			Vector2 b = up + new Vector2(x, 0);
			DrawColoredPolygon([b + new Vector2(-4, 0), b + new Vector2(4, 0), b + new Vector2(flick * 2f, -fh)], new Color(1f, 0.5f, 0.12f, 0.9f));
			DrawColoredPolygon([b + new Vector2(-2, 0), b + new Vector2(2, 0), b + new Vector2(0, -fh * 0.5f)], new Color(1f, 0.92f, 0.4f));
		}

		DrawCircle(up + new Vector2(0, -8), 34f, new Color(1f, 0.5f, 0.1f, 0.06f + (0.02f * MathF.Sin(_t * 7f))));
	}
}

using System;
using Godot;

namespace Slotforge;

/// <summary>Immediate-mode drawing helpers shared by the world and the UI. All art in the game is drawn in code.</summary>
public static class Gfx
{
	public static Font Font => ThemeDB.FallbackFont;

	public static void Text(
		CanvasItem c, Vector2 pos, string text, int size, Color color, bool outline = true,
		HorizontalAlignment align = HorizontalAlignment.Left, float width = -1f)
	{
		if (outline)
		{
			c.DrawStringOutline(Font, pos, text, align, width, size, Math.Max(3, size / 4), new Color(0, 0, 0, color.A * 0.9f));
		}

		c.DrawString(Font, pos, text, align, width, size, color);
	}

	public static float Width(string text, int size) => Font.GetStringSize(text, HorizontalAlignment.Left, -1, size).X;

	public static void Paragraph(CanvasItem c, Vector2 pos, string text, float width, int size, Color color, int maxLines = -1)
	{
		c.DrawMultilineString(Font, pos, text, HorizontalAlignment.Left, width, size, maxLines, color);
	}

	public static void Panel(CanvasItem c, Rect2 rect, Color fill, Color border, float borderWidth = 2f)
	{
		c.DrawRect(rect, fill);
		c.DrawRect(rect, border, false, borderWidth);
	}

	public static void Bar(CanvasItem c, Rect2 rect, float ratio, Color fill, Color back)
	{
		c.DrawRect(rect.Grow(2f), new Color(0, 0, 0, 0.85f));
		c.DrawRect(rect, back);
		c.DrawRect(new Rect2(rect.Position, new Vector2(rect.Size.X * Mathf.Clamp(ratio, 0f, 1f), rect.Size.Y)), fill);
	}

	/// <summary>Simple vector icons, drawn centred on <paramref name="p"/> at roughly <paramref name="s"/> pixels tall.</summary>
	public static void Glyph(CanvasItem c, string kind, Vector2 p, float s, Color col)
	{
		float u = s / 2f;

		switch (kind)
		{
			case "flame":
				c.DrawColoredPolygon([p + new Vector2(0, -u), p + new Vector2(u * 0.75f, u * 0.2f), p + new Vector2(u * 0.4f, u), p + new Vector2(-u * 0.4f, u), p + new Vector2(-u * 0.75f, u * 0.2f)], col);
				c.DrawColoredPolygon([p + new Vector2(0, -u * 0.2f), p + new Vector2(u * 0.35f, u * 0.5f), p + new Vector2(0, u * 0.9f), p + new Vector2(-u * 0.35f, u * 0.5f)], col.Lightened(0.5f));
				break;
			case "snow":
				for (int i = 0; i < 3; i++)
				{
					float a = i * Mathf.Pi / 3f;
					var d = new Vector2(MathF.Cos(a), MathF.Sin(a)) * u;
					c.DrawLine(p - d, p + d, col, MathF.Max(2f, s * 0.1f));
				}

				c.DrawCircle(p, u * 0.22f, col.Lightened(0.4f));
				break;
			case "bolt":
				c.DrawColoredPolygon([p + new Vector2(u * 0.3f, -u), p + new Vector2(-u * 0.55f, u * 0.15f), p + new Vector2(-u * 0.05f, u * 0.15f), p + new Vector2(-u * 0.3f, u), p + new Vector2(u * 0.55f, -u * 0.2f), p + new Vector2(u * 0.05f, -u * 0.2f)], col);
				break;
			case "drop":
				c.DrawCircle(p + new Vector2(0, u * 0.3f), u * 0.6f, col);
				c.DrawColoredPolygon([p + new Vector2(0, -u), p + new Vector2(u * 0.55f, u * 0.1f), p + new Vector2(-u * 0.55f, u * 0.1f)], col);
				break;
			case "sun":
				c.DrawCircle(p, u * 0.5f, col);

				for (int i = 0; i < 8; i++)
				{
					float a = i * Mathf.Tau / 8f;
					var d = new Vector2(MathF.Cos(a), MathF.Sin(a));
					c.DrawLine(p + (d * u * 0.68f), p + (d * u), col, MathF.Max(1.5f, s * 0.08f));
				}

				break;
			case "moon":
				c.DrawCircle(p, u * 0.8f, col);
				c.DrawCircle(p + new Vector2(u * 0.38f, -u * 0.22f), u * 0.68f, new Color(0.08f, 0.08f, 0.12f));
				break;
			case "star":
				{
					var pts = new Vector2[10];

					for (int i = 0; i < 10; i++)
					{
						float a = (-Mathf.Pi / 2f) + (i * Mathf.Tau / 10f);
						pts[i] = p + (new Vector2(MathF.Cos(a), MathF.Sin(a)) * (i % 2 == 0 ? u : u * 0.42f));
					}

					c.DrawColoredPolygon(pts, col);
					break;
				}

			case "sword":
				c.DrawLine(p + new Vector2(-u * 0.6f, u * 0.6f), p + new Vector2(u * 0.75f, -u * 0.75f), col, MathF.Max(2.5f, s * 0.14f));
				c.DrawLine(p + new Vector2(-u * 0.75f, u * 0.1f), p + new Vector2(-u * 0.1f, u * 0.75f), col.Darkened(0.3f), MathF.Max(2f, s * 0.11f));
				break;
			case "shield":
				c.DrawColoredPolygon([p + new Vector2(-u * 0.7f, -u * 0.8f), p + new Vector2(u * 0.7f, -u * 0.8f), p + new Vector2(u * 0.7f, u * 0.1f), p + new Vector2(0, u), p + new Vector2(-u * 0.7f, u * 0.1f)], col);
				c.DrawLine(p + new Vector2(0, -u * 0.6f), p + new Vector2(0, u * 0.7f), col.Darkened(0.35f), 2f);
				break;
			case "boot":
				c.DrawColoredPolygon([p + new Vector2(-u * 0.4f, -u), p + new Vector2(u * 0.1f, -u), p + new Vector2(u * 0.15f, u * 0.2f), p + new Vector2(u * 0.85f, u * 0.5f), p + new Vector2(u * 0.85f, u), p + new Vector2(-u * 0.5f, u)], col);
				break;
			case "flask":
				c.DrawRect(new Rect2(p + new Vector2(-u * 0.2f, -u), new Vector2(u * 0.4f, u * 0.7f)), col);
				c.DrawColoredPolygon([p + new Vector2(-u * 0.2f, -u * 0.35f), p + new Vector2(u * 0.2f, -u * 0.35f), p + new Vector2(u * 0.75f, u), p + new Vector2(-u * 0.75f, u)], col);
				break;
			case "pick":
				c.DrawLine(p + new Vector2(-u * 0.7f, u * 0.8f), p + new Vector2(u * 0.4f, -u * 0.5f), col.Darkened(0.3f), MathF.Max(2f, s * 0.1f));
				c.DrawColoredPolygon([p + new Vector2(-u * 0.3f, -u * 0.9f), p + new Vector2(u * 0.9f, -u * 0.2f), p + new Vector2(u * 0.3f, -u * 0.35f)], col);
				break;
			case "dice":
				c.DrawRect(new Rect2(p - new Vector2(u * 0.75f, u * 0.75f), new Vector2(u * 1.5f, u * 1.5f)), col);
				c.DrawCircle(p, u * 0.16f, Colors.Black);
				c.DrawCircle(p + new Vector2(-u * 0.42f, -u * 0.42f), u * 0.16f, Colors.Black);
				c.DrawCircle(p + new Vector2(u * 0.42f, u * 0.42f), u * 0.16f, Colors.Black);
				break;
			default:
				c.DrawCircle(p, u * 0.6f, col);
				break;
		}
	}

	/// <summary>An ability icon: school-coloured tile, glyph, rarity border.</summary>
	public static void Icon(CanvasItem c, Rect2 rect, string glyph, Element school, Color border, float dim = 0f)
	{
		Color baseColor = El.Col(school);
		c.DrawRect(rect, new Color(0.07f, 0.07f, 0.1f));
		c.DrawRect(rect.Grow(-2f), baseColor.Darkened(0.72f));
		Glyph(c, glyph, rect.GetCenter(), rect.Size.Y * 0.62f, baseColor.Darkened(dim));
		c.DrawRect(rect, border, false, 2f);
	}

	public static string GearGlyph(GearSlot slot) => slot switch
	{
		GearSlot.Weapon => "sword",
		GearSlot.Offhand => "shield",
		GearSlot.Helm => "sun",
		GearSlot.Armor => "shield",
		GearSlot.Gloves => "star",
		GearSlot.Boots => "boot",
		GearSlot.Amulet => "drop",
		_ => "moon",
	};
}

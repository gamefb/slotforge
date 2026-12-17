using System;
using System.Collections.Generic;
using System.Linq;
using Gamesmiths.Forge.Abilities;
using Godot;

namespace Slotforge;

/// <summary>Heads-up display, drawn in code: vitals, ability bar, trigger strip, statuses, reaction log, sheet.</summary>
public partial class Hud : Control
{
	private static readonly Color PanelFill = new(0.06f, 0.06f, 0.09f, 0.86f);
	private static readonly Color PanelEdge = new(0.35f, 0.3f, 0.2f, 1f);

	public bool ShowSheet;

	public override void _Ready()
	{
		SetAnchorsPreset(LayoutPreset.FullRect);
		MouseFilter = MouseFilterEnum.Ignore;
	}

	public void Advance(float dt)
	{
		Loadout l = World.I.Player.Loadout;

		foreach (OwnedAbility o in l.Order)
		{
			if (o.Def.Trigger.Kind == TriggerKind.Button)
			{
				o.ProcFlash = MathF.Max(0f, o.ProcFlash - dt);
			}
		}

		foreach (OwnedAbility o in l.Triggered())
		{
			o.ProcFlash = MathF.Max(0f, o.ProcFlash - dt);
		}
	}

	public override void _Draw()
	{
		World w = World.I;
		Player p = w.Player;
		Vector2 size = GetViewportRect().Size;

		DrawRoundInfo(w);
		DrawLog(w, size);
		DrawVitals(p, size);
		DrawButtons(p, size);
		DrawStatuses(p, size);
		DrawTriggers(p, size);
		DrawBoss(w, size);

		if (w.BannerTimer > 0f && w.State != Phase.Reward)
		{
			float a = MathF.Min(1f, w.BannerTimer * 2f);
			float tw = Gfx.Width(w.Banner, 30);
			DrawRect(new Rect2((size.X / 2f) - (tw / 2f) - 24, 92, tw + 48, 50), new Color(0, 0, 0, 0.6f * a));
			Gfx.Text(this, new Vector2((size.X / 2f) - (tw / 2f), 128), w.Banner, 30, new Color(1f, 0.85f, 0.35f, a));
		}

		Gfx.Text(this, new Vector2(size.X - 438, size.Y - 10), "WASD move   LMB/RMB/Q/E/R/F abilities   SPACE dash   TAB sheet", 12, new Color(1, 1, 1, 0.55f));

		if (ShowSheet)
		{
			DrawSheet(p, size);
		}
	}

	private void DrawRoundInfo(World w)
	{
		Gfx.Panel(this, new Rect2(12, 12, 250, 74), PanelFill, PanelEdge);
		Gfx.Text(this, new Vector2(24, 36), $"ROUND {w.Round}", 20, new Color("ffd24a"));
		Gfx.Text(this, new Vector2(24, 56), w.RoundTitle, 14, new Color("d8d8e0"));
		Gfx.Text(this, new Vector2(24, 76), $"Enemies {w.EnemiesAlive}", 13, new Color("ff9a8a"));
		Gfx.Text(this, new Vector2(130, 76), $"Gold {w.Gold}", 13, new Color("ffd700"));
		Gfx.Text(this, new Vector2(196, 76), $"Kills {w.RunStats.Kills}", 13, new Color("b8bcc8"));
	}

	private void DrawLog(World w, Vector2 size)
	{
		float y = 30;

		foreach ((string text, double at) in w.LogLines)
		{
			float age = (float)(w.Clock - at);

			if (age > 6f)
			{
				continue;
			}

			float a = age > 4.5f ? 1f - ((age - 4.5f) / 1.5f) : 1f;
			string key = Combat.ReactionInfo.FirstOrDefault(r => r.Value.Name == text).Value.Color ?? "ffffff";
			string line = "reaction: " + text;
			Gfx.Text(this, new Vector2(size.X - 20 - Gfx.Width(line, 14), y), line, 14, new Color(new Color(key), a));
			y += 19;
		}
	}

	private void DrawVitals(Player p, Vector2 size)
	{
		float cx = size.X / 2f;
		float y = size.Y - 132;
		int hp = p.Stat(S.Health);
		int max = p.Stat(S.MaxHealth);
		int ward = p.Stat(S.Ward);
		int en = p.Stat(S.Energy);
		int enMax = Math.Max(1, p.Stat(S.MaxEnergy));

		var hpRect = new Rect2(cx - 190, y, 380, 18);
		Gfx.Bar(this, hpRect, hp / (float)Math.Max(1, max), new Color("c8362e"), new Color("3a1512"));

		if (ward > 0)
		{
			DrawRect(new Rect2(hpRect.Position, new Vector2(hpRect.Size.X * MathF.Min(1f, ward / (float)max), 5)), new Color("a0e0ff"));
		}

		string hpText = ward > 0 ? $"{hp} / {max}   +{ward} ward" : $"{hp} / {max}";
		Gfx.Text(this, new Vector2(cx - (Gfx.Width(hpText, 13) / 2f), y + 14), hpText, 13, Colors.White);

		var enRect = new Rect2(cx - 190, y + 24, 380, 9);
		Gfx.Bar(this, enRect, en / (float)enMax, new Color("3a8adf"), new Color("11243a"));
		Gfx.Text(this, new Vector2(cx + 198, y + 33), $"{en}", 12, new Color("9fc8ff"));
	}

	private static float CooldownRatio(AbilityHandle? handle, out float remaining)
	{
		remaining = 0f;
		CooldownData[]? data = handle?.GetCooldownData();

		if (data is null || data.Length == 0 || data[0].TotalTime <= 0f)
		{
			return 0f;
		}

		remaining = data[0].RemainingTime;
		return Mathf.Clamp(data[0].RemainingTime / data[0].TotalTime, 0f, 1f);
	}

	private void DrawButtons(Player p, Vector2 size)
	{
		const float s = 54f;
		const float gap = 8f;
		float total = (Loadout.ButtonSlots * s) + ((Loadout.ButtonSlots - 1) * gap);
		float x = (size.X / 2f) - (total / 2f);
		float y = size.Y - 88;
		Gfx.Panel(this, new Rect2(x - 12, y - 10, total + 24, s + 34), PanelFill, PanelEdge);

		for (int i = 0; i < Loadout.ButtonSlots; i++)
		{
			var rect = new Rect2(x + (i * (s + gap)), y, s, s);
			string? id = p.Loadout.Buttons[i];

			if (id is null || !p.Loadout.Abilities.TryGetValue(id, out OwnedAbility? o))
			{
				DrawRect(rect, new Color(0.12f, 0.12f, 0.16f));
				DrawRect(rect, new Color(0.3f, 0.3f, 0.36f), false, 1.5f);
			}
			else
			{
				bool afford = p.Stat(S.Energy) >= o.Def.Cost;
				Gfx.Icon(this, rect, o.Def.Glyph, o.Def.School, Rar.Col(o.Def.Rarity), afford ? 0f : 0.5f);
				float ratio = CooldownRatio(o.Handle, out float remaining);

				if (ratio > 0f)
				{
					DrawRect(new Rect2(rect.Position, new Vector2(s, s * ratio)), new Color(0, 0, 0, 0.72f));

					if (remaining >= 1f)
					{
						string t = MathF.Ceiling(remaining).ToString();
						Gfx.Text(this, rect.GetCenter() + new Vector2(-Gfx.Width(t, 18) / 2f, 7), t, 18, Colors.White);
					}
				}

				if (o.ProcFlash > 0f)
				{
					DrawRect(rect.Grow(2f), new Color(1, 1, 1, o.ProcFlash), false, 3f);
				}

				if (o.Level > 1)
				{
					Gfx.Text(this, rect.Position + new Vector2(s - 13, 13), o.Level.ToString(), 12, new Color("ffd24a"));
				}

				if (o.Def.Cost > 0)
				{
					Gfx.Text(this, rect.Position + new Vector2(3, s - 4), o.Def.Cost.ToString(), 11, new Color("9fc8ff"));
				}
			}

			string key = Loadout.SlotKeys[i];
			Gfx.Text(this, new Vector2(rect.Position.X + (s / 2f) - (Gfx.Width(key, 11) / 2f), y + s + 15), key, 11, new Color("c8c8d0"));
		}
	}

	private void DrawStatuses(Player p, Vector2 size)
	{
		float x = 14;
		float y = size.Y - 34;
		int shown = 0;

		foreach (StatusView v in p.StatusCache.OrderBy(s => s.Def.Debuff ? 0 : 1))
		{
			if (shown++ >= 9)
			{
				break;
			}

			var rect = new Rect2(x, y - 22, 214, 22);
			DrawRect(rect, new Color(0, 0, 0, 0.7f));
			DrawRect(new Rect2(rect.Position, new Vector2(4, 22)), v.Def.Debuff ? new Color("ff5a5a") : new Color("6aff8a"));
			var tag = new Rect2(x + 8, y - 19, 22, 16);
			DrawRect(tag, v.Def.Color);
			Gfx.Text(this, tag.Position + new Vector2(3, 12), v.Def.Glyph, 10, Colors.Black, false);
			string name = v.Def.Max > 1 ? $"{v.Def.Name} x{v.Stacks}" : v.Def.Name;
			Gfx.Text(this, new Vector2(x + 36, y - 6), name, 13, v.Def.Color.Lightened(0.25f));

			if (v.Total > 0f)
			{
				float r = Mathf.Clamp(v.Remaining / v.Total, 0f, 1f);
				DrawRect(new Rect2(x + 150, y - 13, 58, 4), new Color(1, 1, 1, 0.15f));
				DrawRect(new Rect2(x + 150, y - 13, 58 * r, 4), v.Def.Color);
			}

			y -= 25;
		}
	}

	private void DrawTriggers(Player p, Vector2 size)
	{
		var list = p.Loadout.Triggered().ToList();

		if (list.Count == 0)
		{
			return;
		}

		const float s = 36f;
		const int cols = 3;
		int rows = (int)MathF.Ceiling(list.Count / (float)cols);
		float w = (cols * (s + 6)) + 10;
		float x0 = size.X - w - 12;
		float y0 = Math.Max(150f, size.Y - 60 - (rows * (s + 6)));
		Gfx.Panel(this, new Rect2(x0 - 4, y0 - 24, w + 8, (rows * (s + 6)) + 32), PanelFill, PanelEdge);
		Gfx.Text(this, new Vector2(x0 + 4, y0 - 7), "AUTO / TRIGGERED", 11, new Color("c8c8d0"));

		for (int i = 0; i < list.Count; i++)
		{
			OwnedAbility o = list[i];
			var rect = new Rect2(x0 + 5 + ((i % cols) * (s + 6)), y0 + ((i / cols) * (s + 6)), s, s);
			Color border = o.Def.Pool == "gear" ? new Color("c8a03a") : Rar.Col(o.Def.Rarity);
			Gfx.Icon(this, rect, o.Def.Glyph, o.Def.School, border);
			float ratio = CooldownRatio(o.Handle, out _);

			if (ratio > 0f && o.Def.Cooldown >= 1f)
			{
				DrawRect(new Rect2(rect.Position, new Vector2(s, s * ratio)), new Color(0, 0, 0, 0.65f));
			}

			if (o.Handle is { IsActive: true } && o.Def.Trigger.Kind == TriggerKind.WhileStatus)
			{
				DrawRect(rect.Grow(1f), new Color("6aff8a"), false, 2f);
			}

			if (o.ProcFlash > 0f)
			{
				DrawRect(rect.Grow(2f), new Color(1, 1, 1, MathF.Min(1f, o.ProcFlash * 2f)), false, 3f);
			}

			string badge = o.Def.Trigger.Kind switch
			{
				TriggerKind.Auto => "A",
				TriggerKind.Passive => "P",
				TriggerKind.WhileStatus => "W",
				TriggerKind.NearbyEnemyStatus => "N",
				TriggerKind.OnCast => "C",
				TriggerKind.OnStatusGain => "S",
				_ => "E",
			};
			Gfx.Text(this, rect.Position + new Vector2(2, 11), badge, 10, Colors.White);

			if (o.Level > 1)
			{
				Gfx.Text(this, rect.Position + new Vector2(s - 10, s - 3), o.Level.ToString(), 11, new Color("ffd24a"));
			}
		}
	}

	private void DrawBoss(World w, Vector2 size)
	{
		foreach (Actor a in w.Actors)
		{
			if (a is Enemy { Dead: false } e && e.HasTag("trait.boss"))
			{
				var rect = new Rect2((size.X / 2f) - 260, 44, 520, 14);
				Gfx.Bar(this, rect, e.Stat(S.Health) / (float)Math.Max(1, e.Stat(S.MaxHealth)), new Color("c8a03a"), new Color("2a2010"));
				Gfx.Text(this, new Vector2((size.X / 2f) - (Gfx.Width(e.DisplayName, 16) / 2f), 38), e.DisplayName, 16, new Color("ffd24a"));
				return;
			}
		}
	}

	private void DrawSheet(Player p, Vector2 size)
	{
		var panel = new Rect2(70, 50, size.X - 140, size.Y - 100);
		DrawRect(new Rect2(Vector2.Zero, size), new Color(0, 0, 0, 0.55f));
		Gfx.Panel(this, panel, new Color(0.07f, 0.07f, 0.1f, 0.97f), new Color("c8a03a"), 3f);
		Gfx.Text(this, panel.Position + new Vector2(20, 32), "THE GAMBLER", 22, new Color("ffd24a"));
		Gfx.Text(this, panel.Position + new Vector2(200, 32), "attributes, gear and abilities are all live Forge state", 12, new Color(1, 1, 1, 0.5f));

		// Stats.
		float x = panel.Position.X + 20;
		float y = panel.Position.Y + 62;
		Gfx.Text(this, new Vector2(x, y), "ATTRIBUTES", 13, new Color("c8c8d0"));
		y += 20;
		(string Label, string Key, string Suffix)[] stats =
		[
			("Health", S.MaxHealth, ""), ("Energy", S.MaxEnergy, ""), ("Energy regen", S.EnergyRegen, "/s"),
			("Power", S.Power, "%"), ("Armor", S.Armor, ""), ("Crit chance", S.CritChance, "%"),
			("Crit damage", S.CritDamage, "%"), ("Move speed", S.MoveSpeed, "%"), ("Cooldown red.", S.CooldownReduction, "%"),
			("Area", S.AreaSize, "%"), ("Lifesteal", S.Lifesteal, "%"), ("Dodge", S.Dodge, "%"), ("Thorns", S.Thorns, ""),
			("Status potency", S.StatusPotency, "%"), ("Luck", S.Luck, ""),
		];

		foreach ((string label, string key, string suffix) in stats)
		{
			Gfx.Text(this, new Vector2(x, y), label, 13, new Color("a8a8b4"), false);
			Gfx.Text(this, new Vector2(x + 130, y), p.Stat(key) + suffix, 13, Colors.White, false);
			y += 18;
		}

		y += 8;
		Gfx.Text(this, new Vector2(x, y), "POWER / RESIST", 13, new Color("c8c8d0"));
		y += 20;

		foreach (Element e in El.All)
		{
			Gfx.Text(this, new Vector2(x, y), e.ToString(), 13, El.Col(e), false);
			Gfx.Text(this, new Vector2(x + 100, y), p.Stat(S.PowerOf(e)) + "%", 13, Colors.White, false);
			Gfx.Text(this, new Vector2(x + 150, y), p.Stat(S.ResistOf(e)) + "%", 13, new Color("a8a8b4"), false);
			y += 18;
		}

		// Gear.
		x = panel.Position.X + 235;
		y = panel.Position.Y + 62;
		Gfx.Text(this, new Vector2(x, y), "GEAR", 13, new Color("c8c8d0"));
		y += 12;
		var slots = new List<(string Name, EquippedGear? Gear)>();

		foreach (GearSlot slot in Enum.GetValues<GearSlot>())
		{
			slots.Add((slot.ToString(), p.Loadout.Gear.GetValueOrDefault(slot)));
		}

		slots.Add(("Ring", p.Loadout.SecondRing));

		foreach ((string name, EquippedGear? gear) in slots)
		{
			var row = new Rect2(x, y, 360, 56);
			DrawRect(row, new Color(1, 1, 1, 0.04f));
			Gfx.Text(this, new Vector2(x + 6, y + 15), name.ToUpperInvariant(), 10, new Color("808090"), false);

			if (gear is null)
			{
				Gfx.Text(this, new Vector2(x + 70, y + 30), "empty", 13, new Color("50505a"), false);
			}
			else
			{
				Gfx.Text(this, new Vector2(x + 70, y + 17), gear.Def.Name, 14, Rar.Col(gear.Def.Rarity), false);
				Gfx.Paragraph(this, new Vector2(x + 70, y + 32), gear.Def.Desc, 284, 11, new Color("b8b8c4"), 2);
			}

			y += 60;
		}

		// Abilities.
		x = panel.Position.X + 615;
		y = panel.Position.Y + 62;
		Gfx.Text(this, new Vector2(x, y), "ABILITIES", 13, new Color("c8c8d0"));
		y += 20;
		float colW = (panel.Size.X - 635) / 2f;
		int n = 0;
		float startY = y;

		foreach (OwnedAbility o in p.Loadout.Order.Concat(p.Loadout.AllGear().SelectMany(g => g.Granted)))
		{
			float cx = x + (n >= 17 ? colW : 0);
			float cy = startY + ((n % 17) * 30);
			Gfx.Icon(this, new Rect2(cx, cy - 12, 24, 24), o.Def.Glyph, o.Def.School, Rar.Col(o.Def.Rarity));
			string title = o.Def.Pool == "gear" ? o.Def.Name + " (gear)" : o.Level > 1 ? $"{o.Def.Name} Lv{o.Level}" : o.Def.Name;
			Gfx.Text(this, new Vector2(cx + 30, cy), title, 13, Colors.White, false);
			string trig = o.Def.Trigger.Kind == TriggerKind.Button && o.Slot >= 0
				? "BUTTON [" + Loadout.SlotKeys[o.Slot] + "]"
				: o.Def.Trigger.Label();
			Gfx.Text(this, new Vector2(cx + 30, cy + 12), trig, 9, TriggerColor(o.Def.Trigger.Kind), false);
			n++;

			if (n >= 34)
			{
				break;
			}
		}
	}

	public static Color TriggerColor(TriggerKind kind) => kind switch
	{
		TriggerKind.Button => new Color("ffd24a"),
		TriggerKind.Auto => new Color("6ad8ff"),
		TriggerKind.Passive => new Color("b8bcc8"),
		TriggerKind.OnCast => new Color("ff9ad8"),
		TriggerKind.OnStatusGain => new Color("ffa05a"),
		TriggerKind.WhileStatus => new Color("8aff9a"),
		TriggerKind.NearbyEnemyStatus => new Color("ff7a7a"),
		_ => new Color("c8a0ff"),
	};
}

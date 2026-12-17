using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Slotforge;

public sealed class Reward
{
	public AbilityDef? Ability;
	public GearDef? Gear;

	public string Id => Ability?.Id ?? Gear!.Id;

	public string Name => Ability?.Name ?? Gear!.Name;

	public string Desc => Ability?.Desc ?? Gear!.Desc;

	public Element School => Ability?.School ?? Gear!.School;

	public Rarity Rarity => Ability?.Rarity ?? Gear!.Rarity;

	public string Glyph => Ability?.Glyph ?? Gfx.GearGlyph(Gear!.Slot);
}

/// <summary>
/// The between-rounds reward. Three reels spin and stop on an ability or a piece of gear; pick one. Matching schools
/// pay out: a pair upgrades the matching picks, three of a kind is a jackpot and you take all three. Gold buys
/// respins, and reels can be held.
/// </summary>
public partial class SlotMachine : Control
{
	private enum Mode
	{
		Closed,
		Spinning,
		Choose,
		Rebind,
		Done,
	}

	private const float CardW = 250f;
	private const float CardH = 330f;
	private const float ReelGap = 22f;

	private readonly Reward?[] _result = new Reward?[3];
	private readonly List<Reward>[] _strips = [[], [], []];
	private readonly float[] _offset = new float[3];
	private readonly float[] _stopAt = new float[3];
	private readonly bool[] _stopped = new bool[3];
	private readonly bool[] _held = new bool[3];
	private readonly bool[] _match = new bool[3];
	private Mode _mode = Mode.Closed;
	private float _t;
	private float _doneTimer;
	private int _round;
	private int _stage;
	private int _respins;
	private bool _jackpot;
	private string _headline = string.Empty;
	private Color _headlineColor = Colors.White;
	private OwnedAbility? _pendingBind;
	private readonly List<string> _taken = [];

	public bool IsOpen => _mode != Mode.Closed;

	public bool CanChoose => _mode == Mode.Choose;

	public bool NeedsRebind => _mode == Mode.Rebind;

	public bool Spinning => _mode == Mode.Spinning;

	public bool Jackpot => _jackpot;

	public IReadOnlyList<Reward?> Results => _result;

	public int RespinCost => 15 * (_respins + 1);

	/// <summary>0 while the ability reels are up, 1 for the gear reels that follow them.</summary>
	public int Stage => _stage;

	private static World W => World.I;

	public override void _Ready()
	{
		SetAnchorsPreset(LayoutPreset.FullRect);
		MouseFilter = MouseFilterEnum.Ignore;
		Visible = false;
	}

	/// <summary>Every payout is two pulls: the ability reels, then the gear reels. The opening hand is abilities only.</summary>
	public void Open(int round)
	{
		_round = round;
		_stage = 0;
		Visible = true;
		Begin();
	}

	private void Begin()
	{
		_respins = 0;
		_taken.Clear();
		Array.Fill(_held, false);
		Array.Fill(_result, null);
		Roll();
	}

	private void Roll()
	{
		_t = 0f;
		_jackpot = false;
		_headline = "SPINNING...";
		_headlineColor = new Color("c8c8d0");
		Array.Fill(_match, false);
		var exclude = new HashSet<string>();

		for (int i = 0; i < 3; i++)
		{
			if (_held[i] && _result[i] is { } kept)
			{
				exclude.Add(kept.Id);
			}
		}

		for (int i = 0; i < 3; i++)
		{
			if (_held[i] && _result[i] is not null)
			{
				_stopped[i] = true;
				continue;
			}

			// The opening hand always offers something that attacks by itself, so no run starts with only a sword.
			Reward r = _round == 0 && i == 0 ? Pick(exclude, a => a.Trigger.Kind == TriggerKind.Auto && a.Rarity == Rarity.Common) : Pick(exclude);
			exclude.Add(r.Id);
			_result[i] = r;
			_strips[i].Clear();

			for (int k = 0; k < 14 + (i * 5); k++)
			{
				_strips[i].Add(Pick([]));
			}

			_strips[i].Add(r);
			_offset[i] = 0f;
			_stopAt[i] = 1.2f + (i * 0.6f);
			_stopped[i] = false;
		}

		_mode = Mode.Spinning;
	}

	/// <summary>Weighted draw. Luck and the round number push toward rarer rewards; owned schools show up a bit more.</summary>
	private Reward Pick(HashSet<string> exclude, Func<AbilityDef, bool>? only = null)
	{
		Player p = W.Player;
		int luck = p.Stat(S.Luck);
		bool gear = _stage == 1;
		var options = new List<(Reward Reward, float Weight)>();

		float Affinity(Element school)
		{
			int owned = p.Loadout.Order.Count(o => o.Def.School == school && o.Def.Pool == "player");
			return 1f + (0.35f * Math.Min(3, owned));
		}

		if (gear)
		{
			foreach (GearDef g in GearLibrary.Defs.Values)
			{
				if (!exclude.Contains(g.Id) && !p.Loadout.HasGear(g.Id))
				{
					options.Add((new Reward { Gear = g }, Rar.Weight(g.Rarity, luck, _round) * Affinity(g.School)));
				}
			}
		}
		else
		{
			foreach (AbilityDef a in AbilityLibrary.Defs.Values)
			{
				if (a.Pool == "player" && !exclude.Contains(a.Id) && p.Loadout.LevelOf(a.Id) < Loadout.MaxLevel
					&& (only is null || only(a)))
				{
					options.Add((new Reward { Ability = a }, Rar.Weight(a.Rarity, luck, _round) * Affinity(a.School)));
				}
			}
		}

		float total = options.Sum(o => o.Weight);
		float roll = W.Rng.NextSingle() * total;

		foreach ((Reward reward, float weight) in options)
		{
			roll -= weight;

			if (roll <= 0f)
			{
				return reward;
			}
		}

		return options[^1].Reward;
	}

	public void Advance(float dt)
	{
		if (_mode == Mode.Closed)
		{
			return;
		}

		_t += dt;

		if (_mode == Mode.Spinning)
		{
			bool all = true;

			for (int i = 0; i < 3; i++)
			{
				if (_stopped[i])
				{
					continue;
				}

				float target = (_strips[i].Count - 1) * CardH;
				float u = Mathf.Clamp(_t / _stopAt[i], 0f, 1f);
				_offset[i] = target * (1f - MathF.Pow(1f - u, 3f));

				if (u >= 1f)
				{
					_offset[i] = target;
					_stopped[i] = true;
				}
				else
				{
					all = false;
				}
			}

			if (all)
			{
				Evaluate();
				_mode = Mode.Choose;
			}
		}
		else if (_mode == Mode.Done)
		{
			_doneTimer -= dt;

			if (_doneTimer <= 0f)
			{
				if (_stage == 0 && _round > 0)
				{
					_stage = 1;
					Begin();
				}
				else
				{
					_mode = Mode.Closed;
					Visible = false;
					W.RewardTaken();
				}
			}
		}
	}

	private void Evaluate()
	{
		Element a = _result[0]!.School;
		Element b = _result[1]!.School;
		Element c = _result[2]!.School;
		Array.Fill(_match, false);

		if (a == b && b == c)
		{
			_jackpot = true;
			Array.Fill(_match, true);
			_headline = $"JACKPOT!  THREE {a.ToString().ToUpperInvariant()}  -  TAKE ALL THREE";
			_headlineColor = new Color("ffd700");
		}
		else if (a == b || a == c || b == c)
		{
			Element pair = a == b || a == c ? a : b;

			for (int i = 0; i < 3; i++)
			{
				_match[i] = _result[i]!.School == pair;
			}

			_headline = $"PAIR OF {pair.ToString().ToUpperInvariant()}  -  MATCHING PICKS COME UPGRADED";
			_headlineColor = El.Col(pair);
		}
		else
		{
			_headline = "PICK ONE";
			_headlineColor = new Color("e8e8f0");
		}
	}

	public void Choose(int index)
	{
		if (_mode != Mode.Choose || _result[index] is null)
		{
			return;
		}

		_pendingBind = null;
		_taken.Clear();

		if (_jackpot)
		{
			for (int i = 0; i < 3; i++)
			{
				Apply(_result[i]!, false);
			}
		}
		else
		{
			Apply(_result[index]!, _match[index]);
		}

		if (_pendingBind is not null)
		{
			_mode = Mode.Rebind;
			_headline = $"NO FREE BUTTON FOR {_pendingBind.Def.Name.ToUpperInvariant()}  -  PRESS 1-5 TO REPLACE A SLOT";
			_headlineColor = new Color("ffd24a");
		}
		else
		{
			Finish();
		}
	}

	private void Apply(Reward r, bool bonus)
	{
		Player p = W.Player;

		if (r.Ability is { } a)
		{
			OwnedAbility o = p.Loadout.Add(a, bonus ? 2 : 1);
			_taken.Add(o.Level > 1 ? $"{a.Name} Lv{o.Level}" : a.Name);

			if (a.Trigger.Kind == TriggerKind.Button && o.Slot < 0)
			{
				_pendingBind = o;
			}
		}
		else if (r.Gear is { } g)
		{
			// A jackpot hands over all three, but never swaps a better piece out for a worse one: those are cashed in.
			if (_jackpot && p.Loadout.Gear.TryGetValue(g.Slot, out EquippedGear? current)
				&& !(g.Slot == GearSlot.Ring && p.Loadout.SecondRing is null) && current.Def.Rarity >= g.Rarity)
			{
				W.Gold += 20;
				_taken.Add(g.Name + " (sold, +20g)");
				return;
			}

			GearDef? replaced = p.Loadout.Equip(g);
			_taken.Add(g.Name);

			if (replaced is not null)
			{
				W.Gold += 10;
			}

			if (bonus)
			{
				W.Gold += 25;
			}
		}
	}

	/// <summary>Slot index 1-5 maps to RMB, Q, E, R, F.</summary>
	public void Rebind(int slot)
	{
		if (_mode != Mode.Rebind || _pendingBind is null || slot < 1 || slot > 5)
		{
			return;
		}

		W.Player.Loadout.Bind(_pendingBind, slot);
		_pendingBind = null;
		Finish();
	}

	private void Finish()
	{
		_mode = Mode.Done;
		_doneTimer = 1.0f;
		_headline = "TAKEN:  " + string.Join("  +  ", _taken);
		_headlineColor = new Color("8aff9a");
	}

	public bool Respin()
	{
		if (_mode != Mode.Choose || W.Gold < RespinCost)
		{
			return false;
		}

		W.Gold -= RespinCost;
		_respins++;
		Roll();
		return true;
	}

	public void ToggleHold(int index)
	{
		if (_mode == Mode.Choose)
		{
			_held[index] = !_held[index];
		}
	}

	private Rect2 CardRect(int i)
	{
		Vector2 size = GetViewportRect().Size;
		float total = (CardW * 3f) + (ReelGap * 2f);
		float x = (size.X / 2f) - (total / 2f) + (i * (CardW + ReelGap));
		float y = (size.Y / 2f) - (CardH / 2f) - 2f;
		return new Rect2(x, y, CardW, CardH);
	}

	public override void _Input(InputEvent @event)
	{
		if (_mode == Mode.Closed)
		{
			return;
		}

		if (@event is InputEventKey { Pressed: true, Echo: false } key)
		{
			int number = key.Keycode switch
			{
				Key.Key1 => 1, Key.Key2 => 2, Key.Key3 => 3, Key.Key4 => 4, Key.Key5 => 5, _ => 0,
			};

			if (_mode == Mode.Rebind && number > 0)
			{
				Rebind(number);
			}
			else if (_mode == Mode.Choose)
			{
				if (number is >= 1 and <= 3)
				{
					Choose(number - 1);
				}
				else if (key.Keycode == Key.R)
				{
					Respin();
				}
				else if (key.Keycode is Key.Z or Key.X or Key.C)
				{
					ToggleHold(key.Keycode == Key.Z ? 0 : key.Keycode == Key.X ? 1 : 2);
				}
			}

			GetViewport().SetInputAsHandled();
		}
		else if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } click && _mode == Mode.Choose)
		{
			for (int i = 0; i < 3; i++)
			{
				if (CardRect(i).HasPoint(click.Position))
				{
					Choose(i);
					break;
				}
			}

			GetViewport().SetInputAsHandled();
		}
	}

	public override void _Draw()
	{
		if (_mode == Mode.Closed)
		{
			return;
		}

		Vector2 size = GetViewportRect().Size;
		DrawRect(new Rect2(Vector2.Zero, size), new Color(0.02f, 0.02f, 0.04f, 0.78f));

		Rect2 first = CardRect(0);
		Rect2 last = CardRect(2);
		var cabinet = new Rect2(first.Position.X - 34, first.Position.Y - 92, last.End.X - first.Position.X + 68, CardH + 196);
		var window = new Rect2(first.Position.X - 12, first.Position.Y - 10, last.End.X - first.Position.X + 24, CardH + 20);
		Color cabinetColor = new("3a0f1c");

		DrawRect(cabinet.Grow(6f), new Color("c8a03a"));
		DrawRect(cabinet, cabinetColor);
		DrawRect(window, new Color("0a0a10"));

		// Reels.
		for (int i = 0; i < 3; i++)
		{
			Rect2 slot = CardRect(i);

			if (_mode == Mode.Spinning && !_stopped[i])
			{
				List<Reward> strip = _strips[i];

				for (int k = 0; k < strip.Count; k++)
				{
					float y = slot.Position.Y + (k * CardH) - _offset[i];

					if (y > slot.Position.Y - CardH && y < slot.End.Y)
					{
						DrawCard(new Rect2(slot.Position.X, y, CardW, CardH), strip[k], false, i, true);
					}
				}
			}
			else if (_result[i] is { } r)
			{
				DrawCard(slot, r, _match[i], i, false);
			}
		}

		// Cabinet face covers whatever scrolled outside the window.
		DrawRect(new Rect2(cabinet.Position, new Vector2(cabinet.Size.X, window.Position.Y - cabinet.Position.Y)), cabinetColor);
		DrawRect(new Rect2(cabinet.Position.X, window.End.Y, cabinet.Size.X, cabinet.End.Y - window.End.Y), cabinetColor);
		DrawRect(new Rect2(0, 0, size.X, cabinet.Position.Y - 6), new Color(0.02f, 0.02f, 0.04f, 1f));
		DrawRect(new Rect2(0, cabinet.End.Y + 6, size.X, size.Y - cabinet.End.Y - 6), new Color(0.02f, 0.02f, 0.04f, 1f));
		DrawRect(cabinet.Grow(3f), new Color("c8a03a"), false, 6f);
		DrawRect(window, new Color("c8a03a"), false, 3f);

		for (int i = 1; i < 3; i++)
		{
			float x = CardRect(i).Position.X - (ReelGap / 2f);
			DrawRect(new Rect2(x - 3, window.Position.Y, 6, window.Size.Y), new Color("c8a03a"));
		}

		// Marquee.
		string title = _round == 0
			? "SLOTFORGE   -   OPENING HAND"
			: $"ROUND {_round} PAYOUT   -   {(_stage == 0 ? "ABILITY REELS  (1 of 2)" : "GEAR REELS  (2 of 2)")}";
		Gfx.Text(this, new Vector2((size.X / 2f) - (Gfx.Width(title, 24) / 2f), cabinet.Position.Y + 34), title, 24, new Color("ffd24a"));
		Gfx.Text(this, new Vector2((size.X / 2f) - (Gfx.Width(_headline, 17) / 2f), cabinet.Position.Y + 64), _headline, 17, _headlineColor);

		for (int i = 0; i < 9; i++)
		{
			bool on = ((int)(_t * 6f) + i) % 3 == 0;
			float bx = cabinet.Position.X + 20 + (i * ((cabinet.Size.X - 40) / 8f));
			DrawCircle(new Vector2(bx, cabinet.Position.Y + 10), 4f, on ? new Color("fff2a0") : new Color("6a5a20"));
			DrawCircle(new Vector2(bx, cabinet.End.Y - 9), 4f, on ? new Color("fff2a0") : new Color("6a5a20"));
		}

		// Footer.
		float fy = window.End.Y + 26;

		if (_mode == Mode.Choose)
		{
			for (int i = 0; i < 3; i++)
			{
				Rect2 slot = CardRect(i);
				string pick = _jackpot ? "[" + (i + 1) + "] TAKE ALL" : "[" + (i + 1) + "] TAKE";
				Gfx.Text(this, new Vector2(slot.GetCenter().X - (Gfx.Width(pick, 16) / 2f), fy), pick, 16, new Color("ffd24a"));
				string hold = _held[i] ? "HELD" : "[" + "ZXC"[i] + "] hold";
				Gfx.Text(this, new Vector2(slot.GetCenter().X - (Gfx.Width(hold, 12) / 2f), fy + 18), hold, 12, _held[i] ? new Color("8aff9a") : new Color("a0a0ac"));
			}

			bool afford = W.Gold >= RespinCost;
			string respin = $"[R] respin unheld reels: {RespinCost} gold   (you have {W.Gold})";
			Gfx.Text(this, new Vector2((size.X / 2f) - (Gfx.Width(respin, 13) / 2f), fy + 42), respin, 13, afford ? new Color("ffd700") : new Color("806a40"));
		}
		else if (_mode == Mode.Rebind)
		{
			string[] keys = ["RMB", "Q", "E", "R", "F"];
			float x = (size.X / 2f) - 330;

			for (int i = 0; i < 5; i++)
			{
				string? id = W.Player.Loadout.Buttons[i + 1];
				string name = id is null ? "empty" : AbilityLibrary.Get(id).Name;
				Gfx.Text(this, new Vector2(x + (i * 136), fy + 8), $"[{i + 1}] {keys[i]}: {name}", 13, new Color("e8e8f0"));
			}
		}
	}

	private void DrawCard(Rect2 r, Reward reward, bool matched, int index, bool spinning)
	{
		Player p = W.Player;
		Color rarity = Rar.Col(reward.Rarity);
		Color school = El.Col(reward.School);
		DrawRect(r, new Color("14141c"));
		DrawRect(new Rect2(r.Position, new Vector2(r.Size.X, 40)), school.Darkened(0.6f));
		DrawRect(new Rect2(r.Position.X, r.Position.Y + 40, r.Size.X, 3), school);
		Gfx.Text(this, r.Position + new Vector2(12, 27), reward.Name, reward.Name.Length > 20 ? 15 : 18, Colors.White);

		string kind = reward.Gear is { } gear
			? $"{reward.Rarity.ToString().ToUpperInvariant()} GEAR  -  {gear.Slot.ToString().ToUpperInvariant()}"
			: $"{reward.Rarity.ToString().ToUpperInvariant()} {reward.School.ToString().ToUpperInvariant()} ABILITY";
		Gfx.Text(this, r.Position + new Vector2(12, 60), kind, 11, rarity, false);

		var icon = new Rect2(r.Position.X + (r.Size.X / 2f) - 38, r.Position.Y + 72, 76, 76);
		Gfx.Icon(this, icon, reward.Glyph, reward.School, rarity);

		// Trigger banner: the heart of the card. How does this thing go off?
		string trigger;
		Color triggerColor;

		if (reward.Ability is { } a)
		{
			trigger = a.Trigger.Label();
			triggerColor = Hud.TriggerColor(a.Trigger.Kind);
		}
		else
		{
			AbilityDef[] grants = [.. reward.Gear!.Grants.Select(AbilityLibrary.Get)];
			trigger = grants.Length > 0 ? grants[0].Trigger.Label() : "STATS";
			triggerColor = grants.Length > 0 ? Hud.TriggerColor(grants[0].Trigger.Kind) : new Color("b8bcc8");
		}

		var band = new Rect2(r.Position.X + 8, r.Position.Y + 158, r.Size.X - 16, 24);
		DrawRect(band, triggerColor.Darkened(0.65f));
		DrawRect(band, triggerColor, false, 1.5f);
		int ts = Gfx.Width(trigger, 12) > band.Size.X - 10 ? 10 : 12;
		Gfx.Text(this, new Vector2(band.GetCenter().X - (Gfx.Width(trigger, ts) / 2f), band.Position.Y + 17), trigger, ts, triggerColor.Lightened(0.3f), false);

		Gfx.Paragraph(this, r.Position + new Vector2(12, 204), reward.Desc, r.Size.X - 24, 13, new Color("d8d8e4"), 6);

		// Footer: cost line and what taking it does.
		string status;
		Color statusColor = new("8aff9a");

		if (reward.Ability is { } ability)
		{
			int level = p.Loadout.LevelOf(ability.Id);
			int gain = matched ? 2 : 1;
			status = level > 0
				? $"UPGRADE  Lv{level} -> Lv{Math.Min(Loadout.MaxLevel, level + gain)}"
				: matched ? "NEW  -  arrives at Lv2" : "NEW";

			if (!ability.IsPassive && (ability.Cooldown >= 0.5f || ability.Cost > 0))
			{
				string cost = ability.Cost > 0 ? $"{ability.Cooldown:0.#}s cooldown  -  {ability.Cost} energy" : $"{ability.Cooldown:0.#}s cooldown";
				Gfx.Text(this, new Vector2(r.Position.X + 12, r.End.Y - 34), cost, 11, new Color("9fc8ff"), false);
			}
		}
		else
		{
			GearDef g = reward.Gear!;
			EquippedGear? current = p.Loadout.Gear.GetValueOrDefault(g.Slot);
			bool free = current is null || (g.Slot == GearSlot.Ring && p.Loadout.SecondRing is null);
			status = free ? "EQUIP" : "REPLACES " + current!.Def.Name;
			statusColor = free ? statusColor : new Color("ffb05a");

			if (matched)
			{
				status += "  +25 gold";
			}
		}

		Gfx.Text(this, new Vector2(r.Position.X + 12, r.End.Y - 14), status, 12, statusColor, false);
		DrawRect(r, rarity, false, 3f);

		if (matched && !spinning)
		{
			float pulse = 0.6f + (0.4f * MathF.Sin(_t * 8f));
			DrawRect(r.Grow(4f), new Color(new Color("ffd700"), pulse), false, 4f);
		}

		if (_held[index] && !spinning)
		{
			DrawRect(r.Grow(2f), new Color("8aff9a"), false, 3f);
		}
	}
}

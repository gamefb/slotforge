using System;
using Godot;

namespace Slotforge;

/// <summary>Damage schools. Every ability, status and gear piece belongs to one, and slot-machine jackpots match on them.</summary>
public enum Element
{
	Physical,
	Fire,
	Cold,
	Lightning,
	Poison,
	Radiant,
	Shadow,
	Arcane,
}

public enum Rarity
{
	Common,
	Uncommon,
	Rare,
	Epic,
	Legendary,
}

/// <summary>How an ability gets activated. Each kind maps onto a Forge activation path (see AbilityLibrary).</summary>
public enum TriggerKind
{
	/// <summary>The player presses a key.</summary>
	Button,

	/// <summary>Fires by itself whenever its cooldown is ready and a target is in range.</summary>
	Auto,

	/// <summary>Fires after another ability is cast (by school, kind, tag or id).</summary>
	OnCast,

	/// <summary>Fires when the owner gains a status.</summary>
	OnStatusGain,

	/// <summary>Stays active for as long as the owner has a status (Forge tag-present trigger).</summary>
	WhileStatus,

	/// <summary>Fires when an enemy near the owner has a status.</summary>
	NearbyEnemyStatus,

	/// <summary>Fires on a gameplay event: kill, crit, reaction, damage taken, round start...</summary>
	OnEvent,

	/// <summary>Always-on stat changes.</summary>
	Passive,

	/// <summary>Activated by enemy AI.</summary>
	Ai,
}

public enum GearSlot
{
	Weapon,
	Offhand,
	Helm,
	Armor,
	Gloves,
	Boots,
	Amulet,
	Ring,
}

[Flags]
public enum Dmg
{
	None = 0,
	NoCrit = 1,
	Dot = 2,
	Reaction = 4,
	NoReact = 8,
	Thorns = 16,
	Proc = 32,
}

public enum SurfaceType
{
	None,
	Water,
	Oil,
	Fire,
	Ice,
	Poison,
	Electrified,
	Steam,
}

/// <summary>A stat change. Flat by default; Percent uses Forge's PercentBonus operation (0.25 = +25%).</summary>
public readonly record struct Mod(string Attr, float Value, bool Percent = false);

public static class El
{
	public static readonly Element[] All = Enum.GetValues<Element>();

	public static Color Col(Element e) => e switch
	{
		Element.Physical => new Color("d2d2dc"),
		Element.Fire => new Color("ff7a2e"),
		Element.Cold => new Color("7fd4ff"),
		Element.Lightning => new Color("ffe94a"),
		Element.Poison => new Color("8fdc4a"),
		Element.Radiant => new Color("fff2b0"),
		Element.Shadow => new Color("a57bf0"),
		Element.Arcane => new Color("ff6ad5"),
		_ => Colors.White,
	};

	public static string Key(Element e) => e.ToString().ToLowerInvariant();
}

public static class Rar
{
	public static Color Col(Rarity r) => r switch
	{
		Rarity.Common => new Color("b8bcc8"),
		Rarity.Uncommon => new Color("5fd35f"),
		Rarity.Rare => new Color("4aa3ff"),
		Rarity.Epic => new Color("c264ff"),
		Rarity.Legendary => new Color("ffb02e"),
		_ => Colors.White,
	};

	/// <summary>Base roll weight; luck and round number shift weight toward the right-hand side.</summary>
	public static float Weight(Rarity r, int luck, int round)
	{
		float bonus = (luck * 0.012f) + (round * 0.12f);
		return r switch
		{
			Rarity.Common => 60f,
			Rarity.Uncommon => 34f * (1f + (bonus * 0.5f)),
			Rarity.Rare => 16f * (1f + bonus),
			Rarity.Epic => 6f * (1f + (bonus * 1.5f)),
			Rarity.Legendary => 1.6f * (1f + (bonus * 2f)),
			_ => 1f,
		};
	}
}

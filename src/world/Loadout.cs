using System;
using System.Collections.Generic;
using Gamesmiths.Forge.Abilities;
using Gamesmiths.Forge.Core;
using Gamesmiths.Forge.Effects;
using Gamesmiths.Forge.Effects.Components;

namespace Slotforge;

public sealed class OwnedAbility
{
	public AbilityDef Def = null!;
	public int Level = 1;
	public int Slot = -1;
	public AbilityHandle? Handle;
	public ActiveEffectHandle? Passive;
	public float ProcFlash;
}

public sealed class EquippedGear
{
	public GearDef Def = null!;
	public ActiveEffectHandle? Handle;
	public List<OwnedAbility> Granted = [];
}

/// <summary>
/// What the player has collected: abilities (granted to Forge at their level), button bindings and equipped gear.
/// </summary>
public sealed class Loadout(Player owner)
{
	public const int MaxLevel = 5;
	public const int ButtonSlots = 7;
	public static readonly string[] SlotKeys = ["LMB", "RMB", "Q", "E", "R", "F", "SPACE"];

	public readonly Dictionary<string, OwnedAbility> Abilities = [];
	public readonly List<OwnedAbility> Order = [];
	public readonly string?[] Buttons = new string?[ButtonSlots];
	public readonly Dictionary<GearSlot, EquippedGear> Gear = [];
	public EquippedGear? SecondRing;

	/// <summary>Everything that fires by itself, gear included: what the world polls each frame.</summary>
	public readonly List<OwnedAbility> Autos = [];

	/// <summary>Tags the world should watch for on nearby enemies, with the range each ability cares about.</summary>
	public readonly List<(string Key, float Range)> Senses = [];

	public bool Owns(string id) => Abilities.ContainsKey(id);

	public int LevelOf(string id) => Abilities.TryGetValue(id, out OwnedAbility? o) ? o.Level : 0;

	public IEnumerable<EquippedGear> AllGear()
	{
		foreach (EquippedGear g in Gear.Values)
		{
			yield return g;
		}

		if (SecondRing is not null)
		{
			yield return SecondRing;
		}
	}

	public bool HasGear(string id)
	{
		foreach (EquippedGear g in AllGear())
		{
			if (g.Def.Id == id)
			{
				return true;
			}
		}

		return false;
	}

	public OwnedAbility Add(AbilityDef def, int levels = 1)
	{
		if (Abilities.TryGetValue(def.Id, out OwnedAbility? owned))
		{
			owned.Level = Math.Min(MaxLevel, owned.Level + levels);
			Ungrant(owned);
			Grant(owned);
		}
		else
		{
			owned = new OwnedAbility { Def = def, Level = Math.Min(MaxLevel, levels) };
			Abilities[def.Id] = owned;
			Order.Add(owned);
			Grant(owned);

			if (def.Trigger.Kind == TriggerKind.Button)
			{
				AssignSlot(owned);
			}
		}

		Refresh();
		return owned;
	}

	public void Bind(OwnedAbility owned, int slot)
	{
		for (int i = 0; i < ButtonSlots; i++)
		{
			if (Buttons[i] == owned.Def.Id)
			{
				Buttons[i] = null;
			}
		}

		if (Buttons[slot] is { } previous && Abilities.TryGetValue(previous, out OwnedAbility? old))
		{
			old.Slot = -1;
		}

		Buttons[slot] = owned.Def.Id;
		owned.Slot = slot;
	}

	private void AssignSlot(OwnedAbility owned)
	{
		if (owned.Def.Id == "slash")
		{
			Bind(owned, 0);
			return;
		}

		if (owned.Def.Tags.Contains("mobility") && Buttons[6] is null)
		{
			Bind(owned, 6);
			return;
		}

		for (int i = 1; i <= 5; i++)
		{
			if (Buttons[i] is null)
			{
				Bind(owned, i);
				return;
			}
		}
	}

	private void Grant(OwnedAbility o)
	{
		if (o.Def.IsPassive)
		{
			// Passives are infinite effects applied at the ability's level; their modifiers scale with it.
			o.Passive = owner.EffectsManager.ApplyEffect(
				new Effect(o.Def.PassiveData, new EffectOwnership(owner, owner), o.Level));
			return;
		}

		o.Handle = owner.Abilities.GrantAbilityPermanently(o.Def.Data, o.Level, LevelComparison.None, owner);
		KickSustain(o);
	}

	private void Ungrant(OwnedAbility o)
	{
		if (o.Passive is not null)
		{
			owner.EffectsManager.RemoveEffect(o.Passive, true);
			o.Passive = null;
		}

		if (o.Handle is not null)
		{
			owner.Abilities.ClearAbility(o.Handle);
			o.Handle = null;
		}
	}

	/// <summary>A tag-present ability granted while its tag is already there needs a nudge to start.</summary>
	private void KickSustain(OwnedAbility o)
	{
		if (o.Def.Trigger.Kind == TriggerKind.WhileStatus && owner.Has(o.Def.Trigger.Arg))
		{
			o.Handle?.TryActivate(out _);
		}
	}

	/// <summary>Equips gear, replacing whatever was in its slot. Returns the piece that was replaced, if any.</summary>
	public GearDef? Equip(GearDef def)
	{
		GearDef? replaced = null;
		var equipped = new EquippedGear { Def = def };

		if (def.Slot == GearSlot.Ring && Gear.ContainsKey(GearSlot.Ring) && SecondRing is null)
		{
			SecondRing = equipped;
		}
		else
		{
			if (Gear.TryGetValue(def.Slot, out EquippedGear? old))
			{
				replaced = old.Def;
				Unequip(old);
			}

			Gear[def.Slot] = equipped;
		}

		equipped.Handle = owner.EffectsManager.ApplyEffect(new Effect(def.Data, new EffectOwnership(owner, owner)));

		// The abilities the gear's effect granted live on that application's component instance.
		IReadOnlyList<AbilityHandle>? granted =
			equipped.Handle?.GetComponent<GrantAbilityEffectComponent>()?.GrantedAbilities;

		if (granted is not null)
		{
			for (int i = 0; i < granted.Count && i < def.GrantedDefs.Length; i++)
			{
				var o = new OwnedAbility { Def = def.GrantedDefs[i], Level = 1, Handle = granted[i] };
				equipped.Granted.Add(o);
				KickSustain(o);
			}
		}

		Refresh();
		return replaced;
	}

	private void Unequip(EquippedGear gear)
	{
		if (gear.Handle is not null)
		{
			owner.EffectsManager.RemoveEffect(gear.Handle, true);
		}
	}

	/// <summary>Every non-button ability, own and gear-granted, for the HUD's trigger strip.</summary>
	public IEnumerable<OwnedAbility> Triggered()
	{
		foreach (OwnedAbility o in Order)
		{
			if (o.Def.Trigger.Kind != TriggerKind.Button)
			{
				yield return o;
			}
		}

		foreach (EquippedGear g in AllGear())
		{
			foreach (OwnedAbility o in g.Granted)
			{
				yield return o;
			}
		}
	}

	public OwnedAbility? Find(AbilityDef def)
	{
		if (Abilities.TryGetValue(def.Id, out OwnedAbility? o))
		{
			return o;
		}

		foreach (EquippedGear g in AllGear())
		{
			foreach (OwnedAbility granted in g.Granted)
			{
				if (granted.Def == def)
				{
					return granted;
				}
			}
		}

		return null;
	}

	private void Refresh()
	{
		Autos.Clear();
		Senses.Clear();

		foreach (OwnedAbility o in Triggered())
		{
			if (o.Def.Trigger.Kind == TriggerKind.Auto)
			{
				Autos.Add(o);
			}
			else if (o.Def.Trigger.Kind == TriggerKind.NearbyEnemyStatus)
			{
				Senses.Add((o.Def.Trigger.Arg, o.Def.Range));
			}
		}
	}
}

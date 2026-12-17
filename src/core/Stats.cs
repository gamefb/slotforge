using Gamesmiths.Forge.Attributes;

namespace Slotforge;

/// <summary>Attribute keys, in Forge's "SetName.AttributeName" form.</summary>
public static class S
{
	public const string P = "CombatAttributes.";
	public const string Health = P + "Health";
	public const string MaxHealth = P + "MaxHealth";
	public const string Ward = P + "Ward";
	public const string Energy = P + "Energy";
	public const string MaxEnergy = P + "MaxEnergy";
	public const string EnergyRegen = P + "EnergyRegen";
	public const string HealthRegen = P + "HealthRegen";
	public const string Power = P + "Power";
	public const string Armor = P + "Armor";
	public const string CritChance = P + "CritChance";
	public const string CritDamage = P + "CritDamage";
	public const string MoveSpeed = P + "MoveSpeed";
	public const string CooldownReduction = P + "CooldownReduction";
	public const string AreaSize = P + "AreaSize";
	public const string Lifesteal = P + "Lifesteal";
	public const string Luck = P + "Luck";
	public const string Dodge = P + "Dodge";
	public const string Thorns = P + "Thorns";
	public const string StatusPotency = P + "StatusPotency";
	public const string DamageTaken = P + "DamageTaken";

	public static string PowerOf(Element e) => P + e + "Power";

	public static string ResistOf(Element e) => P + e + "Resist";
}

/// <summary>
/// The one attribute set every combatant has. Forge attributes are integers, so anything fractional is stored as
/// whole percent points (Power 100 = normal damage, MoveSpeed 100 = normal speed).
/// </summary>
public sealed class CombatAttributes : AttributeSet
{
	public EntityAttribute Health { get; }

	public EntityAttribute MaxHealth { get; }

	public EntityAttribute Ward { get; }

	public EntityAttribute Energy { get; }

	public EntityAttribute MaxEnergy { get; }

	public CombatAttributes(int maxHealth, int maxEnergy, int armor, int power)
	{
		MaxHealth = InitializeAttribute("MaxHealth", maxHealth, 1, 999999);
		Health = InitializeAttribute("Health", maxHealth, 0, maxHealth);
		Ward = InitializeAttribute("Ward", 0, 0, 9999);
		MaxEnergy = InitializeAttribute("MaxEnergy", maxEnergy, 0, 9999);
		Energy = InitializeAttribute("Energy", maxEnergy, 0, maxEnergy);
		InitializeAttribute("EnergyRegen", 8, 0, 999);
		InitializeAttribute("HealthRegen", 0, 0, 999);
		InitializeAttribute("Power", power, 10, 9999);
		InitializeAttribute("Armor", armor, -200, 9999);
		InitializeAttribute("CritChance", 5, 0, 100);
		InitializeAttribute("CritDamage", 50, 0, 1000);
		InitializeAttribute("MoveSpeed", 100, 10, 400);
		InitializeAttribute("CooldownReduction", 0, -50, 70);
		InitializeAttribute("AreaSize", 100, 25, 400);
		InitializeAttribute("Lifesteal", 0, 0, 100);
		InitializeAttribute("Luck", 0, -100, 1000);
		InitializeAttribute("Dodge", 0, 0, 75);
		InitializeAttribute("Thorns", 0, 0, 9999);
		InitializeAttribute("StatusPotency", 100, 10, 1000);
		InitializeAttribute("DamageTaken", 100, 10, 1000);

		foreach (Element e in El.All)
		{
			InitializeAttribute(e + "Power", 100, 0, 9999);
			InitializeAttribute(e + "Resist", 0, -200, 95);
		}
	}

	protected override void AttributeOnValueChanged(EntityAttribute attribute, int change)
	{
		// Keep the pools capped by their Max* attribute, so +MaxHealth gear raises the ceiling Forge clamps against.
		if (attribute == MaxHealth && Health is not null)
		{
			SetAttributeMaxValue(Health, MaxHealth.CurrentValue);
		}
		else if (attribute == MaxEnergy && Energy is not null)
		{
			SetAttributeMaxValue(Energy, MaxEnergy.CurrentValue);
		}
	}
}
